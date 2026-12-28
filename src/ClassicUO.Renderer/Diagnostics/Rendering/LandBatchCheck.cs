#if CUO_DEVTOOLS
// Checks actual Legacy texture runs, ordinals and bound state; CUO_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using ClassicUO.Graphics;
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
        static GfxTexture _surface;

        [Conditional("CUO_DEVTOOLS")]
        internal static void Clip(GfxTexture surface, bool recording, bool colorOnly)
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
        internal static void Draw(GfxTexture texture, int firstIndex, int indexCount)
        {
            if (!On) return;
            _ordinal++;
            _remaining -= indexCount / 6;
            string difference = Reference.Draw(texture, firstIndex, indexCount);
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
            // what the interface was given; nothing outside the backend can change the native state behind that (FnaTypesTests)
            GfxDevice device = batcher.Gfx;
            GfxProgram expected = path == "instance" ? GfxProgram.HueInstanced : batcher._geoOn ? GfxProgram.HueGeo :
                (_surface == null && !_recording) || _colorOnly ? GfxProgram.Hue : _recording ? GfxProgram.LandSurface : GfxProgram.LandClip;
            if (device.HeldProgram != expected)
                Mismatch($"path={path} program={device.HeldProgram}/{expected}");
            if (!ReferenceEquals(device.HeldTexture(0), texture) || device.HeldBlend != batcher._blendState ||
                device.HeldDepth != batcher._stencil || device.HeldStencilRef != batcher._stencilRef ||
                (_surface != null && !_recording && !_colorOnly && !ReferenceEquals(device.HeldTexture(3), _surface)))
                Mismatch($"path={path} texture={texture?.GetHashCode()} bound={device.HeldTexture(0)?.GetHashCode()} depth={device.HeldDepth}:{device.HeldStencilRef}/{batcher._stencil}:{batcher._stencilRef} blend={device.HeldBlend}/{batcher._blendState} surface={device.HeldTexture(3)?.GetHashCode()}/{_surface?.GetHashCode()}");
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void BeginMesh(MeshLayer layer)
        {
            if (!On) return;
            (MeshReference ??= new()).Begin(layer.VisibleRuns.AsSpan(0, layer.VisibleRunCount), layer.VertexBuffer, layer);
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Mesh(GfxTexture texture, int firstIndex, int indexCount, GfxBuffer vertices)
        {
            if (!On) return;
            string error = MeshReference?.Draw(texture, firstIndex, indexCount, vertices);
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
    internal string Draw(GfxTexture texture, int firstIndex, int indexCount)
    {
        int ordinal = _next++;
        if (ordinal >= _commands.Count) return "extra draw";
        var expected = _commands[ordinal];
        int expectedFirst = (_uploadDestination + expected.Source - _uploadSource) * 6;
        return ReferenceEquals(texture, expected.Texture) &&
            _uploadCount > 0 && expected.Source >= _uploadSource && expected.Source + expected.Count <= _uploadSource + _uploadCount &&
            firstIndex == expectedFirst && indexCount == expected.Count * 6 ? null :
            $"texture={texture?.GetHashCode()}/{expected.Texture?.GetHashCode()} source={expected.Source} upload={_uploadSource}+{_uploadCount}@{_uploadDestination} " +
            $"firstIndex={firstIndex}/{expectedFirst} indices={indexCount}/{expected.Count * 6}";
    }
}
internal sealed class LandMeshReference
{
    readonly List<TextureRun> _runs = new();
    int _next;
    GfxBuffer _vertices;
    MeshLayer _layer;
    internal bool Complete => _next == _runs.Count;
    internal void Begin(ReadOnlySpan<TextureRun> runs, GfxBuffer vertices, MeshLayer layer = null)
    {
        _runs.Clear(); _next = 0; _vertices = vertices; _layer = layer;
        foreach (var run in runs) _runs.Add(run);
    }
    internal string Draw(GfxTexture texture, int firstIndex, int indexCount, GfxBuffer vertices)
    {
        if (_next >= _runs.Count) { _next++; return "extra mesh draw"; }
        var expected = _runs[_next++];
        int expectedFirst = (_layer?.FirstIndex ?? 0) + expected.Start * 6;
        GfxBuffer expectedVertices = expected.Part == 0 ? _vertices : _layer?.VerticesOf(expected);
        return ReferenceEquals(texture, expected.Texture) && firstIndex == expectedFirst && indexCount == expected.Count * 6 && ReferenceEquals(vertices, expectedVertices) ? null :
            $"mesh ordinal={_next - 1} firstIndex={firstIndex}/{expectedFirst} indices={indexCount}/{expected.Count * 6} buffer={vertices?.GetHashCode()}/{expectedVertices?.GetHashCode()}";
    }
}
#endif
