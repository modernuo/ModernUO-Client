#if CUO_DEVTOOLS
// Checks actual Legacy texture runs, ordinals and bound state; CUO_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework.Graphics;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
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
        internal static void BeginRange(GfxTexture[] textures, int start, int count)
        {
            if (!On) return;
            (Reference ??= new()).Begin(textures, start, count, MAX_SPRITES);
            _remaining = count;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void UploadRange(int source, int destination, int count)
        {
            if (!On) return;
            string difference = Reference.Upload(source, destination, count);
            if (difference != null) Mismatch(difference);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Draw(GfxTexture texture, PrimitiveType primitiveType, int baseVertex, int minVertexIndex,
            int numVertices, int startIndex, int primitiveCount)
        {
            if (!On) return;
            _ordinal++;
            _remaining -= numVertices / 4;
            string difference = Reference.Draw(texture, primitiveType, baseVertex, minVertexIndex, numVertices, startIndex, primitiveCount);
            if (difference != null) Mismatch(difference);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void EndRange()
        {
            if (!On) return;
            if (_remaining != 0 || !Reference.Complete) Mismatch($"missing draw sprites={_remaining} expected=0");
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Bound(UltimaBatcher2D batcher, GfxTexture texture, string path)
        {
            if (!On) return;
            var device = batcher.GraphicsDevice;
            Texture native = FnaBridge.Native(texture); // phase 1 bridge
            string expected = (_surface == null && !_recording) || _colorOnly ? "HueTechnique" : _recording ? "LandSurfaceTechnique" : "HueLandClipTechnique";
            if (!batcher._geoOn &&
                batcher._basicUOEffect.CurrentTechnique.Name != expected && path != "instance")
                Mismatch($"path={path} technique={batcher._basicUOEffect.CurrentTechnique.Name}/{expected}");
            if (!ReferenceEquals(device.Textures[0], native) ||
                !ReferenceEquals(device.BlendState, batcher._blendState) ||
                !ReferenceEquals(device.DepthStencilState, batcher._stencil) ||
                (_surface != null && !_recording && !_colorOnly && !ReferenceEquals(device.Textures[3], _surface)))
                Mismatch($"path={path} texture={native?.GetHashCode()} bound={device.Textures[0]?.GetHashCode()} depth={device.DepthStencilState?.DepthBufferFunction}/{batcher._stencil?.DepthBufferFunction} write={device.DepthStencilState?.DepthBufferWriteEnable}/{batcher._stencil?.DepthBufferWriteEnable} blend={device.BlendState?.GetHashCode()}/{batcher._blendState?.GetHashCode()} surface={device.Textures[3]?.GetHashCode()}/{_surface?.GetHashCode()}");
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void BeginMesh(MeshLayer layer)
        {
            if (!On) return;
            (MeshReference ??= new()).Begin(layer.VisibleRuns.AsSpan(0, layer.VisibleRunCount), layer.Count * 4);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Mesh(GfxTexture texture, int firstIndex, int triangles, int vertices)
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
    readonly List<(GfxTexture Texture, int Source, int Count)> _commands = new();
    int _next, _end, _batchLimit, _nextUpload, _uploadSource, _uploadDestination, _uploadCount;
    internal bool Complete => _next == _commands.Count && _nextUpload == _end;
    internal void Begin(GfxTexture[] textures, int start, int count, int batchLimit)
    {
        _commands.Clear();
        _next = 0;
        _nextUpload = start;
        _end = start + count;
        _batchLimit = batchLimit;
        _uploadCount = 0;
        for (int end = start + count; start < end;)
        {
            int batchEnd = Math.Min(end, start + batchLimit);
            while (start < batchEnd)
            {
                int first = start++;
                while (start < batchEnd && ReferenceEquals(textures[start], textures[first])) start++;
                _commands.Add((textures[first], first, start - first));
            }
        }
    }
    internal string Upload(int source, int destination, int count)
    {
        int expectedCount = Math.Min(_batchLimit, _end - _nextUpload);
        string difference = source == _nextUpload && count == expectedCount && count > 0 && destination >= 0 ? null :
            $"upload source={source}/{_nextUpload} count={count}/{expectedCount} destination={destination}";
        _nextUpload += expectedCount;
        _uploadSource = source;
        _uploadDestination = destination;
        _uploadCount = count;
        return difference;
    }
    internal string Draw(GfxTexture texture, PrimitiveType primitiveType, int baseVertex, int minVertexIndex,
        int numVertices, int startIndex, int primitiveCount)
    {
        int ordinal = _next++;
        if (ordinal >= _commands.Count) return "extra draw";
        var expected = _commands[ordinal];
        int expectedBase = (_uploadDestination + expected.Source - _uploadSource) * 4;
        return ReferenceEquals(texture, expected.Texture) && primitiveType == PrimitiveType.TriangleList &&
            _uploadCount > 0 && expected.Source >= _uploadSource && expected.Source + expected.Count <= _uploadSource + _uploadCount &&
            baseVertex == expectedBase && minVertexIndex == 0 && numVertices == expected.Count * 4 &&
            startIndex == 0 && primitiveCount == expected.Count * 2 ? null :
            $"texture={texture?.GetHashCode()}/{expected.Texture?.GetHashCode()} source={expected.Source} upload={_uploadSource}+{_uploadCount}@{_uploadDestination} " +
            $"baseVertex={baseVertex}/{expectedBase} minVertex={minVertexIndex}/0 vertices={numVertices}/{expected.Count * 4} " +
            $"startIndex={startIndex}/0 triangles={primitiveCount}/{expected.Count * 2} primitive={primitiveType}";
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
    internal string Draw(GfxTexture texture, int firstIndex, int triangles, int vertices)
    {
        if (_next >= _runs.Count) { _next++; return "extra mesh draw"; }
        var expected = _runs[_next++];
        return ReferenceEquals(texture, expected.Texture) && firstIndex == expected.Start * 6 && triangles == expected.Count * 2 && vertices == _vertices ? null :
            $"mesh ordinal={_next - 1} firstIndex={firstIndex}/{expected.Start * 6} triangles={triangles}/{expected.Count * 2} vertices={vertices}/{_vertices}";
    }
}
#endif
