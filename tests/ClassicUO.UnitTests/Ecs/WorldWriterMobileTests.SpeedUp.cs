using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Xunit;
using EcsEntity = Friflo.Engine.ECS.Entity;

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
        // end, 25-60 ms apart (`held` of them). turnEvery > 0: the direction changes between East and SouthEast every
        // turnEvery moves, with a turn-only packet first (turnPackets, at the move's time) or within the move
        private static List<DrainPacket> StallPath(int table, int stall, int seed, bool run, out int held, int turnEvery = 0, bool turnPackets = false)
        {
            var rnd = new Random(seed);
            var list = new List<DrainPacket>();
            uint start = NOW + 1000;
            uint release = start + 10 * (uint)table + (uint)stall;
            uint prev = 0;
            int x = 1000, y = 1000;
            Direction dir = Direction.East;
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

                if (turnEvery > 0 && k > 0 && k % turnEvery == 0)
                {
                    dir = dir == Direction.East ? Direction.Down : Direction.East;

                    if (turnPackets)
                    {
                        list.Add(new DrainPacket { Time = a, X = x, Y = y, Dir = dir, Run = run, TurnOnly = true });
                    }
                }

                Pathfinder.GetNewXY((byte)dir, ref x, ref y);
                list.Add(new DrainPacket { Time = a, X = x, Y = y, Dir = dir, Run = run });
                prev = a;
            }

            return list;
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
                // a backlog drains faster (StepDrain.CutBacklog) and a move at a full queue completes the front step instead of
                // resetting: never more snapped distance than off, never a queue reset
                r.SnapPx.Should().BeLessOrEqualTo(off.SnapPx + 0.01f);
                r.Resets.Should().Be(0);

                // the held run's samples are dropped once the pace returns (StepCadence.Held): outside the run no falsely fast pace
                // (a mounted runner's 16+ held moves after a stall over RESET_GAP_MS outlast the window: StepDrainTests)
                if (!(run && mounted && stall > StepDrain.RESET_GAP_MS))
                {
                    r.Paces.Where(p => p.Held <= 1).Should().OnlyContain(p => p.Cadence == 0 || p.Cadence * 100 >= table * StepDrain.SNAP_PCT);
                }
            }
        }

        // every mode, stalls from 300 ms to 2050 ms, three seeds, straight, with a turn packet every third move or a direction
        // change within every fourth move, against step_drain off case by case: never more snapped distance (frames moving
        // over SNAP_PX), at most one snap more (a burst at a full queue: two skips where off resets once over many tiles),
        // never more queue resets; and in all no more snaps than off
        [Fact]
        public void StepDrain_Stall_Sweep_Snaps_No_More_Than_Off()
        {
            foreach (var (turnEvery, turnPackets, name) in new[] { (0, false, "straight"), (3, true, "turn packets"), (4, false, "direction changes") })
            {
                int snapsOn = 0, snapsOff = 0, fullOn = 0, fullOff = 0, resetsOn = 0, resetsOff = 0, cases = 0, more = 0;
                float pxOn = 0, pxOff = 0;

                foreach (var (run, mounted) in new[] { (false, false), (true, false), (false, true), (true, true) })
                {
                    foreach (int stall in new[] { 300, 500, 700, 900, 990, 1200, 1650, 2050 })
                    {
                        for (int seed = 1; seed <= 3; seed++)
                        {
                            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
                            List<DrainPacket> path = StallPath(table, stall, seed, run, out int held, turnEvery, turnPackets);
                            DrainResult f = Drain(false, mounted, path, "off");
                            DrainResult n = Drain(true, mounted, path, "on");
                            string which = $"{name}: run {run} mounted {mounted} stall {stall} seed {seed} ({held} held)";

                            n.SnapPx.Should().BeLessOrEqualTo(f.SnapPx + 0.01f, which);
                            n.Snaps.Should().BeLessOrEqualTo(f.Snaps + 1, which);
                            n.Resets.Should().BeLessOrEqualTo(f.Resets, which);

                            if (n.Snaps > f.Snaps)
                            {
                                more++;
                                _output.WriteLine($"  one snap more: {which}: on {n.Snaps} ({n.SnapPx:F0} px), off {f.Snaps} ({f.SnapPx:F0} px)");
                            }

                            cases++;
                            snapsOn += n.Snaps;
                            snapsOff += f.Snaps;
                            pxOn += n.SnapPx;
                            pxOff += f.SnapPx;
                            fullOn += n.Rejected;
                            fullOff += f.Rejected;
                            resetsOn += n.Resets;
                            resetsOff += f.Resets;
                        }
                    }
                }

                _output.WriteLine($"{name}, {cases} stalls: visible snaps step_drain on {snapsOn} ({pxOn:F0} px), off {snapsOff} ({pxOff:F0} px), cases with one more {more}; " +
                                  $"queue resets on {resetsOn}, off {resetsOff}; moves at a full queue on {fullOn}, off {fullOff}");
                snapsOn.Should().BeLessOrEqualTo(snapsOff, name);
                resetsOn.Should().BeLessOrEqualTo(resetsOff, name);
            }
        }

        // the mobile at (1000,1000) turned East and standing, its queue empty
        private static void FaceEast(World world, Mobile m)
        {
            Burst(world, m, (1000, 1000, Direction.East));

            for (int k = 0; k < 100 && m.Steps.Count > 0; k++)
            {
                Time.Ticks += FRAME_DELAY;
                world.StepSystem.TryRun(world, m, Time.Ticks, FRAME_DELAY, out _);
            }

            m.Steps.Count.Should().Be(0);
            m.Direction.Should().Be(Direction.East);
            Time.Ticks += 1000;
        }

        // packets 30 ms apart, nothing walked between them
        private static void Burst(World world, Mobile m, params (int X, int Y, Direction Dir)[] packets)
        {
            foreach (var (x, y, dir) in packets)
            {
                Time.Ticks += 30;
                world.Writer.UpsertMobile(m, MOB, 0x190, 0, (ushort)x, (ushort)y, 0, dir, 0x83EA, ClassicUO.Game.Data.Flags.None, out _, out WorldWriter.Placement pl);
                world.Writer.PlaceMobile(pl);
            }
        }

        // the drawn state after a burst: the ECS record matches the cache, and nothing is mid-step
        private static void ShouldStandConsistent(World world, Mobile m)
        {
            EcsEntity e = StepEntity(world, m);
            ref readonly Position p = ref e.GetComponent<Position>();
            (p.X, p.Y, p.Z).Should().Be((m.X, m.Y, m.Z));
            e.GetComponent<Facing>().Value.Should().Be((byte)m.Direction);
            m.Offset.X.Should().Be(0);
            m.Offset.Y.Should().Be(0);
            m.Offset.Z.Should().Be(0);
        }

        // a move next to the queue's end that finds the queue full (MAX_STEP_COUNT): step_drain on completes front entries
        // at once until the move's entries fit (the mobile stands on the last completed one's tile, facing its way) and
        // queues it behind the rest; off resets. Straight: the sixth move completes the first. Alternating East and SouthEast
        // queues a turn entry with each move: the fourth move finds five entries and completes one, the fifth finds six and
        // completes two (a turn entry and the second move), leaving the mobile on the second tile facing SouthEast
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void StepDrain_A_Move_At_A_Full_Queue_Completes_Front_Entries(bool on, bool turns)
        {
            StepDrain.OverrideForTests = on;

            try
            {
                World world = DrainWorld(false, out Mobile m);
                world.Writer.ThrowOnViolation = true;
                Time.Ticks = NOW + 1000;
                FaceEast(world, m);
                long skips = StepDrain.FullSkips;
                var path = new List<(int, int, Direction)>();
                int x = 1000, y = 1000;

                for (int k = 0; k < (turns ? 5 : Constants.MAX_STEP_COUNT + 1); k++)
                {
                    Direction dir = turns && k % 2 == 1 ? Direction.Down : Direction.East;
                    Pathfinder.GetNewXY((byte)dir, ref x, ref y);
                    path.Add((x, y, dir));
                }

                Burst(world, m, path.ToArray());
                ShouldStandConsistent(world, m);
                var last = path[^1];

                if (on)
                {
                    StepDrain.FullSkips.Should().Be(skips + (turns ? 2 : 1));
                    m.Steps.Count.Should().BeGreaterThan(0).And.BeLessOrEqualTo(ClassicUO.Ecs.Steps.CAPACITY);
                    (m.Steps.Back().X, m.Steps.Back().Y).Should().Be((last.Item1, last.Item2), "the move queued behind the rest");
                    // the first move (to path[0]) and, with turns, the turn entry before the second are completed
                    m.LastStepTime.Should().Be(Time.Ticks, "the next step starts now");
                }
                else
                {
                    // the reset to the last packet: straight, the sixth move; with turns, the fourth (the fifth then queues)
                    var at = path[turns ? 3 : Constants.MAX_STEP_COUNT];
                    ((int)m.X, (int)m.Y, m.Direction).Should().Be((at.Item1, at.Item2, at.Item3), "the reset");
                    m.Steps.Count.Should().Be(turns ? 2 : 0);
                }
            }
            finally
            {
                StepDrain.OverrideForTests = null;
            }
        }

        // at a full queue (five straight moves east, the queue ending at 1005 facing East): a turn-only packet at the queue's
        // end completes the front step and queues the turn (the mobile on 1001 facing East); a duplicate of the queue's end
        // changes nothing with the switch on (off resets to it)
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void StepDrain_A_Turn_Or_Duplicate_At_A_Full_Queue(bool on, bool duplicate)
        {
            StepDrain.OverrideForTests = on;

            try
            {
                World world = DrainWorld(false, out Mobile m);
                world.Writer.ThrowOnViolation = true;
                Time.Ticks = NOW + 1000;
                FaceEast(world, m);
                long skips = StepDrain.FullSkips;
                var path = new List<(int, int, Direction)>();

                for (int k = 1; k <= Constants.MAX_STEP_COUNT; k++)
                {
                    path.Add((1000 + k, 1000, Direction.East));
                }

                int end = 1000 + Constants.MAX_STEP_COUNT;
                path.Add((end, 1000, duplicate ? Direction.East : Direction.Down));
                Burst(world, m, path.ToArray());
                ShouldStandConsistent(world, m);

                if (!on)
                {
                    ((int)m.X, (int)m.Y, m.Direction).Should().Be((end, 1000, duplicate ? Direction.East : Direction.Down), "the reset");
                    m.Steps.Count.Should().Be(0);
                }
                else if (duplicate)
                {
                    StepDrain.FullSkips.Should().Be(skips);
                    ((int)m.X, (int)m.Y, m.Direction).Should().Be((1000, 1000, Direction.East), "nothing completed");
                    m.Steps.Count.Should().Be(Constants.MAX_STEP_COUNT);
                    (m.Steps.Back().X, m.Steps.Back().Direction).Should().Be((end, (byte)Direction.East));
                }
                else
                {
                    StepDrain.FullSkips.Should().Be(skips + 1);
                    ((int)m.X, (int)m.Y, m.Direction).Should().Be((1001, 1000, Direction.East), "the first move completed");
                    m.Steps.Count.Should().Be(Constants.MAX_STEP_COUNT);
                    (m.Steps.Back().X, m.Steps.Back().Direction).Should().Be((end, (byte)Direction.Down), "the turn queued");
                }
            }
            finally
            {
                StepDrain.OverrideForTests = null;
            }
        }

        // a packet on the queue's end tile at another z (a jump, not a step) at a full queue: the reset with the switch on
        [Fact]
        public void StepDrain_A_Z_Jump_At_A_Full_Queue_Resets()
        {
            StepDrain.OverrideForTests = true;

            try
            {
                World world = DrainWorld(false, out Mobile m);
                world.Writer.ThrowOnViolation = true;
                Time.Ticks = NOW + 1000;
                FaceEast(world, m);
                long skips = StepDrain.FullSkips;

                for (int k = 1; k <= Constants.MAX_STEP_COUNT; k++)
                {
                    Burst(world, m, (1000 + k, 1000, Direction.East));
                }

                Time.Ticks += 30;
                world.Writer.UpsertMobile(m, MOB, 0x190, 0, (ushort)(1000 + Constants.MAX_STEP_COUNT), 1000, 20, Direction.East, 0x83EA, ClassicUO.Game.Data.Flags.None, out _, out WorldWriter.Placement pl);
                world.Writer.PlaceMobile(pl);
                ShouldStandConsistent(world, m);

                StepDrain.FullSkips.Should().Be(skips);
                m.Steps.Count.Should().Be(0);
                ((int)m.X, (int)m.Z).Should().Be((1000 + Constants.MAX_STEP_COUNT, 20));
            }
            finally
            {
                StepDrain.OverrideForTests = null;
            }
        }

        // a teleport or a move more than one tile from the queue's end at a full queue: the reset to the packet's position
        // with the switch on as off (queued behind four entries it would snap 0.5-0.7 s late)
        [Theory]
        [InlineData(false, 20)]
        [InlineData(true, 20)]
        [InlineData(true, 2)]
        public void StepDrain_A_Teleport_At_A_Full_Queue_Resets_As_Off(bool on, int distance)
        {
            StepDrain.OverrideForTests = on;

            try
            {
                World world = DrainWorld(false, out Mobile m);
                world.Writer.ThrowOnViolation = true;
                Time.Ticks = NOW + 1000;
                FaceEast(world, m);
                long skips = StepDrain.FullSkips;
                var path = new List<(int, int, Direction)>();

                for (int k = 1; k <= Constants.MAX_STEP_COUNT; k++)
                {
                    path.Add((1000 + k, 1000, Direction.East));
                }

                path.Add((1000 + Constants.MAX_STEP_COUNT + distance, 1000, Direction.East));
                Burst(world, m, path.ToArray());
                ShouldStandConsistent(world, m);

                StepDrain.FullSkips.Should().Be(skips, "no skip");
                m.Steps.Count.Should().Be(0);
                ((int)m.X).Should().Be(1000 + Constants.MAX_STEP_COUNT + distance);
            }
            finally
            {
                StepDrain.OverrideForTests = null;
            }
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
