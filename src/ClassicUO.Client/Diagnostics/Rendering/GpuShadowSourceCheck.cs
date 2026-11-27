// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
// Compares the old trimmed shadow with gpu_shadow_source_parity at every source resolution.
// CUO_GPU_SHADOW_SOURCE_CHECK=1. TEMPORARY: retire with the old path after owner visual review/default-on proving.
using System;
using System.Diagnostics;
using ClassicUO.Game;
using ClassicUO.Utility.Logging;
using Uo.Render;

namespace ClassicUO.Rendering.Diagnostics;

internal static class GpuShadowSourceCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_GPU_SHADOW_SOURCE_CHECK") == "1";
    private static long _observations, _mismatches, _nextSummary;

    internal static bool Different(in SpriteInstance old, in SpriteInstance next) =>
        old.X != next.X || old.Y != next.Y || old.Whf != next.Whf || old.Uv != next.Uv ||
        old.PageHue != next.PageHue || old.Light != next.Light || old.Corners != next.Corners || old.Depth != next.Depth;

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(in SpriteInstance old, int x, int y, int width, int height, int trimX, int trimY, bool enabled)
    {
        if (!On) return;
        var next = GpuShadowSource.Create(in old, x, y, width, height, trimX, trimY);
        _observations++;
        if (Different(in old, in next))
        {
            _mismatches++;
            if (_mismatches <= 16)
                Log.Info($"[gpu-shadow-source-check] switch={enabled} source={x},{y}/{width}x{height} trim={trimX},{trimY} page={old.Page} uv={old.Uv} palette={old.Corners & 65535} depth={old.Depth} old={old.X},{old.Y}/{old.Width}x{old.Height} new={next.X},{next.Y}/{next.Width}x{next.Height} old_words={old.PageHue:X8},{old.Light:X8},{old.Corners:X8} new_words={next.PageHue:X8},{next.Light:X8},{next.Corners:X8}");
        }
        long now = Environment.TickCount64;
        if (now < _nextSummary) return;
        _nextSummary = now + 5000;
        Log.Info($"[gpu-shadow-source-check] summary switch={enabled} observations={_observations} mismatches={_mismatches}");
    }
}
#endif
