#if CUO_DEVTOOLS
// Checks mobile_reentry_step: each removal at the range edge that is remembered, and each return of a remembered mobile with
// the old placement (the packet's tile) next to the new (one tile away: created on the remembered tile and walks in).
// Control (read once): CUO_REENTRY_STEP_CHECK=1; with it the removals are remembered in either switch state.
// Lifetime: TEMPORARY; delete with the mobile_reentry_step switch once it has been default on for a while.
using System;
using System.Diagnostics;
using ClassicUO.Game;
using ClassicUO.Utility.Logging;

namespace ClassicUO.MovementDiagnostics;

internal static class ReentryStepCheck
{
    internal static bool On = Environment.GetEnvironmentVariable("CUO_REENTRY_STEP_CHECK") == "1";

    /// <summary>Tests: where the lines go (null: the log).</summary>
    internal static Action<string> Sink;

    internal static long Removals, Returns, Stepped, Same, Far;
    private static uint _nextSummary;
    private static bool _summaryArmed;

    /// <summary>A mobile was removed <paramref name="distance"/> tiles from the player and remembered at <paramref name="x"/>,<paramref name="y"/>.</summary>
    [Conditional("CUO_DEVTOOLS")]
    internal static void Removed(uint serial, int x, int y, int distance, uint ticks)
    {
        if (!On)
        {
            return;
        }

        if (++Removals <= 50)
        {
            Write($"[reentry-step-check] 0x{serial:X8} removed at {x},{y}, {distance} tiles from the player");
        }

        SummaryWhenDue(ticks);
    }

    /// <summary>A remembered mobile is created again at <paramref name="x"/>,<paramref name="y"/>: the old placement next to the new.</summary>
    [Conditional("CUO_DEVTOOLS")]
    internal static void Returned(uint serial, in ReentryCache.Entry back, int x, int y, uint ticks)
    {
        if (!On)
        {
            return;
        }

        int distance = ReentryStep.Distance(in back, x, y);
        bool adjacent = distance == 1;
        Returns++;

        if (adjacent)
        {
            Stepped++;
        }
        else if (distance == 0)
        {
            Same++;
        }
        else
        {
            Far++;
        }

        if (Returns <= 20 || (!adjacent && Far + Same <= 50))
        {
            string neu = adjacent ? $"created at {back.X},{back.Y} and steps to {x},{y}" : $"appears at {x},{y} ({distance} tiles away)";
            Write($"[reentry-step-check] 0x{serial:X8} back after {ticks - back.Time} ms: was at {back.X},{back.Y} | old: appears at {x},{y} | new: {neu}");
        }

        SummaryWhenDue(ticks);
    }

    internal static string Summary() =>
        $"[reentry-step-check] mobile_reentry_step {(ReentryStep.On ? "on" : "off")}: removals at the edge {Removals}, returns within {ReentryStep.WINDOW_MS} ms {Returns} " +
        $"(one tile away, placement different {Stepped}; same tile {Same}; farther {Far})";

    internal static void Reset()
    {
        Removals = Returns = Stepped = Same = Far = 0;
        _nextSummary = 0;
        _summaryArmed = false;
    }

    private static void SummaryWhenDue(uint ticks)
    {
        // wrap-safe: the tick count is a uint
        if (!_summaryArmed || (int)(ticks - _nextSummary) >= 0)
        {
            _summaryArmed = true;
            _nextSummary = ticks + 5000;
            Write(Summary());
        }
    }

    private static void Write(string line)
    {
        if (Sink != null)
        {
            Sink(line);
        }
        else
        {
            Log.Info(line);
        }
    }
}
#endif
