using System;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // step_drain's pure rules: the learned pace (StepDrain.NoteArrival, Cadence) and the front step's duration
    public class StepDrainTests
    {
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
        public void The_Fast_Path_Needs_An_Older_Sample()
        {
            // three short samples right after a restart (a stall over RESET_GAP_MS, then held moves) are not a charge
            StepDrain.FastPace(Learn(100, 100, 100), MovementSpeed.STEP_DELAY_WALK).Should().Be(0);
            StepDrain.FastPace(Learn(100, 100, 100, 100), MovementSpeed.STEP_DELAY_WALK).Should().Be(100);
        }

        [Theory]
        [InlineData(false, false, 100)]
        [InlineData(true, false, 100)]
        [InlineData(false, true, 100)]
        [InlineData(true, true, 60)]
        public void Arrival_Jitter_Around_The_Table_Never_Takes_The_Fast_Path(bool run, bool mounted, int jitter)
        {
            // FAST_SAMPLES back-to-back samples span at least 3 P - 2 J: all of them below the snap pace less the margin needs
            // J over 0.45 P + 1.5 FAST_MARGIN_MS
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
            var rnd = new Random(run ? 3 : 1);

            for (int walk = 0; walk < 200; walk++)
            {
                StepCadence c = default;
                uint nominal = 100000, prev = 0;

                for (int k = 0; k < 40; k++)
                {
                    nominal += (uint)table;
                    uint t = (uint)Math.Max((long)prev, nominal + rnd.Next(-jitter, jitter + 1));
                    StepDrain.NoteArrival(ref c, t, true, run, mounted);
                    prev = t;
                    StepDrain.FastPace(in c, table).Should().Be(0);
                }
            }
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
        // a move behind the front: drained to 3/4
        [InlineData(100, 0, 1, 0, 75, true)]
        [InlineData(400, 200, 2, 50, 150, true)]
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
