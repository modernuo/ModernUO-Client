#if CUO_DEVTOOLS
// Compares pre-q Legacy emissions with actual upload slices and independent object policy; CUO_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ClassicUO.Graphics;
using ClassicUO.Renderer.Diagnostics.Rendering;
using ClassicUO.Utility.Logging;
using Uo.Buffers;

namespace ClassicUO.Renderer;

public sealed unsafe partial class UltimaBatcher2D
{
    internal static class LandQueueCheck
    {
        static readonly string Control = Environment.GetEnvironmentVariable("CUO_LAND_CLIP_CHECK");
        static readonly int Period = Control == "every" ? 1 : int.TryParse(Control, out int n) && n > 1 ? n : 300;
        static readonly bool On = Control == "every" || int.TryParse(Control, out int n) && n > 0;
        static UltimaBatcher2D _owner;
        static LandQuadReference _reference;
        static Texture _surface;
        static bool _active, _knownObject, _readOnly;
        static BlendState _objectBlend;
        static string _identity;
        static int _phase, _captured;
        static long _mismatches, _frames;

        [Conditional("CUO_DEVTOOLS")]
        internal static void Begin(UltimaBatcher2D owner, bool active, Texture surface, bool geo)
        {
            if (!On) return;
            EndObservation();
            if (geo) { _owner = null; return; }
            _owner = owner; _active = active; _surface = surface; _phase = 0; _captured = 0; _knownObject = false;
            (_reference ??= new()).Reset();
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Surface()
        {
            if (!On || _owner == null) return;
            _phase = 1;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Objects()
        {
            if (!On || _owner == null) return;
            _phase = 2;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Object(string identity, bool readOnly, BlendState blend)
        {
            if (!On || _owner == null) return;
            _identity = identity; _knownObject = true; _readOnly = readOnly; _objectBlend = blend ?? BlendState.AlphaBlend;
            if (!_active) BeginObservation(_owner);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void EndObject()
        {
            if (!On) return;
            try
            {
                if (_owner != null)
                {
                    if (_active) CapturePending(_owner);
                    else Flush(_owner);
                }
            }
            finally { EndObservation(); _knownObject = false; }
        }

        static SpriteObserver _observer, _quadObserver;
        static ReadOnlySpriteObserver _readOnlyObserver;

        internal static void BeginObservation(UltimaBatcher2D batcher)
        {
            EndObservation();
            ISpriteCapture next = batcher.Capture;
            _observer = CaptureRequiresQuads(next) ? _quadObserver ??= new SpriteObserver() : _readOnlyObserver ??= new ReadOnlySpriteObserver();
            _observer.Owner = batcher;
            _observer.Next = next;
            batcher.Capture = _observer;
        }

        internal static void EndObservation()
        {
            if (_observer?.Owner == null) return;
            if (ReferenceEquals(_observer.Owner.Capture, _observer)) _observer.Owner.Capture = _observer.Next;
            _observer.Owner = null; _observer.Next = null;
        }

        sealed class ReadOnlySpriteObserver : SpriteObserver, IReadOnlySpriteCapture { }

        class SpriteObserver : ISpriteCapture
        {
            internal UltimaBatcher2D Owner;
            internal ISpriteCapture Next;
            public bool Draw(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, bool scaled, float depth, SpriteCaptureMode mode)
            {
                Flush(Owner);
                return Next?.Draw(texture, position, source, hue, flip, scaled, depth, mode) ?? false;
            }
            public bool DrawRotated(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, float rotation, float depth)
            {
                Flush(Owner);
                return Next?.DrawRotated(texture, position, source, hue, rotation, depth) ?? false;
            }
            public bool DrawSitted(GfxTexture texture, Vector2 position, Rectangle source, Vector3 mod, Vector3 hue, bool flip, float depth)
            {
                Flush(Owner);
                return Next?.DrawSitted(texture, position, source, mod, hue, flip, depth) ?? false;
            }
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Flush(UltimaBatcher2D batcher)
        {
            if (!On || !ReferenceEquals(_owner, batcher)) return;
            if (batcher._recordPass != null) { CapturePending(batcher); return; }
            if (batcher._suppress) { batcher.Flush(); return; }
            for (int i = 0; i < batcher._numInstances; i++)
                InstanceQueued(batcher, in batcher._instanceInfo[i], batcher._instanceTextures[i]);
            batcher.FlushInstancesChecked();
            if (batcher._numSprites != 0)
            {
                CapturePending(batcher);
                batcher.DrawRangeLand(batcher._vertexInfo, batcher._textureInfo, 0, batcher._numSprites);
                batcher._numSprites = 0;
            }
            _captured = 0;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void AbortObject()
        {
            if (!On) return;
            EndObservation();
            _knownObject = false;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void BeginBatch(UltimaBatcher2D batcher)
        {
            if (On && ReferenceEquals(_owner, batcher)) _captured = 0;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void CapturePending(UltimaBatcher2D batcher)
        {
            if (!On || !ReferenceEquals(_owner, batcher)) return;
            for (; _captured < batcher._numSprites; _captured++) Queued(batcher, _captured);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Queued(UltimaBatcher2D batcher, int index)
        {
            if (!On || !ReferenceEquals(_owner, batcher)) return;
            var stencil = _phase == 1 ? DepthStencilState.Default : _knownObject ? _readOnly ? DepthStencilState.DepthRead : DepthStencilState.Default : batcher._stencil;
            var blend = _phase == 1 ? BlendState.Opaque : _knownObject ? _objectBlend : batcher._blendState;
            if (!_knownObject && _phase != 1 && batcher._recordPass != null) RecordedState(batcher, index, out stencil, out blend);
            _reference.Add(batcher._vertexInfo[index], batcher._textureInfo[index], stencil, blend, _identity);
        }

        internal static void RecordedState(UltimaBatcher2D batcher, int index, out DepthStencilState depth, out BlendState blend)
        {
            depth = batcher._stencil;
            blend = batcher._blendState;
            foreach (var segment in batcher._recSegments)
                if (index >= segment.Start && index < segment.Start + segment.Count)
                {
                    depth = segment.Stencil;
                    blend = segment.Blend;
                    return;
                }
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void InstanceQueued(UltimaBatcher2D batcher, in LegacySpriteInstance instance, GfxTexture texture)
        {
            if (!On || !ReferenceEquals(_owner, batcher)) return;
            PositionNormalTextureColor4 vertex = default;
            LegacySpriteInstance.Expand(in instance, ref vertex);
            _reference.Add(vertex, texture, _knownObject ? _readOnly ? DepthStencilState.DepthRead : DepthStencilState.Default : batcher._stencil,
                _knownObject ? _objectBlend : batcher._blendState, _identity);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void InstanceUpload(UltimaBatcher2D batcher, int start, int count)
        {
            if (!On || !ReferenceEquals(_owner, batcher)) return;
            for (int i = start; i < start + count; i++)
            {
                PositionNormalTextureColor4 vertex = default;
                LegacySpriteInstance.Expand(in batcher._instanceInfo[i], ref vertex);
                string difference = _reference.Submit(vertex, batcher._instanceTextures[i], batcher._stencil, batcher._blendState);
                if (difference != null) Mismatch(difference);
            }
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void AuraBlend(BlendState expected)
        {
            if (!On || _owner == null) return;
            Flush(_owner);
            _objectBlend = expected;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Upload(UltimaBatcher2D batcher, PositionNormalTextureColor4[] vertices, GfxTexture[] textures, int start, int count)
        {
            if (!On || !ReferenceEquals(_owner, batcher)) return;
            for (int i = start; i < start + count; i++)
            {
                string difference = _reference.Submit(vertices[i], textures[i], batcher._stencil, batcher._blendState);
                if (difference != null) Mismatch(difference);
            }
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Bound(UltimaBatcher2D batcher)
        {
            if (!On || !ReferenceEquals(_owner, batcher) || !_active) return;
            string expected = _phase == 0 ? "HueTechnique" : _phase == 1 ? "LandSurfaceTechnique" : "HueLandClipTechnique";
            if (!MatchesPhase(_phase, batcher._basicUOEffect.CurrentTechnique.Name, batcher.GraphicsDevice.Textures[3], _surface))
                Mismatch($"phase={_phase} technique={batcher._basicUOEffect.CurrentTechnique.Name}/{expected} surface={batcher.GraphicsDevice.Textures[3]?.GetHashCode()}/{_surface?.GetHashCode()}");
        }

        internal static bool MatchesPhase(int phase, string technique, Texture bound, Texture surface) =>
            (technique == (phase == 0 ? "HueTechnique" : phase == 1 ? "LandSurfaceTechnique" : "HueLandClipTechnique") || phase == 0 && technique == "HueInstancedTechnique") &&
            (phase != 2 || surface != null && ReferenceEquals(bound, surface));

        [Conditional("CUO_DEVTOOLS")]
        internal static void MeshBound(UltimaBatcher2D batcher)
        {
            if (!On || !ReferenceEquals(_owner, batcher)) return;
            var blend = _active && _phase == 1 ? BlendState.Opaque : BlendState.AlphaBlend;
            if (!ReferenceEquals(batcher.GraphicsDevice.DepthStencilState, DepthStencilState.Default) || !ReferenceEquals(batcher.GraphicsDevice.BlendState, blend))
                Mismatch($"mesh compare={batcher.GraphicsDevice.DepthStencilState.DepthBufferFunction}/{DepthStencilState.Default.DepthBufferFunction} write={batcher.GraphicsDevice.DepthStencilState.DepthBufferWriteEnable}/True blend={batcher.GraphicsDevice.BlendState.GetHashCode()}/{blend.GetHashCode()}");
            Bound(batcher);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void End()
        {
            if (!On || _owner == null) return;
            EndObservation();
            if (!_reference.Complete) Mismatch($"missing uploaded sprites consumed={_reference.Consumed} expected={_reference.Count}");
            if (_active && _phase != 2) Mismatch($"object phase={_phase}/2");
            if (++_frames == 1 || _frames % Period == 0)
                Log.Info($"[land-clip-check] path=Legacy/queue active={_active} frames={_frames} sprites={_reference.Count} mismatches={_mismatches}");
            _owner = null; _surface = null; _reference.Reset();
        }

        static void Mismatch(string reason)
        {
            if (++_mismatches <= 20) Log.Warn($"[land-clip-check] path=Legacy/queue active={_active} ordinal={_reference.Consumed} {reason}");
        }
    }
}

internal sealed class LandQuadReference
{
    struct Snapshot
    {
        internal UltimaBatcher2D.PositionNormalTextureColor4 Vertex;
        internal GfxTexture Texture;
        internal DepthStencilState Depth;
        internal BlendState Blend;
        internal string Identity;
    }
    Snapshot[] _sprites;
    internal int Count { get; private set; }
    internal int Consumed { get; private set; }
    internal bool Complete => Count == Consumed;
    internal void Reset()
    {
        if (_sprites != null) BufferPool.Return(_sprites, clearArray: true);
        _sprites = null; Count = Consumed = 0;
    }
    internal void Add(UltimaBatcher2D.PositionNormalTextureColor4 vertex, GfxTexture texture, DepthStencilState depth, BlendState blend, string identity)
    {
        if (_sprites == null || Count == _sprites.Length)
        {
            var next = BufferPool.Rent<Snapshot>(Math.Max(16, Count * 2));
            if (_sprites != null) { _sprites.AsSpan(0, Count).CopyTo(next); BufferPool.Return(_sprites, clearArray: true); }
            _sprites = next;
        }
        _sprites[Count++] = new() { Vertex = vertex, Texture = texture, Depth = depth, Blend = blend, Identity = identity };
    }
    internal string Submit(UltimaBatcher2D.PositionNormalTextureColor4 vertex, GfxTexture texture, DepthStencilState depth, BlendState blend)
    {
        if (Consumed >= Count) { Consumed++; return "extra upload"; }
        ref var expected = ref _sprites[Consumed++];
        int different = LandVertexCheck.FirstDifference(expected.Vertex, vertex);
        if (different < 0 && ReferenceEquals(texture, expected.Texture) && ReferenceEquals(depth, expected.Depth) && ReferenceEquals(blend, expected.Blend)) return null;
        return $"object={expected.Identity} byte={different} key={vertex.Position0.Z}/{expected.Vertex.Position0.Z} texture={texture?.GetHashCode()}/{expected.Texture?.GetHashCode()} compare={depth?.DepthBufferFunction}/{expected.Depth?.DepthBufferFunction} write={depth?.DepthBufferWriteEnable}/{expected.Depth?.DepthBufferWriteEnable} blend={blend?.GetHashCode()}/{expected.Blend?.GetHashCode()}";
    }
}
#endif
