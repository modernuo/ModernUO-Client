#if CUO_DEVTOOLS
// Checks step_pace_slow (with step_drain on): the duration each front step gets against the other switch state's, and the
// walk restarts a viewer sees (moves that start a walk less than StepDrain.RESET_GAP_MS after the previous one).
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

    internal static long Steps, Diffs, WalkStarts, WalkRestarts, WalkStartGapMs;
    private static uint _nextSummary;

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
                int cadence = s.Cadence.Mode == StepDrain.Mode(run, mounted) ? StepDrain.Cadence(in s.Cadence) : 0;
                int oldMs = slow ? other : duration, newMs = slow ? duration : other;
                Write($"[step-pace-slow-check] 0x{serial:X8} run {run} mounted {mounted}: table {table} ms, pace {cadence} ms | old {oldMs} ms | new {newMs} ms");
            }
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
        $"[step-pace-slow-check] step_drain {(StepDrain.On ? "on" : "off")} step_pace_slow {(StepDrain.SlowOn ? "on" : "off")}: steps {Steps}, durations different {Diffs}; " +
        $"mid-walk starts {WalkStarts}, walk restarts {WalkRestarts}, mean time since the previous walk start {(WalkStarts == 0 ? 0 : WalkStartGapMs / WalkStarts)} ms";

    internal static void Reset()
    {
        Steps = Diffs = WalkStarts = WalkRestarts = WalkStartGapMs = 0;
        _nextSummary = 0;
    }

    private static void SummaryWhenDue(uint ticks)
    {
        if (ticks >= _nextSummary)
        {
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
