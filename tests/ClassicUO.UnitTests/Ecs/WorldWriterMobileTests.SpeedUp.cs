using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // step_drain: a mobile that learned a slow pace and speeds up (StepDrain.FastPace) recovers within about one tile of the
    // switch-off lag, while a bad connection still teaches no fast pace
    public partial class WorldWriterMobileTests
    {
        // an NPC wanders at 650 ms a tile, then charges at 200 ms (walking, or with the Running bit as ModernUO sends it);
        // step_drain off (the queued-steps-as-mounted guess) keeps one move in flight plus the newest
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void StepDrain_Wander_Then_Charge_Lags_At_Most_One_Tile_More_Than_Off(bool run, bool slow)
        {
            const int wander = 12;
            List<DrainPacket> path = GapPath(Enumerable.Range(0, wander + 20).Select(k => k < wander ? 650 : 200), k => run && k >= wander);
            DrainResult off = Drain(false, false, path, "charge");
            DrainResult on = Drain(true, false, path, "charge", slow);
            Report("step_drain off", off);
            Report("step_drain on", on);

            on.Lags.Max().Should().BeLessOrEqualTo(off.Lags.Max() + 1);
            on.LagAtLastArrival.Should().BeLessOrEqualTo(off.LagAtLastArrival + 1);
            on.Rejected.Should().Be(0);
            on.Steps.Should().OnlyContain(s => s.Duration >= 150, "no step faster than a drained 200 ms pace");

            if (run)
            {
                // the Running bit restarts the samples and the running table (200 ms) is the charge's pace: nothing to
                // speed up, the fast path has no sample before the run and stays out
                on.Paces.Should().OnlyContain(p => p.Fast == 0);
            }
            else
            {
                on.FastSteps.Should().BeGreaterThan(0, "the walking charge recovers through the fast path");
                on.Paces.Skip(wander + 2).Take(3).Should().OnlyContain(p => p.Fast > 0, "from the third short interval");
            }
        }

        // a mobile running at 400 ms (twice the running table) speeds up to 100 ms, still running: the fast path in run mode
        [Fact]
        public void StepDrain_Running_Speed_Up_Takes_The_Fast_Path()
        {
            const int before = 12;
            List<DrainPacket> path = GapPath(Enumerable.Range(0, before + 25).Select(k => k < before ? 400 : 100), _ => true);
            DrainResult off = Drain(false, false, path, "run speed-up");
            DrainResult on = Drain(true, false, path, "run speed-up");
            Report("step_drain off", off);
            Report("step_drain on", on);

            on.FastSteps.Should().BeGreaterThan(0);
            on.Lags.Max().Should().BeLessOrEqualTo(off.Lags.Max() + 1);
            on.Rejected.Should().Be(0);
        }

        // the same with +-30 ms arrival jitter, over 20 seeds: every one within a tile of step_drain off, and the fast path
        // fires in each
        [Fact]
        public void StepDrain_Jittered_Charge_Lags_At_Most_One_Tile_More_Than_Off()
        {
            int worst = 0;

            for (int seed = 1; seed <= 20; seed++)
            {
                List<DrainPacket> path = DrainPath(seed, 32, k => k < 12 ? 650 : 200, 30, run: false, turnEvery: 0, turnPackets: false, start: NOW + 1000);
                DrainResult off = Drain(false, false, path, $"charge seed {seed}");
                DrainResult on = Drain(true, false, path, $"charge seed {seed}");

                on.Lags.Max().Should().BeLessOrEqualTo(off.Lags.Max() + 1, "seed {0}", seed);
                on.FastSteps.Should().BeGreaterThan(0, "seed {0}", seed);
                on.Rejected.Should().Be(0);
                worst = Math.Max(worst, on.Lags.Max() - off.Lags.Max());
            }

            _output.WriteLine($"worst lag over step_drain off: {worst}");
        }

        // a walker learned at 800 ms speeds up to the table: nothing to catch up, so the lag stays one move in flight
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StepDrain_Speed_Up_From_800_To_400_Keeps_Up(bool slow)
        {
            List<DrainPacket> path = GapPath(Enumerable.Range(0, 30).Select(k => k < 10 ? 800 : 400));
            DrainResult on = Drain(true, false, path, "speed-up", slow);
            Report("step_drain on", on);

            on.Lags.Max().Should().BeLessOrEqualTo(2);
            on.MaxQueueBefore.Should().BeLessOrEqualTo(1);
            on.Steps.Where(s => !s.Drained).Should().OnlyContain(s => s.Duration >= MovementSpeed.STEP_DELAY_WALK);
        }

        // 40 table-paced moves east; the connection stalls `stall` ms after move 10, and the moves due meanwhile arrive at its
        // end, 25-60 ms apart (`held` of them)
        private static List<DrainPacket> StallPath(int table, int stall, int seed, bool run, out int held)
        {
            var rnd = new Random(seed);
            var times = new List<uint>();
            uint start = NOW + 1000;
            uint release = start + 10 * (uint)table + (uint)stall;
            uint prev = 0;
            held = 0;

            for (int k = 0; k < 40; k++)
            {
                uint a = start + (uint)(k * table);

                if (k > 10 && a < release)
                {
                    a = Math.Max(release, prev + (uint)rnd.Next(25, 61));
                    held++;
                }

                a = Math.Max(a, prev);
                times.Add(a);
                prev = a;
            }

            return ArrivalPath(times.Select(t => (t, run)));
        }

        // a table-paced mobile whose connection stalls, the held moves then arriving 25-60 ms apart: under RESET_GAP_MS (the
        // stall's own sample starts the held run; a running or mounted mobile holds 3-9 moves) or over it (the samples
        // restart, then 4+ held moves): no fast pace, and every undrained step keeps the table
        [Theory]
        [InlineData(false, false, 900)]
        [InlineData(true, false, 700)]
        [InlineData(true, false, 990)]
        [InlineData(false, true, 990)]
        [InlineData(true, true, 500)]
        [InlineData(true, true, 990)]
        [InlineData(false, false, 1650)]
        [InlineData(false, false, 2050)]
        [InlineData(true, true, 1300)]
        public void StepDrain_A_Stall_Teaches_No_Fast_Pace(bool run, bool mounted, int stall)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);

            for (int seed = 1; seed <= 3; seed++)
            {
                List<DrainPacket> path = StallPath(table, stall, seed, run, out int held);
                DrainResult off = Drain(false, mounted, path, $"stall {stall} run {run} mounted {mounted} seed {seed} held {held}");
                DrainResult r = Drain(true, mounted, path, $"stall {stall} run {run} mounted {mounted} seed {seed} held {held}");

                r.Paces.Should().OnlyContain(p => p.Fast == 0);
                // a backlog drains at half the pace and a near-full queue ends its front step at once (StepDrain.CutBacklog)
                r.Rejected.Should().BeLessOrEqualTo(off.Rejected);

                // the held run's samples are dropped once the pace returns (StepCadence.Held): outside the run no falsely fast pace
                r.Paces.Where(p => p.Held <= 1).Should().OnlyContain(p => p.Cadence == 0 || p.Cadence * 100 >= table * StepDrain.SNAP_PCT);
            }
        }

        // every mode, stalls from 300 ms to 2050 ms, three seeds: step_drain on never resets a mobile for a full step queue
        // more often than off, case by case
        [Fact]
        public void StepDrain_Stall_Sweep_Never_Rejects_More_Than_Off()
        {
            int on = 0, off = 0, cases = 0, better = 0;

            foreach (var (run, mounted) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                foreach (int stall in new[] { 300, 500, 700, 900, 990, 1200, 1650, 2050 })
                {
                    for (int seed = 1; seed <= 3; seed++)
                    {
                        int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
                        List<DrainPacket> path = StallPath(table, stall, seed, run, out int held);
                        DrainResult f = Drain(false, mounted, path, "off");
                        DrainResult n = Drain(true, mounted, path, "on");

                        n.Rejected.Should().BeLessOrEqualTo(f.Rejected, "run {0} mounted {1} stall {2} seed {3} ({4} held)", run, mounted, stall, seed, held);
                        cases++;
                        on += n.Rejected;
                        off += f.Rejected;
                        better += n.Rejected < f.Rejected ? 1 : 0;
                    }
                }
            }

            _output.WriteLine($"{cases} stalls: full-queue resets step_drain on {on}, off {off}; fewer than off in {better}");
        }

        // table-paced walkers (on foot, running, mounted, mounted running) with arrival jitter at the fast path's bound
        // (0.45 P + 1.5 FAST_MARGIN_MS) and no turns: the fast path never fires. Their undrained steps keep the table where
        // the jitter is also within Cadence's own bound (3/4 of the table, StepDrain.SNAP_PCT)
        [Theory]
        [InlineData(false, false, 225)]
        [InlineData(true, false, 135)]
        [InlineData(false, true, 135)]
        [InlineData(true, true, 90)]
        public void StepDrain_Table_Paced_Walker_Never_Takes_The_Fast_Path(bool run, bool mounted, int jitter)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);

            for (int seed = 1; seed <= 10; seed++)
            {
                List<DrainPacket> path = DrainPath(seed, 60, _ => table, jitter, run, turnEvery: 0, turnPackets: false, start: NOW + 1000);
                DrainResult r = Drain(true, mounted, path, $"table run {run} mounted {mounted} seed {seed}");

                r.Paces.Should().OnlyContain(p => p.Fast == 0);

                if (jitter * 4 <= table * 3)
                {
                    r.Steps.Where(s => !s.Drained).Should().OnlyContain(s => s.Duration >= table - 2);
                }
            }
        }
    }
}
