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
        }

        // the same with +-30 ms arrival jitter, over seeds
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(7)]
        public void StepDrain_Jittered_Charge_Lags_At_Most_One_Tile_More_Than_Off(int seed)
        {
            List<DrainPacket> path = DrainPath(seed, 32, k => k < 12 ? 650 : 200, 30, run: false, turnEvery: 0, turnPackets: false, start: NOW + 1000);
            DrainResult off = Drain(false, false, path, $"charge seed {seed}");
            DrainResult on = Drain(true, false, path, $"charge seed {seed}");
            Report("step_drain off", off);
            Report("step_drain on", on);

            on.Lags.Max().Should().BeLessOrEqualTo(off.Lags.Max() + 1);
            on.Rejected.Should().Be(0);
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

        // a stall longer than RESET_GAP_MS on a table-paced walker: the three held moves (30-60 ms apart) restart the samples
        // and give short ones, which the fast path does not take for a charge
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void StepDrain_Long_Stall_Teaches_No_Fast_Pace(int seed)
        {
            var rnd = new Random(seed);
            var times = new List<uint>();
            uint start = NOW + 1000;
            uint release = start + 10 * MovementSpeed.STEP_DELAY_WALK + (uint)rnd.Next(1250, 1400);
            uint prev = 0;

            for (int k = 0; k < 30; k++)
            {
                uint a = start + (uint)(k * MovementSpeed.STEP_DELAY_WALK);

                if (k > 10 && a < release)
                {
                    a = Math.Max(release, prev + (uint)rnd.Next(30, 61));
                }

                a = Math.Max(a, prev);
                times.Add(a);
                prev = a;
            }

            List<DrainPacket> path = ArrivalPath(times.Select(t => (t, false)));
            DrainResult r = Drain(true, false, path, $"long stall {seed}");
            Report("step_drain on", r);

            r.Paces.Should().OnlyContain(p => p.Fast == 0);
            r.Steps.Where(s => !s.Drained).Should().OnlyContain(s => s.Duration == MovementSpeed.STEP_DELAY_WALK);
            r.Rejected.Should().Be(0);
        }

        // table-paced walkers (on foot, running, mounted) with arrival jitter keep the table: the fast path never fires, so
        // their steps are those of the Cadence-only rule
        [Theory]
        [InlineData(false, false, 100)]
        [InlineData(true, false, 100)]
        [InlineData(false, true, 100)]
        [InlineData(true, true, 60)]
        public void StepDrain_Table_Paced_Walker_Never_Takes_The_Fast_Path(bool run, bool mounted, int jitter)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);

            for (int seed = 1; seed <= 10; seed++)
            {
                List<DrainPacket> path = DrainPath(seed, 60, _ => table, jitter, run, turnEvery: 4, turnPackets: false, start: NOW + 1000);
                DrainResult r = Drain(true, mounted, path, $"table run {run} mounted {mounted} seed {seed}");

                r.Paces.Should().OnlyContain(p => p.Fast == 0);
                r.Steps.Where(s => !s.Drained).Should().OnlyContain(s => s.Duration >= table - 2);
            }
        }
    }
}
