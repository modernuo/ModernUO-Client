using System.Collections.Generic;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // step_pace_slow: a mobile that moves slower than the table keeps walking between its moves instead of standing and
    // restarting the walk at frame 0 (an ettin following a player at the edge of range, ~500-700 ms a tile)
    public partial class WorldWriterMobileTests
    {
        public static IEnumerable<object[]> SlowPaces()
        {
            yield return new object[] { 550 };
            yield return new object[] { 650 };
            yield return new object[] { 800 };
        }

        [Theory]
        [MemberData(nameof(SlowPaces))]
        public void StepPaceSlow_Slow_Walker_Keeps_Walking_Between_Moves(int pace)
        {
            List<DrainPacket> path = DrainPath(3, 40, _ => pace, 30, run: false, turnEvery: 5, turnPackets: false, start: NOW + 1000);
            DrainResult off = Drain(true, false, path, $"pace {pace}", slow: false);
            DrainResult on = Drain(true, false, path, $"pace {pace}", slow: true);

            // off: every move finishes at the table time and stands for the rest of the pace
            off.LongGaps.Should().BeGreaterThan(path.Count / 3);
            // on: once the pace is learned, no stand gap restarts the walk
            on.LongGaps.Should().BeLessOrEqualTo(StepDrain.LEARN_SAMPLES + 1);
            on.IdleMs.Should().BeLessThan(off.IdleMs / 3);
            on.Rejected.Should().Be(0);
            on.LagAtLastArrival.Should().BeLessOrEqualTo(2);
            on.Steps.Should().OnlyContain(s => s.Duration <= StepDrain.SLOW_MAX_MS);
            RenderNotAhead(on, MovementSpeed.STEP_DELAY_WALK);
        }

        [Fact]
        public void StepPaceSlow_Table_Paced_Walker_Is_Unchanged()
        {
            List<DrainPacket> path = DrainPath(4, 40, _ => MovementSpeed.STEP_DELAY_WALK, 30, run: false, turnEvery: 5, turnPackets: false, start: NOW + 1000);
            DrainResult off = Drain(true, false, path, "table pace", slow: false);
            DrainResult on = Drain(true, false, path, "table pace", slow: true);

            on.Steps.Should().Equal(off.Steps);
            on.Completions.Should().Equal(off.Completions);
        }

        [Fact]
        public void StepPaceSlow_Needs_Step_Drain()
        {
            StepDrain.OverrideForTests = false;
            StepDrain.SlowOverrideForTests = true;

            try
            {
                StepDrain.SlowOn.Should().BeFalse();
                StepDrain.OverrideForTests = true;
                StepDrain.SlowOn.Should().BeTrue();
            }
            finally
            {
                StepDrain.OverrideForTests = null;
                StepDrain.SlowOverrideForTests = null;
            }
        }

        // step_drain off: step_pace_slow changes nothing, whatever its setting
        [Fact]
        public void StepPaceSlow_Off_Without_Step_Drain_Is_The_Old_Timing()
        {
            List<DrainPacket> path = DrainPath(5, 30, _ => 650, 30, run: false, turnEvery: 5, turnPackets: false, start: NOW + 1000);
            DrainResult plain = Drain(false, false, path, "pace 650", slow: false);
            DrainResult slow = Drain(false, false, path, "pace 650", slow: true);

            slow.Completions.Should().Equal(plain.Completions);
            slow.IdleMs.Should().Be(plain.IdleMs);
        }

#if CUO_DEVTOOLS
        // CUO_STEP_PACE_SLOW_CHECK: each fixed step's duration against the other switch state's, in both states, without
        // changing the timing
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StepPaceSlow_Check_Logs_The_Old_And_New_Duration(bool slow)
        {
            var lines = new List<string>();
            List<DrainPacket> path = DrainPath(6, 30, _ => 650, 0, run: false, turnEvery: 5, turnPackets: false, start: NOW + 1000);
            DrainResult unchecked_ = Drain(true, false, path, "pace 650", slow: slow);
            MovementDiagnostics.StepPaceSlowCheck.On = true;
            MovementDiagnostics.StepPaceSlowCheck.Sink = lines.Add;
            MovementDiagnostics.StepPaceSlowCheck.Reset();

            try
            {
                DrainResult r = Drain(true, false, path, "pace 650", slow: slow);

                r.Completions.Should().Equal(unchecked_.Completions, "the checker only observes");
                MovementDiagnostics.StepPaceSlowCheck.Steps.Should().BeGreaterThan(0);
                MovementDiagnostics.StepPaceSlowCheck.Diffs.Should().BeGreaterThan(0);
                lines.Should().Contain(l => l.Contains("table 400 ms, pace 650 ms | old 400 ms | new 650 ms"));
                lines.Should().Contain(l => l.Contains($"step_drain on step_pace_slow {(slow ? "on" : "off")}"));

                if (!slow)
                {
                    MovementDiagnostics.StepPaceSlowCheck.WalkRestarts.Should().BeGreaterThan(0, "the old timing stands between moves");
                }
            }
            finally
            {
                MovementDiagnostics.StepPaceSlowCheck.On = false;
                MovementDiagnostics.StepPaceSlowCheck.Sink = null;
                MovementDiagnostics.StepPaceSlowCheck.Reset();
            }
        }

        [Fact]
        public void StepPaceSlow_Check_Is_Silent_Without_Step_Drain()
        {
            List<DrainPacket> path = DrainPath(7, 20, _ => 650, 30, run: false, turnEvery: 5, turnPackets: false, start: NOW + 1000);
            MovementDiagnostics.StepPaceSlowCheck.On = true;
            MovementDiagnostics.StepPaceSlowCheck.Sink = _ => { };
            MovementDiagnostics.StepPaceSlowCheck.Reset();

            try
            {
                Drain(false, false, path, "pace 650", slow: true);
                MovementDiagnostics.StepPaceSlowCheck.Steps.Should().Be(0);
            }
            finally
            {
                MovementDiagnostics.StepPaceSlowCheck.On = false;
                MovementDiagnostics.StepPaceSlowCheck.Sink = null;
                MovementDiagnostics.StepPaceSlowCheck.Reset();
            }
        }
#endif
    }
}
