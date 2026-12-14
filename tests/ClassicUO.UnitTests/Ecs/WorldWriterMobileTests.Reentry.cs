using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // mobile_reentry_step: a mobile swept at the edge of range that comes back one tile on is created where it was and walks in
    public partial class WorldWriterMobileTests
    {
        private static void WithReentry(bool on, System.Action body)
        {
            ReentryStep.OverrideForTests = on;

            try
            {
                body();
            }
            finally
            {
                ReentryStep.OverrideForTests = null;
            }
        }

        private static Mobile SweepAndReturn(World world, int backX, int backY, uint after, bool remove = false)
        {
            Time.Ticks = 100_000;
            // the player (the range centre) 18 tiles west: the mobile leaves at the edge of range
            world.RangeSize = new Microsoft.Xna.Framework.Point(1000 - 18, 1000);
            Mobile m = Spawn(world, NEWMOB, 0x12);

            if (remove)
            {
                world.Writer.RemoveMobile(m);
            }
            else
            {
                world.Writer.SweepMobile(m);
            }

            Time.Ticks += after;

            return Spawn(world, NEWMOB, 0x12, (ushort)backX, (ushort)backY);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Reentry_One_Tile_On_Walks_In_With_The_Switch_On(bool remove)
        {
            WithReentry(true, () =>
            {
                World world = BuildPlayer(out _);
                Mobile back = SweepAndReturn(world, 1001, 1000, 600, remove);

                back.X.Should().Be(1000);
                back.Y.Should().Be(1000);
                back.Steps.Count.Should().BeGreaterThan(0);
                back.GetEndPosition(out int x, out int y, out _, out _);
                x.Should().Be(1001);
                y.Should().Be(1000);
            });
        }

        [Fact]
        public void Reentry_Appears_On_The_New_Tile_With_The_Switch_Off()
        {
            WithReentry(false, () =>
            {
                World world = BuildPlayer(out _);
                Mobile back = SweepAndReturn(world, 1001, 1000, 600);

                back.X.Should().Be(1001);
                back.Steps.Count.Should().Be(0);
            });
        }

        [Theory]
        [InlineData(1002, 1000, 600)]   // farther than one tile
        [InlineData(1001, 1001, 2500)]  // after the window
        [InlineData(1000, 1000, 600)]   // the same tile: nothing to walk
        public void Reentry_Otherwise_Appears_As_Before(int x, int y, uint after)
        {
            WithReentry(true, () =>
            {
                World world = BuildPlayer(out _);
                Mobile back = SweepAndReturn(world, x, y, after);

                back.X.Should().Be((ushort)x);
                back.Y.Should().Be((ushort)y);
                back.Steps.Count.Should().Be(0);
            });
        }

        [Fact]
        public void Reentry_Another_Body_Appears_As_Before_And_The_Entry_Is_Consumed()
        {
            WithReentry(true, () =>
            {
                World world = BuildPlayer(out _);
                Time.Ticks = 100_000;
                world.Writer.SweepMobile(Spawn(world, NEWMOB, 0x12));
                Time.Ticks += 300;
                Mobile other = Spawn(world, NEWMOB, 0x13, 1001, 1000);
                other.X.Should().Be(1001);
                other.Steps.Count.Should().Be(0);

                world.Reentry.TryTake(NEWMOB, 0x12, Time.Ticks, out _).Should().BeFalse();
            });
        }

        [Fact]
        public void Reentry_Is_Not_Recorded_With_The_Switch_Off()
        {
            WithReentry(false, () =>
            {
                World world = BuildPlayer(out _);
                Time.Ticks = 100_000;
                world.Writer.SweepMobile(Spawn(world, NEWMOB, 0x12));
                world.Reentry.TryTake(NEWMOB, 0x12, Time.Ticks, out _).Should().BeFalse();
            });
        }

        // the time out of range is no pause: a return up to the end of the window keeps the pace and the next move samples on
        [Theory]
        [InlineData(true, 650u)]
        [InlineData(true, 1500u)]
        [InlineData(false, 650u)]
        public void Reentry_Keeps_The_Learned_Step_Pace_With_The_Switch_On(bool on, uint away)
        {
            StepDrain.OverrideForTests = true;

            try
            {
                WithReentry(on, () =>
                {
                    World world = BuildPlayer(out _);
                    Time.Ticks = 100_000;
                    Mobile m = Spawn(world, NEWMOB, 0x12);

                    for (int k = 1; k <= 7; k++)
                    {
                        Time.Ticks += 650;
                        m.ClearSteps();
                        world.Writer.UpsertMobile(m, NEWMOB, 0x12, 0, (ushort)(1000 + k), 1000, 0, Direction.East, 0, ClassicUO.Game.Data.Flags.None, out _, out WorldWriter.Placement pl);
                        world.Writer.PlaceMobile(pl);
                    }

                    StepDrain.Cadence(m.StepCadence).Should().Be(650);
                    world.Writer.SweepMobile(m);
                    Time.Ticks += away;
                    Mobile back = Spawn(world, NEWMOB, 0x12, 1008, 1000);

                    StepDrain.Cadence(back.StepCadence).Should().Be(on ? 650 : 0);
                    back.StepCadence.LastMove.Should().Be(on ? Time.Ticks : back.StepCadence.LastMove);

                    Time.Ticks += 650;
                    world.Writer.UpsertMobile(back, NEWMOB, 0x12, 0, 1009, 1000, 0, Direction.East, 0, ClassicUO.Game.Data.Flags.None, out _, out WorldWriter.Placement next);
                    world.Writer.PlaceMobile(next);
                    StepDrain.Cadence(back.StepCadence).Should().Be(on ? 650 : 0, "the move after the return samples 650 ms, no pause");
                });
            }
            finally
            {
                StepDrain.OverrideForTests = null;
            }
        }

        // step_drain's held run (a stall, then short samples) is carried through a reentry, its window moved with the samples
        [Fact]
        public void Reentry_Carries_A_Held_Run()
        {
            StepDrain.OverrideForTests = true;

            try
            {
                WithReentry(true, () =>
                {
                    World world = BuildPlayer(out _);
                    Time.Ticks = 100_000;
                    Mobile m = Spawn(world, NEWMOB, 0x12);
                    int x = 1000;

                    // walking (table 400): five moves at 400 ms, a 900 ms stall (over FAST_LEAD_PCT), two held moves 40 ms apart
                    foreach (int gap in new[] { 400, 400, 400, 400, 400, 900, 40, 40 })
                    {
                        Time.Ticks += (uint)gap;
                        m.ClearSteps();
                        world.Writer.UpsertMobile(m, NEWMOB, 0x12, 0, (ushort)++x, 1000, 0, Direction.East, 0, ClassicUO.Game.Data.Flags.None, out _, out WorldWriter.Placement pl);
                        world.Writer.PlaceMobile(pl);
                    }

                    ClassicUO.Ecs.StepCadence before = m.StepCadence;
                    before.Held.Should().Be(3);
                    world.Writer.SweepMobile(m);
                    Time.Ticks += 1500;
                    Mobile back = Spawn(world, NEWMOB, 0x12, (ushort)(x + 1), 1000);

                    back.StepCadence.Held.Should().Be(before.Held);
                    (back.StepCadence.HeldUntil - back.StepCadence.LastMove).Should().Be(before.HeldUntil - before.LastMove);
                });
            }
            finally
            {
                StepDrain.OverrideForTests = null;
            }
        }

        // a hide, a mount or a death next to the player: the reveal or dismount one tile on appears as before
        [Theory]
        [InlineData(0)]
        [InlineData(15)]
        public void Reentry_Near_The_Player_Is_Not_Remembered(int fromPlayer)
        {
            WithReentry(true, () =>
            {
                World world = BuildPlayer(out _);
                Time.Ticks = 100_000;
                world.RangeSize = new Microsoft.Xna.Framework.Point(1000 - fromPlayer, 1000);
                world.Writer.RemoveMobile(Spawn(world, NEWMOB, 0x12));
                world.Reentry.TryTake(NEWMOB, 0x12, Time.Ticks, out _).Should().BeFalse();

                Time.Ticks += 300;
                Mobile back = Spawn(world, NEWMOB, 0x12, 1001, 1000);
                back.X.Should().Be(1001);
                back.Steps.Count.Should().Be(0);
            });
        }

        // the edge is the smaller of the client's view range and the server's update range, less the margin
        [Theory]
        [InlineData(24, 16)]
        [InlineData(18, 16)]
        [InlineData(10, 8)]
        public void Reentry_Edge_Distance(int viewRange, int edge)
        {
            ReentryStep.EdgeDistance(viewRange).Should().Be(edge);
        }

        [Theory]
        [InlineData(15, false)]
        [InlineData(16, true)]
        [InlineData(19, true)]
        public void Reentry_Is_Remembered_From_The_Edge_On(int fromPlayer, bool remembered)
        {
            WithReentry(true, () =>
            {
                World world = BuildPlayer(out _);
                world.ClientViewRange = 18;
                Time.Ticks = 100_000;
                world.RangeSize = new Microsoft.Xna.Framework.Point(1000 - fromPlayer, 1000);
                world.Writer.SweepMobile(Spawn(world, NEWMOB, 0x12));
                world.Reentry.TryTake(NEWMOB, 0x12, Time.Ticks, out _).Should().Be(remembered);
            });
        }

        [Fact]
        public void Reentry_Is_Forgotten_When_The_World_Clears()
        {
            WithReentry(true, () =>
            {
                World world = BuildPlayer(out _);
                Time.Ticks = 100_000;
                world.Writer.SweepMobile(Spawn(world, NEWMOB, 0x12));
                world.Reentry.Clear();
                world.Reentry.TryTake(NEWMOB, 0x12, Time.Ticks, out _).Should().BeFalse();
            });
        }

#if CUO_DEVTOOLS
        // CUO_REENTRY_STEP_CHECK with the switch off: removals are remembered and each return logs the old placement next to
        // the new, but the mobile appears on the packet's tile as before
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Reentry_Check_Logs_The_Old_And_New_Placement_Without_Changing_It(bool on)
        {
            var lines = new System.Collections.Generic.List<string>();
            MovementDiagnostics.ReentryStepCheck.On = true;
            MovementDiagnostics.ReentryStepCheck.Sink = lines.Add;
            MovementDiagnostics.ReentryStepCheck.Reset();

            try
            {
                WithReentry(on, () =>
                {
                    World world = BuildPlayer(out _);
                    Mobile back = SweepAndReturn(world, 1001, 1000, 600);

                    back.X.Should().Be(on ? (ushort)1000 : (ushort)1001);
                    (back.Steps.Count > 0).Should().Be(on);
                });

                MovementDiagnostics.ReentryStepCheck.Removals.Should().Be(1);
                MovementDiagnostics.ReentryStepCheck.Returns.Should().Be(1);
                MovementDiagnostics.ReentryStepCheck.Stepped.Should().Be(1);
                lines.Should().Contain(l => l.Contains("removed at 1000,1000, 18 tiles from the player"));
                lines.Should().Contain(l => l.Contains("was at 1000,1000 | old: appears at 1001,1000 | new: created at 1000,1000 and steps to 1001,1000"));
                lines.Should().Contain(l => l.Contains($"mobile_reentry_step {(on ? "on" : "off")}"));
                MovementDiagnostics.ReentryStepCheck.Summary().Should().Contain("returns within 2000 ms 1 (one tile away, placement different 1; same tile 0; farther 0)");
            }
            finally
            {
                MovementDiagnostics.ReentryStepCheck.On = false;
                MovementDiagnostics.ReentryStepCheck.Sink = null;
                MovementDiagnostics.ReentryStepCheck.Reset();
            }
        }

        [Fact]
        public void Reentry_Check_Counts_Same_Tile_And_Farther_Returns()
        {
            MovementDiagnostics.ReentryStepCheck.On = true;
            MovementDiagnostics.ReentryStepCheck.Sink = _ => { };
            MovementDiagnostics.ReentryStepCheck.Reset();

            try
            {
                WithReentry(false, () =>
                {
                    SweepAndReturn(BuildPlayer(out _), 1000, 1000, 600);
                    SweepAndReturn(BuildPlayer(out _), 1003, 1000, 600);
                });

                MovementDiagnostics.ReentryStepCheck.Same.Should().Be(1);
                MovementDiagnostics.ReentryStepCheck.Far.Should().Be(1);
                MovementDiagnostics.ReentryStepCheck.Stepped.Should().Be(0);
            }
            finally
            {
                MovementDiagnostics.ReentryStepCheck.On = false;
                MovementDiagnostics.ReentryStepCheck.Sink = null;
                MovementDiagnostics.ReentryStepCheck.Reset();
            }
        }
#endif
    }
}
