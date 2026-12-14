using System;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Game
{
    // step_drain's fast-path lead limit (StepDrain.FastLeadPct) against its two sides: a ModernUO NPC's wander before a charge
    // should qualify, a short stall's held moves should not
    public class StepDrainLeadTests
    {
        private readonly ITestOutputHelper _output;

        public StepDrainLeadTests(ITestOutputHelper output)
        {
            _output = output;
        }

        // ModernUO idle wander: an AI tick every 400-500 ms moves one tile on a quarter of them, in a random direction (a turn
        // packet first when it changes); then a charge in the same mode from the next tick, `pace` ms +- 30 apart, a turn
        // packet before a move with chance `turns`. Qualifies: the fast path fires within the charge's first six moves.
        // Eligible: the last wander move within RESET_GAP_MS (otherwise the samples restart and Cadence decides).
        private static (int Qualified, int Eligible, int Charges) WanderToCharge(bool run, bool mounted, int pace, double turns, int seeds)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted), qualified = 0, eligible = 0;

            for (int seed = 0; seed < seeds; seed++)
            {
                var r = new Random(seed);
                StepCadence c = default;
                uint t = 100_000;
                int dir = 0;
                int ticks = 20 + r.Next(60);

                for (int k = 0; k < ticks; k++)
                {
                    t += (uint)r.Next(400, 501);

                    if (r.Next(4) == 0)
                    {
                        int nd = r.Next(8);

                        if (nd != dir)
                        {
                            StepDrain.NoteArrival(ref c, t, false, run, mounted);
                            dir = nd;
                        }

                        StepDrain.NoteArrival(ref c, t, true, run, mounted);
                    }
                }

                t += (uint)r.Next(400, 501);
                bool lead = (int)(t - c.LastMove) <= StepDrain.RESET_GAP_MS;
                bool fired = false;
                uint prev = t;

                for (int k = 0; k < 6; k++)
                {
                    uint a = k == 0 ? t : (uint)Math.Max(prev + 1, t + k * pace + r.Next(-30, 31));

                    if (r.NextDouble() < turns)
                    {
                        StepDrain.NoteArrival(ref c, a, false, run, mounted);
                    }

                    StepDrain.NoteArrival(ref c, a, true, run, mounted);
                    prev = a;
                    fired |= StepDrain.FastPace(in c, table) > 0;
                }

                qualified += fired ? 1 : 0;
                eligible += lead ? 1 : 0;
            }

            return (qualified, eligible, seeds);
        }

        // stalls of 1.8-2.8 table steps with +-40-60 ms arrival jitter, the held moves 26-60 ms apart (720 per mode): the
        // runs in which the fast path fired
        private static int ShortStallFires(bool run, bool mounted)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted), fires = 0;

            foreach (int pct in new[] { 180, 200, 220, 240, 260, 280 })
            {
                foreach (int jitter in new[] { 40, 60 })
                {
                    foreach (int spacing in new[] { 26, 40, 60 })
                    {
                        for (int seed = 0; seed < 20; seed++)
                        {
                            var r = new Random(seed * 7919 + pct * 31 + spacing + jitter);
                            StepCadence c = default;
                            uint release = (uint)(10 * table + table * pct / 100), prev = 0;
                            int held = 0;
                            bool fired = false;

                            for (int k = 0; k < 40; k++)
                            {
                                uint a = (uint)(k * table + r.Next(-jitter, jitter + 1));

                                if (k > 10 && k * table < release)
                                {
                                    a = release + (uint)(held++ * spacing);
                                }

                                a = Math.Max(a, prev + 1);
                                StepDrain.NoteArrival(ref c, 100_000 + a, true, run, mounted);
                                prev = a;
                                fired |= StepDrain.FastPace(in c, table) > 0;
                            }

                            fires += fired ? 1 : 0;
                        }
                    }
                }
            }

            return fires;
        }

        [Fact]
        public void The_Lead_Limit_Is_Wide_On_Foot_Only()
        {
            StepDrain.FastLeadPct(MovementSpeed.TimeToCompleteMovement(false, false)).Should().Be(StepDrain.FAST_LEAD_WIDE_PCT);
            StepDrain.FastLeadPct(MovementSpeed.TimeToCompleteMovement(true, false)).Should().Be(StepDrain.FAST_LEAD_PCT);
            StepDrain.FastLeadPct(MovementSpeed.TimeToCompleteMovement(false, true)).Should().Be(StepDrain.FAST_LEAD_PCT);
            StepDrain.FastLeadPct(MovementSpeed.TimeToCompleteMovement(true, true)).Should().Be(StepDrain.FAST_LEAD_PCT);
        }

        // on foot, a charge at 200 ms after a wander: every eligible charge qualifies without turns in the charge, most with
        // them; the wander's turn packets do not block it (a move after a turn at or above the snap pace is sampled)
        [Theory]
        [InlineData(200, 0.0, 95)]
        [InlineData(200, 0.25, 60)]
        [InlineData(250, 0.0, 80)]
        public void A_Wander_Before_A_Charge_On_Foot_Qualifies(int pace, double turns, int minEligiblePct)
        {
            var (q, el, n) = WanderToCharge(false, false, pace, turns, 2000);
            _output.WriteLine($"on foot, charge {pace} ms, turns {turns}: qualified {q} of {n} ({q * 100 / n}%), of the eligible {q * 100 / el}%");
            (q * 100 / el).Should().BeGreaterOrEqualTo(minEligiblePct);
        }

        [Theory]
        [InlineData(false, false, 0)]
        [InlineData(true, false, 1)]
        [InlineData(false, true, 1)]
        [InlineData(true, true, 0)]
        public void A_Short_Stall_Seldom_Takes_The_Fast_Path(bool run, bool mounted, int maxFires)
        {
            int fires = ShortStallFires(run, mounted);
            _output.WriteLine($"run {run} mounted {mounted}: short stalls with a fast-path fire {fires} of 720");
            fires.Should().BeLessOrEqualTo(maxFires);
        }
    }
}
