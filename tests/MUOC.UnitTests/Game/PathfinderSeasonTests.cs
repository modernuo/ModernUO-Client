using FluentAssertions;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.UnitTests.Network.Packets;
using System.Collections.Generic;
using Xunit;

namespace MUOC.UnitTests.Game
{
    [Collection("SpanBuffersCollection")]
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

        // 573 (drawn as 1861 in winter) and 578 (drawn as 1866) are of the stock winter land table; on a real install the
        // first blocks only as the map's tile and the second only as the snow one
        [Theory]
        [InlineData(573, 1861, true, false)]
        [InlineData(578, 1866, false, true)]
        [InlineData(573, 1861, false, false)]
        [InlineData(573, 1861, true, true)]
        public void Snow_On_The_Land_Does_Not_Change_Where_One_Can_Walk(int map, int snow, bool mapBlocks, bool snowBlocks)
        {
            using var seam = new GameSeam(mapBlocks: 4);
            var land = seam.Game.UO.FileManager.TileData.LandData;
            if (mapBlocks) land[map].Flags = MUOC.Assets.TileFlag.Impassable;
            if (snowBlocks) land[snow].Flags = MUOC.Assets.TileFlag.Impassable;

            var world = new World();
            world.CreatePlayer(1, new List<MUOC.Assets.SkillEntry>());
            world.MapIndex = 0;
            world.Writer.MoveMobile(world.Player, 9, 9, 0);
            typeof(World).GetProperty(nameof(World.Season))!.SetValue(world, Season.Winter);
            var tile = Land.Create(world, (ushort)map);
            tile.Graphic.Should().Be((ushort)snow);
            world.Map.LoadEmptyChunkForTest(1, 1).AddGameObject(tile, 2, 1);

            Direction east = Direction.East;
            int x = 9, y = 9;
            sbyte z = 0;
            new Pathfinder(world).CanWalk(ref east, ref x, ref y, ref z).Should().Be(!mapBlocks);
        }
    }
}
