using FluentAssertions;
using MUOC.Game;
using MUOC.Game.GameObjects;
using Xunit;

namespace MUOC.UnitTests.Game
{
    public class PathfinderSeasonTests
    {
        [Fact]
        public void A_Tree_Drawn_As_Brambles_In_Fall_Still_Blocks_As_The_Tree()
        {
            var tree = new Static(new World());
            typeof(Static).GetProperty(nameof(Static.OriginalGraphic))!.SetValue(tree, (ushort)0x0C9E); // set by the map loader
            tree.SetGraphic(0x0D3F);

            tree.Graphic.Should().Be(0x0D3F);
            Pathfinder.CollisionGraphic(tree).Should().Be(0x0C9E);
        }
    }
}
