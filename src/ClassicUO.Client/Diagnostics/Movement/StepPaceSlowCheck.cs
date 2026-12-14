#if CUO_DEVTOOLS
// Checks step_pace_slow (with step_drain on): the duration each front step gets against the other switch state's, the
// stretched steps an early move cut short or a jittery one left alone, and the walk restarts a viewer sees (moves that start a walk less than StepDrain.RESET_GAP_MS after the previous one).
// Control (read once): CUO_STEP_PACE_SLOW_CHECK=1.
// Lifetime: TEMPORARY; delete with the step_pace_slow switch once it has been default on for a while.
using System;
using System.Diagnostics;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Utility.Logging;
using StepsComponent = ClassicUO.Ecs.Steps;

namespace ClassicUO.MovementDiagnostics;

internal static class StepPaceSlowCheck
{
    internal static bool On = Environment.GetEnvironmentVariable("CUO_STEP_PACE_SLOW_CHECK") == "1";

    /// <summary>Tests: where the lines go (null: the log).</summary>
    internal static Action<string> Sink;

    internal static long Steps, Diffs, EarlyCuts, JitterSkips, WalkStarts, WalkRestarts, WalkStartGapMs;
    private static uint _nextSummary;
    private static bool _summaryArmed;

    /// <summary>The front step's duration was fixed at <paramref name="duration"/>: log the other switch state's when it differs.</summary>
    [Conditional("CUO_DEVTOOLS")]
    internal static void Fixed(uint serial, in StepsComponent s, bool run, bool mounted, uint ticks, int duration)
    {
        if (!On || !StepDrain.On)
        {
            return;
        }

        bool slow = StepDrain.SlowOn;
        int other = StepDrain.Duration(in s, run, mounted, ticks, !slow, out _);
        Steps++;

        if (other != duration)
        {
            Diffs++;

            if (Diffs <= 20)
            {
                int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
                bool mode = s.Cadence.Mode == StepDrain.Mode(run, mounted);
                int cadence = mode ? StepDrain.Pace(in s.Cadence, table) : 0;
                int steady = mode ? StepDrain.SlowPace(in s.Cadence) : 0;
                int oldMs = slow ? other : duration, newMs = slow ? duration : other;
                Write($"[step-pace-slow-check] 0x{serial:X8} run {run} mounted {mounted}: table {table} ms, pace {cadence} ms, steady pace {steady} ms | old {oldMs} ms | new {newMs} ms");
            }
        }

        SummaryWhenDue(ticks);
    }

    /// <summary>
    /// A stretched step of <paramref name="from"/> ms with a move queued behind it was judged: an early move cut it to
    /// <paramref name="to"/> ms, or the move was jitter and the step kept its duration.
    /// </summary>
    [Conditional("CUO_DEVTOOLS")]
    internal static void Judged(uint serial, StretchCut cut, int from, int to, uint ticks)
    {
        if (!On)
        {
            return;
        }

        if (cut == StretchCut.Cut)
        {
            if (++EarlyCuts <= 20)
            {
                Write($"[step-pace-slow-check] 0x{serial:X8} early move: stretched step cut from {from} ms to {to} ms");
            }
        }
        else
        {
            JitterSkips++;
        }

        SummaryWhenDue(ticks);
    }

    /// <summary>
    /// A move was planned: <paramref name="startsWalk"/> when it starts a walk on an empty queue (not a creation), <paramref name="gap"/>
    /// ms after the previous step started; <paramref name="restart"/> when the walk restarts at frame 0.
    /// </summary>
    [Conditional("CUO_DEVTOOLS")]
    internal static void Planned(bool startsWalk, bool restart, int gap, uint ticks)
    {
        if (!On || !startsWalk || gap < 0 || gap >= StepDrain.RESET_GAP_MS)
        {
            return;
        }

        WalkStarts++;
        WalkStartGapMs += gap;

        if (restart)
        {
            WalkRestarts++;
        }

        SummaryWhenDue(ticks);
    }

    internal static string Summary() =>
        $"[step-pace-slow-check] step_drain {(StepDrain.On ? "on" : "off")} step_pace_slow {(StepDrain.SlowOn ? "on" : "off")}: steps {Steps}, durations different {Diffs}, stretched steps cut by an early move {EarlyCuts}, jitter kept {JitterSkips}; " +
        $"mid-walk starts {WalkStarts}, walk restarts {WalkRestarts}, mean time since the previous walk start {(WalkStarts == 0 ? 0 : WalkStartGapMs / WalkStarts)} ms";

    internal static void Reset()
    {
        Steps = Diffs = EarlyCuts = JitterSkips = WalkStarts = WalkRestarts = WalkStartGapMs = 0;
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
