#if CUO_DEVTOOLS
// Checks actual Legacy texture runs, ordinals and bound state; CUO_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework.Graphics;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Renderer;

public sealed unsafe partial class UltimaBatcher2D
{
    internal static class LandBatchCheck
    {
        static readonly string Control = Environment.GetEnvironmentVariable("CUO_LAND_CLIP_CHECK");
        static readonly int Period = Control == "every" ? 1 : int.TryParse(Control, out int n) && n > 1 ? n : 300;
        static readonly bool On = Control == "every" || int.TryParse(Control, out int n) && n > 0;
        static LandBatchReference Reference;
        static LandMeshReference MeshReference;
        static long _ordinal, _mismatches, _frames;
        static int _remaining;
        static bool _recording, _colorOnly;
        static Texture _surface;

        [Conditional("CUO_DEVTOOLS")]
        internal static void Clip(Texture surface, bool recording, bool colorOnly)
        {
            if (!On) return;
            _surface = surface;
            _recording = recording;
            _colorOnly = colorOnly;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void BeginRange(Texture2D[] textures, int start, int count)
        {
            if (!On) return;
            (Reference ??= new()).Begin(textures, start, count, MAX_SPRITES);
            _remaining = count;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void BeginSingle(Texture texture, int count)
        {
            if (!On) return;
            (Reference ??= new()).BeginSingle(texture, count);
            _remaining = count;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Draw(UltimaBatcher2D batcher, Texture texture, int count)
        {
            if (!On) return;
            _ordinal++;
            _remaining -= count;
            string difference = Reference.Draw(texture, count);
            if (difference != null) Mismatch(difference);
            Bound(batcher, texture, "quad");
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void EndRange()
        {
            if (!On) return;
            if (_remaining != 0 || !Reference.Complete) Mismatch($"missing draw sprites={_remaining} expected=0");
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Bound(UltimaBatcher2D batcher, Texture texture, string path)
        {
            if (!On) return;
            var device = batcher.GraphicsDevice;
            string expected = (_surface == null && !_recording) || _colorOnly ? "HueTechnique" : _recording ? "LandSurfaceTechnique" : "HueLandClipTechnique";
            if (batcher._customEffect == null && !batcher._geoOn &&
                batcher._basicUOEffect.CurrentTechnique.Name != expected && path != "instance")
                Mismatch($"path={path} technique={batcher._basicUOEffect.CurrentTechnique.Name}/{expected}");
            if (!ReferenceEquals(device.Textures[0], texture) ||
                !ReferenceEquals(device.BlendState, batcher._blendState) ||
                !ReferenceEquals(device.DepthStencilState, batcher._stencil) ||
                (_surface != null && !_recording && !_colorOnly && !ReferenceEquals(device.Textures[3], _surface)))
                Mismatch($"path={path} texture={texture?.GetHashCode()} bound={device.Textures[0]?.GetHashCode()} depth={device.DepthStencilState?.DepthBufferFunction}/{batcher._stencil?.DepthBufferFunction} write={device.DepthStencilState?.DepthBufferWriteEnable}/{batcher._stencil?.DepthBufferWriteEnable} blend={device.BlendState?.GetHashCode()}/{batcher._blendState?.GetHashCode()} surface={device.Textures[3]?.GetHashCode()}/{_surface?.GetHashCode()}");
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void BeginMesh(MeshLayer layer)
        {
            if (!On) return;
            (MeshReference ??= new()).Begin(layer.VisibleRuns.AsSpan(0, layer.VisibleRunCount), layer.Count * 4);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Mesh(Texture texture, int firstIndex, int triangles, int vertices)
        {
            if (!On) return;
            string error = MeshReference?.Draw(texture, firstIndex, triangles, vertices);
            if (error != null) Mismatch(error);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void EndMesh()
        {
            if (!On) return;
            if (MeshReference != null && !MeshReference.Complete) Mismatch("missing mesh draw");
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Frame(bool requested, bool active)
        {
            if (!On) return;
            if (++_frames == 1 || _frames % Period == 0)
                Log.Info($"[land-clip-check] path=Legacy/submission requested={requested} active={active} frames={_frames} commands={_ordinal} mismatches={_mismatches}");
        }

        static void Mismatch(string error)
        {
            if (++_mismatches <= 20) Log.Warn($"[land-clip-check] path=Legacy ordinal={_ordinal} active={_surface != null || _recording} {error}");
        }
    }
}

internal sealed class LandBatchReference
{
    readonly List<(Texture Texture, int Count)> _commands = new();
    int _next;
    internal bool Complete => _next == _commands.Count;
    internal void Begin(Texture2D[] textures, int start, int count, int batchLimit)
    {
        _commands.Clear();
        _next = 0;
        for (int end = start + count; start < end;)
        {
            int batchEnd = Math.Min(end, start + batchLimit);
            while (start < batchEnd)
            {
                int first = start++;
                while (start < batchEnd && ReferenceEquals(textures[start], textures[first])) start++;
                _commands.Add((textures[first], start - first));
            }
        }
    }
    internal void BeginSingle(Texture texture, int count)
    {
        _commands.Clear();
        _next = 0;
        _commands.Add((texture, count));
    }
    internal string Draw(Texture texture, int count)
    {
        int ordinal = _next++;
        if (ordinal >= _commands.Count) return "extra draw";
        var expected = _commands[ordinal];
        return ReferenceEquals(texture, expected.Texture) && count == expected.Count ? null :
            $"texture={texture?.GetHashCode()}/{expected.Texture?.GetHashCode()} count={count}/{expected.Count}";
    }
}
internal sealed class LandMeshReference
{
    readonly List<TextureRun> _runs = new();
    int _next, _vertices;
    internal bool Complete => _next == _runs.Count;
    internal void Begin(ReadOnlySpan<TextureRun> runs, int vertices)
    {
        _runs.Clear(); _next = 0; _vertices = vertices;
        foreach (var run in runs) _runs.Add(run);
    }
    internal string Draw(Texture texture, int firstIndex, int triangles, int vertices)
    {
        if (_next >= _runs.Count) { _next++; return "extra mesh draw"; }
        var expected = _runs[_next++];
        return ReferenceEquals(texture, expected.Texture) && firstIndex == expected.Start * 6 && triangles == expected.Count * 2 && vertices == _vertices ? null :
            $"mesh ordinal={_next - 1} firstIndex={firstIndex}/{expected.Start * 6} triangles={triangles}/{expected.Count * 2} vertices={vertices}/{_vertices}";
    }
}
#endif
