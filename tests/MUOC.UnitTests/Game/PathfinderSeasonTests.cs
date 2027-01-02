using FluentAssertions;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Network;
using MUOC.UnitTests.Network.Packets;
using System.Collections.Generic;
using Xunit;

namespace MUOC.UnitTests.Game
{
    [Collection("SpanBuffersCollection")]
    public class PathfinderSeasonTests
    {
        // what ModernUO blocks by (SeasonalStatics); flag: the server asks for the newer season art
        [Theory]
        [InlineData(true, (int)Season.Fall, false, 100, 0x0C9E, 0x0D3F)]        // o'hii tree: brambles
        [InlineData(true, (int)Season.Fall, true, 100, 0x0C9E, 0xA65C)]
        [InlineData(true, (int)Season.Fall, true, 100, 0x0CE9, 0x0D3F)]
        [InlineData(true, (int)Season.Fall, true, 3460, 0x0C9E, 0x0C9E)]        // an area that keeps the map's graphics
        [InlineData(true, (int)Season.Fall, false, 3460, 0x0C9E, 0x0D3F)]
        [InlineData(true, (int)Season.Spring, false, 100, 0x0CB5, 0x0C4A)]
        [InlineData(true, (int)Season.Spring, true, 100, 0x0C9E, 0xA676)]
        [InlineData(true, (int)Season.Desolation, false, 100, 0x0CE9, 0x0ED7)]  // sapling: a gravestone
        [InlineData(true, (int)Season.Desolation, false, 6144, 0x0CE9, 0x0CE9)]
        [InlineData(true, (int)Season.Desolation, true, 100, 0x0C99, 0x1B8D)]   // small palm: wood
        [InlineData(true, (int)Season.Burnt, false, 100, 0x0CE9, 0x0ED7)]
        [InlineData(true, (int)Season.Burnt, true, 6144, 0x0C9E, 0xA70A)]       // no edge, no areas
        [InlineData(true, (int)Season.Burnt, true, 3460, 0x0C9E, 0xA70A)]
        [InlineData(true, (int)Season.Winter, false, 100, 0x0CE9, 0x0CE9)]      // drawn as a dead tree, by ClassicUO's table
        [InlineData(true, (int)Season.Winter, true, 100, 0x0CE9, 0x1777)]
        [InlineData(true, (int)Season.Summer, false, 100, 0x0C9E, 0x0C9E)]
        [InlineData(true, (int)Season.Summer, true, 100, 0x0C9E, 0x0C9E)]
        [InlineData(false, (int)Season.Fall, false, 100, 0x0C9E, 0x0C9E)]
        [InlineData(false, (int)Season.Winter, true, 100, 0x0CE9, 0x0CE9)]
        [InlineData(false, (int)Season.Desolation, false, 100, 0x0CE9, 0x0CE9)]
        public void A_Static_Blocks_And_Is_Targeted_By_What_The_Season_Shows(bool on, int season, bool flag, int x, int map, int expected)
        {
            SeasonalWalking.OverrideForTests = on;

            try
            {
                var world = new World();
                typeof(World).GetProperty(nameof(World.Season))!.SetValue(world, (Season)season);
                world.ClientFeatures.SetFlags(flag ? CharacterListFlags.CLF_SEASONAL_GRAPHICS : 0);
                var tile = new Static(world) { X = (ushort)x, Y = 1020 };
                typeof(Static).GetProperty(nameof(Static.OriginalGraphic))!.SetValue(tile, (ushort)map);

                Pathfinder.CollisionGraphic(tile).Should().Be((ushort)expected);
                Pathfinder.TargetGraphic(tile).Should().Be((ushort)expected);
                Pathfinder.MapGraphic(tile).Should().Be((ushort)map);
            }
            finally
            {
                SeasonalWalking.OverrideForTests = null;
            }
        }

        [Fact]
        public void A_Tree_Drawn_As_Brambles_Blocks_As_The_Tree_Outside_Fall()
        {
            var tree = new Static(new World());
            typeof(Static).GetProperty(nameof(Static.OriginalGraphic))!.SetValue(tree, (ushort)0x0C9E); // set by the map loader
            tree.SetGraphic(0x0D3F);

            tree.Graphic.Should().Be(0x0D3F);
            Pathfinder.CollisionGraphic(tree).Should().Be(0x0C9E);
        }

        // the server refuses a graphic that it does not have on the tile
        [Theory]
        [InlineData(true, "0D3F")]
        [InlineData(false, "0C9E")]
        public void A_Target_Is_The_Graphic_The_Server_Has(bool on, string graphic)
        {
            using var seam = new GameSeam(mapBlocks: 4);
            var world = new World();
            typeof(World).GetProperty(nameof(World.Season))!.SetValue(world, Season.Fall);
            var tree = new Static(world) { X = 9, Y = 8, Z = 3 };
            typeof(Static).GetProperty(nameof(Static.OriginalGraphic))!.SetValue(tree, (ushort)0x0C9E);
            tree.SetGraphic(0x0D3F);
            world.TargetManager.SetTargeting(CursorTarget.Position, 7, TargetType.Neutral);

            var property = typeof(NetClient).GetProperty(nameof(NetClient.Socket))!;
            NetClient old = NetClient.Socket;
            (NetClient client, OutgoingPacketTests.CaptureSocket socket) = OutgoingPacketTests.Connected();
            property.SetValue(null, client);
            SeasonalWalking.OverrideForTests = on;

            try
            {
                world.TargetManager.TargetMapObject(tree);
                client.Flush();
            }
            finally
            {
                SeasonalWalking.OverrideForTests = null;
                property.SetValue(null, old);
            }

            System.Convert.ToHexString(socket.Bytes.ToArray()).Should().Be("6C01000000070000000000000900080003" + graphic);
        }

        // three rows of three map tiles, the middle one is asked for. Checked against the EA client on whole maps in ModernUO.
        [Theory]
        [InlineData(0x0003, 0x0003, 0x011A)] // grass among grass: snow
        [InlineData(0x0003, 0x0200, 0x0003)] // grass among land that winter does not know
        [InlineData(0x0071, 0x0071, 0x0071)] // dirt, no snow near it
        [InlineData(0x0200, 0x0003, 0x0200)] // land that winter does not know
        public void Snow_Follows_The_Tiles_Around(int middle, int around, int expected)
        {
            System.Span<ushort> tiles = stackalloc ushort[9];
            tiles.Fill((ushort)around);
            tiles[4] = (ushort)middle;

            SeasonalLand.Snow(tiles).Should().Be((ushort)expected);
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
