using System;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Game
{
    // step_drain's pure rules: the learned pace (StepDrain.NoteArrival, Cadence) and the front step's duration
    public class StepDrainTests
    {
        private readonly ITestOutputHelper _output;

        public StepDrainTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static StepCadence Learn(params int[] intervals)
        {
            StepCadence c = default;
            uint t = 1000;
            StepDrain.NoteArrival(ref c, t, true, false, false);

            foreach (int i in intervals)
            {
                t += (uint)i;
                StepDrain.NoteArrival(ref c, t, true, false, false);
            }

            return c;
        }

        [Fact]
        public void Nothing_Is_Learned_Before_Five_Samples()
        {
            StepDrain.Cadence(Learn(200, 200, 200, 200)).Should().Be(0);
            StepDrain.Cadence(Learn(200, 200, 200, 200, 200)).Should().Be(200);
        }

        [Fact]
        public void One_Short_Interval_Does_Not_Speed_It_Up()
        {
            StepDrain.Cadence(Learn(400, 400, 400, 400, 60)).Should().Be(400);
            StepDrain.Cadence(Learn(400, 400, 400, 400, 400, 400, 400, 100)).Should().Be(400);
        }

        [Fact]
        public void A_Sustained_Faster_Pace_Is_Learned()
        {
            StepDrain.Cadence(Learn(400, 400, 400, 400, 400, 200, 200, 200, 200)).Should().BeGreaterOrEqualTo(300);
            StepDrain.Cadence(Learn(400, 400, 400, 400, 400, 200, 200, 200, 200, 200)).Should().BeLessThan(300).And.BeGreaterOrEqualTo(200);
            StepDrain.Cadence(Learn(400, 400, 400, 400, 400, 200, 200, 200, 200, 200, 200, 200, 200)).Should().Be(200);
        }

        [Fact]
        public void Three_Short_Intervals_After_A_Slow_Pace_Take_The_Fast_Path()
        {
            const int table = MovementSpeed.STEP_DELAY_WALK;

            // the mean of eight still says 650; the newest three say 200 (the slowest of them)
            StepDrain.FastPace(Learn(650, 650, 650, 650, 650, 200, 210), table).Should().Be(0, "two short intervals are not a charge");
            StepDrain.FastPace(Learn(650, 650, 650, 650, 650, 200, 210, 190), table).Should().Be(210);
            StepDrain.Cadence(Learn(650, 650, 650, 650, 650, 200, 210, 190)).Should().Be(650);
            StepDrain.Pace(Learn(650, 650, 650, 650, 650, 200, 210, 190), table).Should().Be(210);

            // every sample below the snap pace (280 ms walking), their mean FAST_MARGIN_MS below it (250 ms)
            int snap = table * StepDrain.SNAP_PCT / 100;
            int edge = snap - StepDrain.FAST_MARGIN_MS;
            StepDrain.FastPace(Learn(650, 650, 650, edge - 1, edge - 1, edge - 1), table).Should().Be(edge - 1);
            StepDrain.FastPace(Learn(650, 650, 650, edge, edge, edge), table).Should().Be(0, "the mean is not below the margin");
            StepDrain.FastPace(Learn(650, 650, 650, 180, snap - 1, 180), table).Should().Be(snap - 1, "a charge's own jitter keeps it");
            StepDrain.FastPace(Learn(650, 650, 650, 100, snap, 100), table).Should().Be(0, "a sample at the snap pace ends it");

            // a slower newest interval ends it
            StepDrain.FastPace(Learn(650, 650, 650, 200, 200, 200, 400), table).Should().Be(0);
        }

        [Fact]
        public void The_Fast_Path_Needs_A_Lead_Sample_No_Longer_Than_FAST_LEAD_PCT()
        {
            const int table = MovementSpeed.STEP_DELAY_RUN;
            int lead = table * StepDrain.FAST_LEAD_PCT / 100;

            // every sample short (a restart, then held moves): no sample starts the run, Cadence decides
            StepDrain.FastPace(Learn(100, 100, 100), table).Should().Be(0);
            StepDrain.FastPace(Learn(100, 100, 100, 100, 100, 100), table).Should().Be(0);

            // the sample before the run of short ones: a pace (fires) or a stall (does not), however long the run
            StepDrain.FastPace(Learn(lead, 100, 100, 100), table).Should().Be(100);
            StepDrain.FastPace(Learn(lead + 1, 100, 100, 100), table).Should().Be(0);
            StepDrain.FastPace(Learn(200, lead + 1, 100, 100, 100, 100, 100), table).Should().Be(0);
            StepDrain.FastPace(Learn(lead + 1, 100, 200, 100, 100, 100), table).Should().Be(100, "a pace sample after the stall starts a new run");
        }

        // the jitter bound of the fast path: J over 0.45 P + 1.5 FAST_MARGIN_MS (StepDrain.FAST_SAMPLES)
        public static int JitterBound(int table) => (table * 45 + 150 * StepDrain.FAST_MARGIN_MS) / 100;

        // arrivals of a walker held to the table, +-jitter each, no turns (every move a sample unless it folds)
        private static int JitterFires(bool run, bool mounted, int jitter, int walks, int seed)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
            var rnd = new Random(seed);
            int fires = 0;

            for (int walk = 0; walk < walks; walk++)
            {
                StepCadence c = default;
                uint nominal = 100000, prev = 0;

                for (int k = 0; k < 60; k++)
                {
                    nominal += (uint)table;
                    uint t = (uint)Math.Max((long)prev, nominal + rnd.Next(-jitter, jitter + 1));
                    StepDrain.NoteArrival(ref c, t, true, run, mounted);
                    prev = t;

                    if (StepDrain.FastPace(in c, table) > 0)
                    {
                        fires++;
                    }
                }
            }

            return fires;
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void Arrival_Jitter_Up_To_The_Bound_Never_Takes_The_Fast_Path(bool run, bool mounted)
        {
            int bound = JitterBound(MovementSpeed.TimeToCompleteMovement(run, mounted));
            JitterFires(run, mounted, bound, 500, 1).Should().Be(0, "J = {0} ms is at the bound", bound);
            JitterFires(run, mounted, bound - 10, 500, 2).Should().Be(0);
        }

        // over the bound the fast path can fire: how often (per arrival) at 1.25 and 1.5 times it
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void Arrival_Jitter_Over_The_Bound_Can_Take_The_Fast_Path(bool run, bool mounted)
        {
            int bound = JitterBound(MovementSpeed.TimeToCompleteMovement(run, mounted));
            int at125 = JitterFires(run, mounted, bound * 5 / 4, 500, 3);
            int at150 = JitterFires(run, mounted, bound * 3 / 2, 500, 4);
            _output.WriteLine($"run {run} mounted {mounted}: bound {bound} ms; fires per 30000 arrivals at {bound * 5 / 4} ms {at125}, at {bound * 3 / 2} ms {at150}");

            at150.Should().BeGreaterThan(0, "the bound is the real edge, not a loose one");
        }

        // a walker held to the table whose connection stalls (under or over RESET_GAP_MS), the held moves then arriving
        // 25-60 ms apart: the stall's sample (or the restart) starts their run, so the fast path never fires in any mode
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void A_Stall_And_Its_Held_Moves_Never_Take_The_Fast_Path(bool run, bool mounted)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
            int cadenceFast = 0, cadenceFastLong = 0, cadenceFastInRun = 0, held4 = 0;

            foreach (int stall in new[] { 300, 500, 700, 900, 990, 1200, 1650, 1850, 2050 })
            {
                foreach (int spacing in new[] { 25, 26, 30, 40, 60 })
                {
                    foreach (int jitter in new[] { 0, 20 })
                    {
                        var rnd = new Random(stall + spacing + jitter);
                        StepCadence c = default;
                        uint start = 100000, release = start + 10 * (uint)table + (uint)stall, prev = 0;
                        int heldCount = 0;

                        for (int k = 0; k < 40; k++)
                        {
                            uint t = start + (uint)(k * table + rnd.Next(-jitter, jitter + 1));

                            if (k > 10 && t < release)
                            {
                                t = release + (uint)(heldCount++ * spacing);
                            }

                            t = Math.Max(t, prev);
                            StepDrain.NoteArrival(ref c, t, true, run, mounted);
                            prev = t;

                            StepDrain.FastPace(in c, table).Should().Be(0, "stall {0} ms, held moves {1} ms apart, jitter {2}", stall, spacing, jitter);

                            if (StepDrain.Cadence(in c) is int p && p > 0 && p * 100 < table * StepDrain.SNAP_PCT)
                            {
                                if (c.Held > 1)
                                {
                                    cadenceFastInRun++;
                                }
                                else if (stall <= StepDrain.RESET_GAP_MS)
                                {
                                    cadenceFast++;
                                }
                                else
                                {
                                    cadenceFastLong++;
                                }
                            }
                        }

                        if (heldCount >= 4)
                        {
                            held4++;
                        }
                    }
                }
            }

            held4.Should().BeGreaterThan(0, "some stalls hold four or more moves");
            _output.WriteLine($"run {run} mounted {mounted}: stalls holding 4+ moves {held4}; arrivals where Cadence was below the snap pace: " +
                              $"outside a held run {cadenceFast} (stalls over RESET_GAP_MS: {cadenceFastLong}), inside one {cadenceFastInRun}");
            // Cadence is never fooled once the held run of a stall up to RESET_GAP_MS has closed; after a longer stall only a
            // mounted runner's run of 16+ held moves outlasts the window (StepCadence.HeldUntil: RESET_GAP_MS + the table)
            cadenceFast.Should().Be(0);
            cadenceFastLong.Should().Be(run && mounted ? cadenceFastLong : 0);
            cadenceFastLong.Should().BeLessOrEqualTo(25);
        }

        // a front step of `duration` ms started at 1000 with `behind` moves queued behind it (east, one tile each) and
        // `turns` turn entries at the end
        private static ClassicUO.Ecs.Steps Backlog(ushort duration, int behind, int turns = 0)
        {
            var s = new ClassicUO.Ecs.Steps { Count = (byte)(1 + behind + turns), LastStepTime = 1000, FrontDuration = duration };

            for (int k = 0; k <= behind; k++)
            {
                s.Ring[k] = new StepEntry { X = (ushort)(1001 + k), Y = 1000, Direction = 2 };
            }

            for (int k = 0; k < turns; k++)
            {
                s.Ring[1 + behind + k] = new StepEntry { X = (ushort)(1001 + behind), Y = 1000, Direction = (byte)(k % 2 == 0 ? 3 : 2) };
            }

            return s;
        }

        [Fact]
        public void CutBacklog_Needs_Two_Moves_Behind()
        {
            ClassicUO.Ecs.Steps s = Backlog(400, 1);
            StepDrain.CutBacklog(in s, false, false, 1100, out int d, out uint start).Should().BeFalse();
            d.Should().Be(400);
            start.Should().Be(1000u);

            // turn entries are no moves
            s = Backlog(400, 1, 2);
            StepDrain.CutBacklog(in s, false, false, 1100, out _, out _).Should().BeFalse();
        }

        [Theory]
        // walking, 100 ms into a 400 ms step, two moves behind: the tile at 1/2 the pace (200 ms), the rest (3/4) in 150 ms
        [InlineData(2, 1100u, 200, 1050u)]
        // three behind (four entries, MAX_STEP_COUNT - 1): 1/3 (132 ms), the rest in 99 ms
        [InlineData(3, 1100u, 132, 1067u)]
        // 1 ms in: the rest (399 ms of 400) in 199 ms, rounded down; the step lasts 199 ms and keeps its walked share
        [InlineData(2, 1001u, 199, 1001u)]
        public void CutBacklog_Walks_The_Rest_At_The_New_Pace_Without_A_Jump(int behind, uint now, int expected, uint expectedStart)
        {
            ClassicUO.Ecs.Steps s = Backlog(400, behind);
            StepDrain.CutBacklog(in s, false, false, now, out int d, out uint start).Should().BeTrue();
            d.Should().Be(expected);
            start.Should().Be(expectedStart);

            // the walked share is kept (no jump back or forward), and the step ends no later than at twice the table speed
            ((double)(now - start) / d).Should().BeApproximately((double)(now - 1000) / 400, 0.01);
            int finish = (int)(start + d - now);
            finish.Should().BeLessOrEqualTo(StepDrain.CatchUp(MovementSpeed.STEP_DELAY_WALK, 400 - (int)(now - 1000), 400));
        }

        [Fact]
        public void CutBacklog_Judges_Again_Only_When_Shorter()
        {
            // already at the backlog pace: no change; past its end: no change
            ClassicUO.Ecs.Steps s = Backlog(200, 2);
            StepDrain.CutBacklog(in s, false, false, 1100, out _, out _).Should().BeFalse();
            s = Backlog(400, 3);
            StepDrain.CutBacklog(in s, false, false, 1400, out _, out _).Should().BeFalse();
        }

        // arrivals at the given gaps after a first move, in one mode
        private static StepCadence Arrive(bool run, bool mounted, params int[] gaps)
        {
            StepCadence c = default;
            uint t = 1000;
            StepDrain.NoteArrival(ref c, t, true, run, mounted);

            foreach (int g in gaps)
            {
                t += (uint)g;
                StepDrain.NoteArrival(ref c, t, true, run, mounted);
            }

            return c;
        }

        [Fact]
        public void A_Held_Run_After_A_Stall_Is_Dropped_When_The_Pace_Returns()
        {
            // running (table 200): eight samples at 200, a 900 ms stall (over FAST_LEAD_PCT), four held moves 40 ms apart
            StepCadence c = Arrive(true, false, 200, 200, 200, 200, 200, 200, 200, 200, 900, 40, 40, 40, 40);
            c.Held.Should().Be(5, "four short samples since the stall");
            // the newest sample at the pace closes the run: its four samples go, the pace is the one before the stall. The ring
            // had wrapped (thirteen samples): the four left are 200, 200, 200 and the 900 ms stall, then the new 200; the mean
            // sums those slots back from Next, (4 * 200 + 900) / 5
            c = Arrive(true, false, 200, 200, 200, 200, 200, 200, 200, 200, 900, 40, 40, 40, 40, 200);
            c.Held.Should().Be(0);
            c.Count.Should().Be(StepCadence.SAMPLES - 4 + 1);
            StepDrain.Cadence(in c).Should().Be(340);

            // a run longer than the ring empties it
            c = Arrive(true, true, 100, 100, 100, 100, 100, 100, 900, 40, 40, 40, 40, 40, 40, 40, 40, 40, 100);
            c.Count.Should().Be(1);
            StepDrain.Cadence(in c).Should().Be(0);
        }

        // a chase after an idle pause (the reviewer's cases): a run of short samples still going RESET_GAP_MS + the table
        // after the pause is real pace, so one slower interval later no longer drops it. Against the same arrivals with no
        // pause before them (no held run), the chase has on average at most one more arrival at the table
        [Theory]
        [InlineData(false, false, 200, 0)]
        [InlineData(false, false, 200, 30)]
        [InlineData(true, false, 100, 30)]
        [InlineData(true, false, 100, 50)]
        [InlineData(true, true, 55, 30)]
        [InlineData(false, false, 250, 30)]
        public void A_Chase_After_A_Pause_Keeps_Its_Pace(bool run, bool mounted, int pace, int jitter)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
            int held = 0, plain = 0;

            for (int seed = 0; seed < 300; seed++)
            {
                foreach (bool pause in new[] { true, false })
                {
                    var r = new Random(seed);
                    StepCadence c = default;

                    if (pause)
                    {
                        StepDrain.NoteArrival(ref c, 100000, true, run, mounted);
                    }

                    uint x = 101500, prev = 0, first = 0;

                    for (int k = 0; k < 80; k++)
                    {
                        uint a = (uint)Math.Max(prev + 1, x + k * pace + r.Next(-jitter, jitter + 1));
                        StepDrain.NoteArrival(ref c, a, true, run, mounted);
                        prev = a;
                        first = k == 0 ? a : first;
                        int p = StepDrain.Pace(in c, table);
                        bool atTable = !(p > 0 && p * 100 < table * StepDrain.SNAP_PCT);

                        if (k >= 10 && atTable)
                        {
                            if (pause)
                            {
                                held++;
                            }
                            else
                            {
                                plain++;
                            }
                        }

                        if (pause && a - first > StepDrain.RESET_GAP_MS + table)
                        {
                            c.Held.Should().BeLessOrEqualTo(1, "the chase is real pace after the window");
                        }
                    }
                }
            }

            _output.WriteLine($"run {run} mounted {mounted} pace {pace} jitter {jitter}: arrivals at the table from the 10th, after a pause {held}, without {plain}");
            held.Should().BeLessOrEqualTo(plain + 300, "on average at most one arrival per chase more");
        }

        [Fact]
        public void A_Pause_Arms_The_Held_Run_But_A_Real_Charge_Still_Learns()
        {
            StepCadence c = Arrive(false, false, 650, 650, 650);
            StepDrain.NoteArrival(ref c, c.LastMove + 1500, true, false, false);
            c.Held.Should().Be(1, "a pause is a stall");

            // a charge at 200 ms after the pause: learned from the fifth sample on, as before
            for (int k = 0; k < 5; k++)
            {
                StepDrain.NoteArrival(ref c, c.LastMove + 200, true, false, false);
            }

            StepDrain.Cadence(in c).Should().Be(200);

            // a new run/mount mode is no stall
            c = Arrive(false, false, 400, 400);
            StepDrain.NoteArrival(ref c, c.LastMove + 200, true, true, false);
            c.Held.Should().Be(0);
        }

        [Fact]
        public void Same_Tick_Bursts_And_Turn_Adjacent_Intervals_Are_Not_Samples()
        {
            StepCadence c = Learn(100, 100, 100, 100, 100);
            c.Count.Should().Be(5);
            uint t = c.LastMove;

            // a burst: two moves in one tick
            StepDrain.NoteArrival(ref c, t + 5, true, false, false);
            c.Count.Should().Be(5);

            // a turn, then a move 10 ms later: the turn-adjacent move is no sample either; the next move's sample spans both
            // folded moves from the anchor (as if they were no moves: never a faster pace)
            StepDrain.NoteArrival(ref c, t + 60, false, false, false);
            StepDrain.NoteArrival(ref c, t + 70, true, false, false);
            c.Count.Should().Be(5);
            c.Anchor.Should().Be(t);
            StepDrain.NoteArrival(ref c, t + 170, true, false, false);
            c.Count.Should().Be(6);
            c.Anchor.Should().Be(t + 170);
            StepDrain.Cadence(in c).Should().Be((5 * 100 + 170) / 6);
        }

        [Fact]
        public void A_Pause_Or_A_Mode_Change_Restarts_The_Samples()
        {
            StepCadence c = Learn(200, 200, 200, 200);
            StepDrain.NoteArrival(ref c, c.LastMove + 1500, true, false, false);
            c.Count.Should().Be(0);
            StepDrain.Cadence(in c).Should().Be(0);

            c = Learn(200, 200, 200, 200);
            StepDrain.NoteArrival(ref c, c.LastMove + 200, true, true, false);
            c.Count.Should().Be(0);
            c.Mode.Should().Be(StepDrain.Mode(true, false));
        }

        [Theory]
        // not learned: the table
        [InlineData(400, 0, 0, 0, 400, false)]
        // learned and clearly faster: the pace; slower or near the table: the table
        [InlineData(400, 200, 0, 0, 200, false)]
        [InlineData(400, 600, 0, 0, 400, false)]
        [InlineData(100, 90, 0, 0, 100, false)]
        [InlineData(100, 75, 0, 0, 100, false)]
        [InlineData(100, 65, 0, 0, 65, false)]
        [InlineData(200, 120, 0, 0, 120, false)]
        // a move behind the front: drained to 3/4; a backlog of k (BACKLOG_MOVES or more): to 1/k
        [InlineData(100, 0, 1, 0, 75, true)]
        [InlineData(400, 200, 1, 50, 150, true)]
        [InlineData(400, 200, 2, 50, 100, true)]
        [InlineData(400, 0, 3, 0, 132, true)]
        // never below 50 ms
        [InlineData(200, 30, 0, 0, 50, false)]
        [InlineData(200, 60, 1, 0, 50, true)]
        public void The_Front_Duration(int table, int cadence, int behind, int since, int expected, bool drained)
        {
            StepDrain.Duration(table, cadence, behind, since, out bool d).Should().Be(expected);
            d.Should().Be(drained);
        }

        [Fact]
        public void Duration_Zero_Is_The_Old_Decision()
        {
            // Duration 0 is the old timing: the table less the frame delay
            StepInput i = default;
            i.Front = new StepEntry { X = 11, Y = 10, Direction = (byte)Direction.East };
            i.X = 10;
            i.Y = 10;
            i.Count = 1;
            i.LastStepTime = 1000;
            StepRules.Decide(in i, 1000 + 400 - 16, 16, out StepDecision a);
            a.Remove.Should().BeTrue();
            StepRules.Decide(in i, 1000 + 400 - 17, 16, out a);
            a.Remove.Should().BeFalse();

            // a fixed duration: exactly that long, no frame subtracted
            i.Duration = 200;
            StepRules.Decide(in i, 1000 + 199, 16, out a);
            a.Remove.Should().BeFalse();
            StepRules.Decide(in i, 1000 + 200, 16, out a);
            a.Remove.Should().BeTrue();
        }

        [Fact]
        public void The_Next_Step_Starts_Where_It_Was_Due_At_Most_A_Frame_Back()
        {
            StepDrain.NextStepTime(1000, 200, 1210, 16).Should().Be(1200u);
            StepDrain.NextStepTime(1000, 200, 1300, 16).Should().Be(1284u);
            StepDrain.NextStepTime(1000, 200, 1200, 16).Should().Be(1200u);
        }
    
        // step_pace_slow: a steady pace clearly slower than the table is used, up to SLOW_MAX_MS, only with nothing queued
        // behind the step; without one (0: not steady) never longer than the table, whatever the cadence
        [InlineData(400, 600, 0, 0, 0, 400)]
        [InlineData(400, 600, 0, 0, 600, 600)]
        [InlineData(400, 440, 0, 0, 440, 400)]
        [InlineData(400, 1500, 0, 0, 1500, 1000)]
        [InlineData(400, 0, 0, 0, 0, 400)]
        [InlineData(400, 200, 0, 0, 200, 200)]
        // a move queued behind: not stretched, drained as without the switch (the reviewer's 450 ms case is 300 ms)
        [InlineData(400, 600, 1, 0, 600, 300)]
        [Theory]
        public void The_Slow_Front_Duration(int table, int cadence, int behind, int since, int slowPace, int expected)
        {
            StepDrain.Duration(table, cadence, behind, since, slowPace, out _).Should().Be(expected);
        }

        private static StepCadence Samples(params int[] gaps)
        {
            var c = new StepCadence { Mode = 1 };

            foreach (int g in gaps)
            {
                c.Samples[c.Next] = (ushort)g;
                c.Next = (byte)((c.Next + 1) % StepCadence.SAMPLES);
                c.Count = (byte)Math.Min(c.Count + 1, StepCadence.SAMPLES);
            }

            return c;
        }

        // step_pace_slow: the steady-pace rule over all eight samples; an AI timer's intervals qualify, a tap-walker's or one
        // stall's do not
        [Theory]
        [InlineData(new[] { 650, 650, 650, 650, 650, 650, 650, 650 }, 650)]
        [InlineData(new[] { 620, 690, 640, 660, 700, 650, 630, 680 }, 660)]   // +-40 ms: spread 80
        [InlineData(new[] { 590, 710, 640, 660, 700, 650, 610, 680 }, 0)]     // spread 120: over the floor and 12 % of 660
        [InlineData(new[] { 420, 520, 450, 480, 500, 470, 440, 490 }, 480)]   // +-50 ms: spread 100, the floor
        [InlineData(new[] { 420, 530, 450, 480, 500, 470, 440, 490 }, 0)]     // spread 110: over the floor and 12 % of 480
        [InlineData(new[] { 860, 960, 880, 900, 965, 910, 870, 930 }, 910)]   // spread 105 within 12 % of 910 (109)
        [InlineData(new[] { 650, 650, 650, 650, 650, 650, 650 }, 0)]          // seven: not all learned yet
        [InlineData(new[] { 520, 910, 640, 780, 1000, 700, 860, 590 }, 0)]    // tap-walker
        [InlineData(new[] { 400, 400, 400, 400, 400, 400, 400, 900 }, 0)]     // one stall
        [InlineData(new[] { 900, 650, 650, 650, 650, 650, 650, 650, 650 }, 650)] // the stall left the eight samples
        [InlineData(new[] { 300, 500, 380, 470, 420, 350, 450, 400 }, 0)]     // +-100 ms jitter around a table pace
        public void The_Steady_Slow_Pace(int[] gaps, int expected)
        {
            StepCadence c = Samples(gaps);
            StepDrain.SlowPace(in c).Should().Be(expected);
        }

        [InlineData(80, 400, 400, 80)]
        [InlineData(80, 200, 400, 80)]
        [InlineData(80, 600, 400, 120)]
        [InlineData(80, 1000, 400, 200)]
        [InlineData(80, 2000, 400, 200)]
        [Theory]
        public void The_Slow_Walk_Frame_Delay(int delay, int duration, int table, int expected)
        {
            StepDrain.WalkFrameDelay(delay, duration, table).Should().Be(expected);
        }

        // step_pace_slow: CutStretched on a hand-made record (walking, unmounted: table 400 ms, CatchUp 100 ms); the queued
        // move arrived at `at` after an interval of `newest` ms (0: no sample, e.g. a burst or a new mode)
        private static ClassicUO.Ecs.Steps Front(ushort duration, bool stretched, bool queued, uint start, uint at, int newest)
        {
            var s = new ClassicUO.Ecs.Steps { Count = (byte)(queued ? 2 : 1), LastStepTime = start, FrontDuration = duration, FrontStretched = stretched };
            s.Ring[0] = new StepEntry { X = 1001, Y = 1000, Direction = 2 };
            s.Ring[1] = new StepEntry { X = 1002, Y = 1000, Direction = 2 };
            s.Cadence.LastMove = at;

            if (newest > 0)
            {
                s.Cadence = Samples(newest, newest, newest, newest, newest, newest, newest, newest);
                s.Cadence.Anchor = at;
                s.Cadence.LastMove = at;
            }

            return s;
        }

        [Fact]
        public void An_Unstretched_Step_With_A_Move_Queued_Is_Not_Cut()
        {
            // mounted mid-step: 400 ms is longer than the mounted walk's 200 ms table, but the step was never stretched
            ClassicUO.Ecs.Steps s = Front(400, false, true, 1000, 1100, 100);
            StepDrain.CutStretched(in s, false, true, 1100, out int d, out uint start).Should().Be(StretchCut.None);
            d.Should().Be(400);
            start.Should().Be(1000u);
        }

        [Fact]
        public void A_Stretched_Step_With_Nothing_Queued_Is_Not_Cut()
        {
            ClassicUO.Ecs.Steps s = Front(650, true, false, 1000, 1000, 650);
            StepDrain.CutStretched(in s, false, false, 1300, out _, out _).Should().Be(StretchCut.None);
        }

        [Theory]
        // 400 ms into an 800 ms step, the move after 400 ms: half the tile left, walked in CatchUp (100 ms): a 200 ms step
        // from 1300, so at 1400 it is still half walked, and it ends at 1500
        [InlineData(800, 1400, 400, 200, 1300u)]
        // 50 ms in, a burst (no sample): the switch-off duration (the drained table, 300 ms) bounds the end: 250 ms more
        [InlineData(800, 1050, 0, 266, 1034u)]
        public void A_Stretched_Step_With_An_Early_Move_Catches_Up_Without_A_Jump(int duration, uint at, int newest, int expected, uint expectedStart)
        {
            ClassicUO.Ecs.Steps s = Front((ushort)duration, true, true, 1000, at, newest);
            StepDrain.CutStretched(in s, false, false, at, out int d, out uint start).Should().Be(StretchCut.Cut);
            d.Should().Be(expected);
            start.Should().Be(expectedStart);

            // the walked share is unchanged, the end is now + finish
            ((double)(at - start) / d).Should().BeApproximately((double)(at - 1000) / duration, 0.01);
        }

        // nothing to shorten: at the step's end or past it; not a cut and not jitter, judged again next frame
        [Theory]
        [InlineData(1650u)]
        [InlineData(1700u)]
        public void A_Stretched_Step_With_Nothing_Left_To_Shorten_Is_Not_Judged(uint at)
        {
            ClassicUO.Ecs.Steps s = Front(650, true, true, 1000, at, 450);
            StepDrain.CutStretched(in s, false, false, at, out int d, out uint start).Should().Be(StretchCut.None);
            d.Should().Be(650);
            start.Should().Be(1000u);
        }

        // the catch-up is a speed: a long stretched step cut just past (switch-off end - the old fixed 100 / 25 ms) walks
        // the rest at no more than twice the table speed, on foot (table 400) and mounted running (table 100)
        [Theory]
        [InlineData(false, false, 1000, 210)]
        [InlineData(false, false, 1000, 260)]
        [InlineData(true, true, 400, 51)]
        [InlineData(true, true, 1000, 60)]
        public void A_Cut_Stretched_Step_Walks_The_Rest_At_Most_Twice_The_Table_Speed(bool run, bool mounted, int duration, int elapsed)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
            uint at = 1000 + (uint)elapsed;
            ClassicUO.Ecs.Steps s = Front((ushort)duration, true, true, 1000, at, 0);
            s.Cadence.Mode = StepDrain.Mode(run, mounted);
            StepDrain.CutStretched(in s, run, mounted, at, out int d, out uint start).Should().Be(StretchCut.Cut);

            int finish = (int)(start + d - at);
            double share = (duration - elapsed) / (double)duration;
            double perFrame = share / finish * 16, tablePerFrame = 16.0 / table;
            perFrame.Should().BeLessOrEqualTo(tablePerFrame * StepDrain.CATCHUP_SPEED + 1e-9);
            ((double)(at - start) / d).Should().BeApproximately((double)elapsed / duration, 0.01, "the walked share is kept");
        }

        [Theory]
        [InlineData(650, 600)]    // 50 ms short
        [InlineData(650, 550)]    // 100 ms short: the edge of the band (max(12 % of 650, 100 ms))
        [InlineData(1000, 880)]   // 120 ms short: within 12 % of 1000
        [InlineData(650, 700)]    // late
        public void A_Stretched_Step_With_A_Jitter_Early_Move_Keeps_Its_Timing(int duration, int newest)
        {
            ClassicUO.Ecs.Steps s = Front((ushort)duration, true, true, 1000, 1000 + (uint)newest, newest);
            StepDrain.CutStretched(in s, false, false, 1000 + (uint)newest, out int d, out uint start).Should().Be(StretchCut.JitterSkip);
            d.Should().Be(duration);
            start.Should().Be(1000u);
        }
    }
}
