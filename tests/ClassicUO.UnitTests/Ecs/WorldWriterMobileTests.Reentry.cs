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
    
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Reentry_Keeps_The_Learned_Step_Pace_With_The_Switch_On(bool on)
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
                    Time.Ticks += 650;
                    Mobile back = Spawn(world, NEWMOB, 0x12, 1008, 1000);

                    StepDrain.Cadence(back.StepCadence).Should().Be(on ? 650 : 0);
                });
            }
            finally
            {
                StepDrain.OverrideForTests = null;
            }
        }
    }
}
