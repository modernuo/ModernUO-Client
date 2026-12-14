using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // step_pace_slow: an early move cuts a stretched step short, only a steady pace is stretched, and a bad connection does
    // not teach a pace that stretches or visibly shortens a table-paced walker's steps
    public partial class WorldWriterMobileTests
    {
        // moves east from (1000,1000) at the given arrival times
        private static List<DrainPacket> ArrivalPath(IEnumerable<(uint Time, bool Run)> arrivals)
        {
            var list = new List<DrainPacket>();
            int x = 1000;

            foreach ((uint t, bool run) in arrivals)
            {
                list.Add(new DrainPacket { Time = t, X = ++x, Y = 1000, Dir = Direction.East, Run = run });
            }

            return list;
        }

        private static List<DrainPacket> GapPath(IEnumerable<int> gaps, Func<int, bool> run = null)
        {
            uint t = NOW + 1000;
            var times = new List<(uint, bool)>();
            int k = 0;

            foreach (int g in gaps)
            {
                t += (uint)g;
                times.Add((t, run != null && run(k)));
                k++;
            }

            return ArrivalPath(times);
        }

        private void Report(string name, DrainResult r)
        {
            _output.WriteLine($"{name}: lags [{string.Join(",", r.Lags)}] max queue {r.MaxQueueBefore} lag at last {r.LagAtLastArrival}");
            _output.WriteLine($"  durations [{string.Join(",", r.Steps.Select(s => s.Drained ? s.Duration + "d" : s.Duration.ToString()))}]");
            _output.WriteLine($"  pace/steady/fast [{string.Join(",", r.Paces.Select(p => p.Cadence + "/" + p.Steady + "/" + p.Fast))}]");
        }

        // an NPC wanders at 650 ms a tile, then charges at 200 ms (walking, or with the Running bit as ModernUO sends it)
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StepPaceSlow_Wander_Then_Charge_Lags_No_More_Than_Without_It(bool run)
        {
            const int wander = 12;
            List<DrainPacket> path = GapPath(Enumerable.Range(0, wander + 20).Select(k => k < wander ? 650 : 200), k => run && k >= wander);
            DrainResult off = Drain(true, false, path, "charge", slow: false);
            DrainResult on = Drain(true, false, path, "charge", slow: true);
            Report("off", off);
            Report("on", on);

            on.Steps.Take(wander).Should().Contain(s => s.Duration == 650, "the wander is stretched");
            for (int k = wander; k < on.Lags.Count; k++)
            {
                on.Lags[k].Should().BeLessOrEqualTo(off.Lags[k] + 1, "move {0}: at most one partial step behind slow-off", k);
            }

            on.LagAtLastArrival.Should().BeLessOrEqualTo(off.LagAtLastArrival + 1);
            on.MaxQueueBefore.Should().BeLessOrEqualTo(off.MaxQueueBefore);
            on.Rejected.Should().Be(0);
        }

        // the reviewer's case: a walker learned at 800 ms speeds up to the table (400 ms)
        [Fact]
        public void StepPaceSlow_Speed_Up_From_800_To_400_Lags_No_More_Than_Without_It()
        {
            const int slow = 10;
            List<DrainPacket> path = GapPath(Enumerable.Range(0, slow + 20).Select(k => k < slow ? 800 : 400));
            DrainResult off = Drain(true, false, path, "speed-up", slow: false);
            DrainResult on = Drain(true, false, path, "speed-up", slow: true);
            Report("off", off);
            Report("on", on);

            // the cut step walks its last part in CatchUp instead of ending at once: at most one partial step more than
            // slow-off at any arrival, and the queue never longer
            for (int k = slow; k < on.Lags.Count; k++)
            {
                on.Lags[k].Should().BeLessOrEqualTo(off.Lags[k] + 1, "move {0}", k);
            }

            on.LagAtLastArrival.Should().BeLessOrEqualTo(off.LagAtLastArrival + 1);
            on.MaxQueueBefore.Should().Be(off.MaxQueueBefore);
        }

#if CUO_DEVTOOLS
        [Fact]
        public void StepPaceSlow_Check_Counts_The_Cut()
        {
            List<DrainPacket> path = GapPath(Enumerable.Range(0, 20).Select(k => k < 10 ? 800 : 400));
            MovementDiagnostics.StepPaceSlowCheck.On = true;
            var lines = new List<string>();
            MovementDiagnostics.StepPaceSlowCheck.Sink = lines.Add;
            MovementDiagnostics.StepPaceSlowCheck.Reset();

            try
            {
                Drain(true, false, path, "speed-up", slow: true);
                // the first early move (400 ms into the 800 ms step) leaves 100 ms (CatchUp) for the rest of the tile: a 200 ms
                // step that is half walked; the steady moves before it are jitter and keep their timing
                MovementDiagnostics.StepPaceSlowCheck.EarlyCuts.Should().Be(1);
                MovementDiagnostics.StepPaceSlowCheck.JitterSkips.Should().BeGreaterThan(0);
                lines.Should().Contain(l => l.Contains("early move: stretched step cut from 800 ms to 2"));
            }
            finally
            {
                MovementDiagnostics.StepPaceSlowCheck.On = false;
                MovementDiagnostics.StepPaceSlowCheck.Sink = null;
                MovementDiagnostics.StepPaceSlowCheck.Reset();
            }
        }
#endif

        // a player tapping a walk with uneven gaps (500-1000 ms) is never stretched: the gaps are not steady
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void StepPaceSlow_Tap_Walker_Is_Not_Stretched(int seed)
        {
            var rnd = new Random(seed);
            List<DrainPacket> path = GapPath(Enumerable.Range(0, 30).Select(_ => rnd.Next(500, 1001)));
            DrainResult on = Drain(true, false, path, "tap", slow: true);
            Report("tap", on);

            on.Steps.Should().OnlyContain(s => s.Duration <= MovementSpeed.STEP_DELAY_WALK);
        }

        public enum Connection { StallBurst, StallSpaced, Jitter }

        // another mobile walking at the table pace (400 ms) over a bad connection:
        // StallBurst: two 600-900 ms stalls, the held moves then arrive within 25 ms of each other;
        // StallSpaced: the same, the held moves 30-60 ms apart (just over BURST_MS: each gives a short sample);
        // Jitter: every arrival +-100 ms
        private static List<DrainPacket> BadConnectionPath(Connection c, int seed)
        {
            var rnd = new Random(seed);
            uint start = NOW + 1000;
            var nominal = Enumerable.Range(0, 40).Select(k => start + (uint)(k * MovementSpeed.STEP_DELAY_WALK)).ToList();
            var times = new List<uint>();

            if (c == Connection.Jitter)
            {
                uint prev = 0;

                foreach (uint t in nominal)
                {
                    uint a = (uint)Math.Max(prev, t + rnd.Next(-100, 101));
                    times.Add(a);
                    prev = a;
                }
            }
            else
            {
                var stalls = new[] { (At: 10, Ms: rnd.Next(600, 901)), (At: 25, Ms: rnd.Next(600, 901)) };
                uint release = 0, prev = 0;

                for (int k = 0; k < nominal.Count; k++)
                {
                    foreach (var s in stalls)
                    {
                        if (k == s.At + 1)
                        {
                            release = nominal[s.At] + (uint)s.Ms;
                        }
                    }

                    uint a = nominal[k];

                    if (a < release)
                    {
                        // held: arrives with the release
                        a = Math.Max(release, prev + (uint)(c == Connection.StallBurst ? rnd.Next(0, StepDrain.BURST_MS) : rnd.Next(30, 61)));
                        a = Math.Max(a, release);
                    }

                    a = Math.Max(a, prev);
                    times.Add(a);
                    prev = a;
                }
            }

            return ArrivalPath(times.Select(t => (t, false)));
        }

        [Theory]
        [InlineData(Connection.StallBurst, 1)]
        [InlineData(Connection.StallBurst, 2)]
        [InlineData(Connection.StallSpaced, 1)]
        [InlineData(Connection.StallSpaced, 2)]
        [InlineData(Connection.Jitter, 1)]
        [InlineData(Connection.Jitter, 2)]
        public void StepPaceSlow_Bad_Connection_Does_Not_Stretch_Or_Visibly_Shorten(Connection c, int seed)
        {
            List<DrainPacket> path = BadConnectionPath(c, seed);
            DrainResult off = Drain(true, false, path, $"{c} {seed}", slow: false);
            DrainResult on = Drain(true, false, path, $"{c} {seed}", slow: true);
            _output.WriteLine($"arrivals [{string.Join(",", path.Select(q => (int)(q.Time - path[0].Time)))}]");
            Report("slow off", off);
            Report("slow on", on);

            foreach (DrainResult r in new[] { off, on })
            {
                // never stretched; the learned pace never snaps below the table (a falsely fast pace)
                r.Steps.Should().OnlyContain(s => s.Duration <= MovementSpeed.STEP_DELAY_WALK);
                r.Paces.Should().OnlyContain(p => p.Cadence == 0 || p.Cadence * 100 >= MovementSpeed.STEP_DELAY_WALK * StepDrain.SNAP_PCT);
                r.Paces.Should().OnlyContain(p => p.Fast == 0, "the speed-up fast path never takes a bad connection for a charge");
                r.Steps.Where(s => !s.Drained).Should().OnlyContain(s => s.Duration == MovementSpeed.STEP_DELAY_WALK, "a shorter step is only a drained backlog");
                r.Rejected.Should().Be(0);
            }

            on.Completions.Should().Equal(off.Completions, "step_pace_slow changes nothing for a table-paced walker");
        }

        // the player's own mobile never learns a pace, so neither rule ever changes its steps
        [Fact]
        public void StepPaceSlow_The_Players_Own_Mobile_Learns_No_Pace()
        {
            StepDrain.OverrideForTests = true;
            StepDrain.SlowOverrideForTests = true;

            try
            {
                World world = BuildPlayer(out TestPlayer p);
                Time.Ticks = NOW;

                for (int k = 1; k <= 12; k++)
                {
                    Time.Ticks += 650;
                    world.Writer.UpsertMobile(p, MOB, 0x190, 0, (ushort)(1000 + k), 1000, 0, Direction.East, 0, ClassicUO.Game.Data.Flags.None, out _, out WorldWriter.Placement pl);
                    world.Writer.PlaceMobile(pl);
                }

                p.StepCadence.Mode.Should().Be(0);
                StepDrain.Cadence(p.StepCadence).Should().Be(0);
                StepDrain.SlowPace(p.StepCadence).Should().Be(0);
            }
            finally
            {
                StepDrain.OverrideForTests = null;
                StepDrain.SlowOverrideForTests = null;
            }
        }

#if CUO_DEVTOOLS
        // a steady walker (650 ms, +-30 ms arrival jitter): its early arrivals are jitter, so (almost) no step is cut, and the
        // drawn position never moves further in one frame than a table-paced walker's does
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void StepPaceSlow_Steady_Walker_Is_Not_Cut_And_Never_Jumps(int seed)
        {
            List<DrainPacket> path = DrainPath(seed, 40, _ => 650, 30, run: false, turnEvery: 0, turnPackets: false, start: NOW + 1000);
            DrainResult table = Drain(true, false, DrainPath(seed, 40, _ => MovementSpeed.STEP_DELAY_WALK, 0, run: false, turnEvery: 0, turnPackets: false, start: NOW + 1000), "table walker", slow: false);
            MovementDiagnostics.StepPaceSlowCheck.On = true;
            MovementDiagnostics.StepPaceSlowCheck.Sink = _ => { };
            MovementDiagnostics.StepPaceSlowCheck.Reset();

            try
            {
                DrainResult on = Drain(true, false, path, "steady 650", slow: true);
                long cuts = MovementDiagnostics.StepPaceSlowCheck.EarlyCuts, skips = MovementDiagnostics.StepPaceSlowCheck.JitterSkips;
                _output.WriteLine($"seed {seed}: judged {cuts + skips} (each would have been cut before), early-move cuts {cuts}, jitter kept {skips}; " +
                                  $"max frame advance {on.MaxFrameAdvance:F2} px, table walker {table.MaxFrameAdvance:F2} px");

                on.Steps.Should().Contain(s => s.Duration > MovementSpeed.STEP_DELAY_WALK, "the walk is stretched");
                cuts.Should().Be(0);
                on.MaxFrameAdvance.Should().BeLessOrEqualTo(table.MaxFrameAdvance + 0.01f);
            }
            finally
            {
                MovementDiagnostics.StepPaceSlowCheck.On = false;
                MovementDiagnostics.StepPaceSlowCheck.Sink = null;
                MovementDiagnostics.StepPaceSlowCheck.Reset();
            }
        }
#endif

        // a real early move never teleports: the rest of the tile takes at least CatchUp, so no frame moves further than
        // twice the table walk's frame advance (the catch-up is a run's pace)
        [Fact]
        public void StepPaceSlow_Early_Move_Catches_Up_Without_A_Jump()
        {
            List<DrainPacket> path = GapPath(Enumerable.Range(0, 20).Select(k => k < 10 ? 800 : 400));
            DrainResult table = Drain(true, false, GapPath(Enumerable.Range(0, 20).Select(_ => MovementSpeed.STEP_DELAY_WALK)), "table walker", slow: false);
            DrainResult on = Drain(true, false, path, "speed-up", slow: true);
            _output.WriteLine($"max frame advance {on.MaxFrameAdvance:F2} px, table walker {table.MaxFrameAdvance:F2} px");

            on.MaxFrameAdvance.Should().BeLessOrEqualTo(table.MaxFrameAdvance * 2 + 0.01f);
        }
    }
}
