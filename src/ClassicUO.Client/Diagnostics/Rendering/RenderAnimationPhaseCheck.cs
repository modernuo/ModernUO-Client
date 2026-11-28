#if CUO_DEVTOOLS
// Checks phase rotation; switch: render_animation_phase, CUO_RENDER_ANIMATION_PHASE_CHECK=1.
// Lifetime: TEMPORARY; retire with phase opt-in's compatibility path after visual/budget acceptance.
using ClassicUO.Assets;
using ClassicUO.DevTools;
using System;
using System.Diagnostics;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderAnimationPhaseCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_ANIMATION_PHASE_CHECK") == "1";
    private static long _checks, _mismatches, _lastSummary;

    internal static bool Matches(in AnimDataFrame animation, int frame, uint seed, sbyte fallback, bool enabled, sbyte actual)
        => Expected(in animation, frame, seed, fallback, enabled) == actual;

    private static unsafe sbyte Expected(in AnimDataFrame animation, int frame, uint seed, sbyte fallback, bool enabled)
    {
        sbyte expected = fallback;
        int count = animation.FrameCount;
        if (enabled && count is > 0 and <= 64 && frame >= 0 && frame < count)
        {
            // Separate wrap arithmetic from the selector's modulo sum.
            uint turns = seed / (uint)count;
            int steps = (int)(seed - turns * (uint)count);
            int selected = frame;
            for (int i = 0; i < steps; i++)
                if (++selected == count) selected = 0;
            fixed (sbyte* frames = animation.FrameData) expected = frames[selected];
        }
        return expected;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(bool optIn, bool metadata, ushort original, ushort drawn, uint seed,
        in AnimDataFrame animation, int frame, sbyte fallback, bool enabled, sbyte actual)
    {
        if (!On) return;
        _checks++;
        sbyte expected = Expected(in animation, frame, seed, fallback, enabled);
        if (expected != actual)
        {
            if (++_mismatches <= 16)
                Diag.Report("animation-phase", $"original={original} drawn={drawn} seed={seed} frame={frame} optIn={optIn} metadata={metadata} active={enabled} canonical={fallback} expected={expected} actual={actual}");
        }
        long now = Stopwatch.GetTimestamp();
        if (now - _lastSummary >= Stopwatch.Frequency * 5)
        {
            _lastSummary = now;
            Diag.Report("animation-phase", $"optIn={optIn} metadata={metadata} checks={_checks} mismatches={_mismatches}");
        }
    }
}
#endif
