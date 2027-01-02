using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using MUOC.UnitTests.Game.Scenes;
using MUOC.UnitTests.Network.Packets;
using Uo.Converter;
using Uo.Pack;
using Xunit;

namespace MUOC.UnitTests.Game;

/// <summary>seasonal_graphics: the pack's alternate season art, for a server that sets character list flag 0x10000.</summary>
[Collection("SpanBuffersCollection")]
public sealed class SeasonalGraphicsTests
{
    private const CharacterListFlags Flag = CharacterListFlags.CLF_SEASONAL_GRAPHICS;
    private const ushort Ohii = 0x0C9E, Sapling = 0x0CE9, Cedar = 0x0CD7, SnowyCedar = 0xA604, Leaves = 0x0CDB;

    private static RenderStaticIntegrationTests.Session Open(bool renderMetadata = false, bool on = true)
    {
        var session = new RenderStaticIntegrationTests.Session(renderMetadata);
        Settings.GlobalSettings.SeasonalGraphics = on;
        session.Metadata(new RenderMetadata([], [], RenderSeasonSeed.Seasons().Rows.ToArray()));
        return session;
    }

    private static World NewWorld(Season season, bool flag = true)
    {
        var world = new World();
        typeof(World).GetProperty(nameof(World.Season))!.SetValue(world, season);
        world.ClientFeatures.SetFlags(flag ? Flag : 0);
        return world;
    }

    private static ushort[] PlayersTable(string name) =>
        (ushort[])typeof(SeasonManager).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    // from ClassicUO's SeasonalGraphicsTests, by tr1age
    [Fact]
    public void The_Flag_Leaves_The_Other_Character_List_Flags()
    {
        using var session = Open();
        const CharacterListFlags original = CharacterListFlags.CLF_SAMURAI_NINJA | CharacterListFlags.CLF_ELVEN_RACE | CharacterListFlags.CLF_CONTEXT_MENU;
        var features = new ClientFeatures();
        features.SetFlags(original | (CharacterListFlags)0x10000);
        Assert.True(features.SeasonalGraphics);
        Assert.True(features.PopupEnabled);
        Assert.Equal(original, features.Flags & ~Flag);
        features.SetFlags(original);
        Assert.False(features.SeasonalGraphics);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Statics_And_Multis_Get_The_Art_Only_With_The_Switch_And_The_Flag(bool on, bool flag, bool renderMetadata)
    {
        using var session = Open(renderMetadata, on);
        var world = NewWorld(Season.Fall, flag);
        ushort ohii = on && flag ? (ushort)0xA65C : (ushort)0x0D3F, sapling = on && flag ? Sapling : (ushort)0x0D3F;
        Assert.Equal(ohii, Static.Create(world, Ohii, 0, 0).Graphic);
        Assert.Equal(ohii, Multi.Create(world, Ohii).Graphic);
        Assert.Equal(sapling, Static.Create(world, Sapling, 0, 0).Graphic);
        Assert.Equal(Ohii, Static.Create(world, Ohii, 0, 0).OriginalGraphic);
    }

    [Fact]
    public void A_Pack_Without_The_Rows_Changes_Nothing()
    {
        using var session = Open();
        session.Metadata(new RenderMetadata([], [], [new(GraphicKind.Static, Ohii, 2, new(SeasonVisualFields.Replacement, 0x0D3F, false))]));
        Assert.False(NewWorld(Season.Fall).SeasonArt.Alternate);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Without_The_Switch_Or_The_Flag_Every_Answer_Is_The_Old_One(bool on, bool renderMetadata)
    {
        using var session = Open(renderMetadata, on);
        var winter = PlayersTable("_winterGraphic");
        ushort saved = winter[Cedar];
        try
        {
            winter[Cedar] = 0x1234; // the player's seasons.txt
            for (int season = 0; season < 5; season++)
            {
                var art = NewWorld((Season)season, flag: !on).SeasonArt;
                Assert.Equal(new SeasonArt((Season)season), art);
                for (int g = 0; g < 0x10000; g++)
                {
                    ushort old = SeasonManager.LegacyGetSeasonGraphic((Season)season, (ushort)g);
                    if (renderMetadata && g == Cedar && season == 3) old = Cedar; // the pack's table decides with render_metadata
                    if (old != SeasonManager.GetSeasonGraphic(art, (ushort)g)) Assert.Fail($"season {season} 0x{g:X4}");
                    if (!SeasonManager.IsVisible(GraphicKind.Static, (ushort)g, art, true) ||
                        SeasonManager.IsVisible(GraphicKind.Static, (ushort)g, art, false)) Assert.Fail($"season {season} 0x{g:X4} visible");
                }
                for (int g = 0; g < 0x4000; g++)
                    if (SeasonManager.LegacyGetLandSeasonGraphic((Season)season, (ushort)g) != SeasonManager.GetLandSeasonGraphic(art, (ushort)g))
                        Assert.Fail($"season {season} land {g}");
            }
        }
        finally { winter[Cedar] = saved; }
    }

    [Theory]
    [InlineData(0x1234, 0x1234)]  // another graphic
    [InlineData(0, Sapling)]      // the stock row taken out
    [InlineData(Sapling, Sapling)]
    public void The_Players_Row_Wins(ushort row, ushort expected)
    {
        foreach (bool renderMetadata in new[] { false, true })
        {
            using var session = Open(renderMetadata);
            var winter = PlayersTable("_winterGraphic");
            ushort saved = winter[Sapling];
            try
            {
                var art = NewWorld(Season.Winter).SeasonArt;
                Assert.Equal(0x0CCA, saved); // the stock row stays for a server without the flag
                Assert.Equal(0x1777, SeasonManager.GetSeasonGraphic(art, Sapling));
                winter[Sapling] = row;
                Assert.Equal(expected, SeasonManager.GetSeasonGraphic(art, Sapling));
                Assert.False(SeasonManager.UsesAlternate(GraphicKind.Static, art, Sapling));
            }
            finally { winter[Sapling] = saved; }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Evergreen_Foliage_Stays_In_Winter_In_The_Walk_And_In_The_Bake(bool flag, bool players)
    {
        using var session = Open();
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        foreach (ushort g in new ushort[] { Cedar, SnowyCedar, Leaves, 0x1234, 0xA66D }) data[g].Flags = TileFlag.Foliage;
        var winter = PlayersTable("_winterGraphic");
        ushort saved = winter[Cedar];
        try
        {
            if (players) winter[Cedar] = 0x1234;
            var art = NewWorld(Season.Winter, flag).SeasonArt;
            var bake = StaticBakeInputs.Build(art, data);
            foreach (var (graphic, visible) in new[] { (Cedar, flag && !players), (SnowyCedar, flag), (Leaves, false) })
            {
                Assert.Equal(visible, bake.StaticVisible[graphic]);
                ushort drawn = SeasonManager.GetSeasonGraphic(art, graphic);
                Assert.Equal(visible, SeasonManager.IsVisible(GraphicKind.Static, graphic, art, !data[drawn].IsFoliage));
            }
            Assert.Equal(players ? 0x1234 : flag ? SnowyCedar : Cedar, SeasonManager.GetSeasonGraphic(art, Cedar));
            Assert.False(StaticBakeInputs.Build(new(Season.Desolation, art.Alternate), data).StaticVisible[Cedar]);
        }
        finally { winter[Cedar] = saved; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Transparency_Test_Follows_The_Art_That_Is_Drawn(bool flag)
    {
        using var session = Open();
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        data[Ohii].Height = 20; data[0xA65C].Height = 1; data[0x0D3F].Height = 1;
        var world = NewWorld(Season.Summer, flag);
        var tree = Static.Create(world, Ohii, 0, 0);
        tree.Z = 20;
        typeof(World).GetProperty(nameof(World.Season))!.SetValue(world, Season.Fall);
        tree.UpdateGraphicBySeason();
        Assert.Equal(!flag, tree.TransparentTest(5)); // without the flag: as cached when the tree was created
    }

    // one blocks where the other does not. With the flag the EA client and the server go by the newer art
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Walking_Follows_The_Newer_Art(bool mapBlocks)
    {
        foreach (bool flag in new[] { false, true })
        {
            using var seam = new GameSeam(mapBlocks: 4);
            SeasonalGraphics.OverrideForTests = true;
            SeasonalWalking.OverrideForTests = true;
            StaticTiles[] chunkTiles = MUOC.Game.Map.Chunk.StaticTileData;
            try
            {
                var files = seam.Game.UO.FileManager;
                MUOC.Game.Map.Chunk.StaticTileData = files.TileData.StaticData;
                typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(files.Pack, new RenderMetadata([], [], RenderSeasonSeed.Seasons().Rows.ToArray()));
                foreach (ushort g in new ushort[] { Ohii, 0xA669, 0x0CCA })
                {
                    files.TileData.StaticData[g].Height = 20;
                    if (mapBlocks == (g == Ohii)) files.TileData.StaticData[g].Flags = TileFlag.Impassable;
                }
                var world = NewWorld(Season.Winter, flag);
                world.CreatePlayer(1, new List<SkillEntry>());
                world.MapIndex = 0;
                world.Writer.MoveMobile(world.Player, 9, 9, 0);
                var chunk = world.Map.LoadEmptyChunkForTest(1, 1);
                chunk.AddGameObject(Land.Create(world, 3), 2, 1);
                var tree = Static.Create(world, Ohii, 0, 0);
                chunk.AddGameObject(tree, 2, 1);
                Assert.Equal(flag ? 0xA669 : 0x0CCA, tree.Graphic);

                Direction east = Direction.East;
                int x = 9, y = 9;
                sbyte z = 0;
                Assert.Equal(flag == mapBlocks, new Pathfinder(world).CanWalk(ref east, ref x, ref y, ref z));
            }
            finally
            {
                SeasonalGraphics.OverrideForTests = null;
                SeasonalWalking.OverrideForTests = null;
                MUOC.Game.Map.Chunk.StaticTileData = chunkTiles;
            }
        }
    }

#if MUOC_DEVTOOLS
    [Fact]
    public void The_Checkers_Reference_Agrees_Over_All_Graphics_And_Sees_A_Difference()
    {
        using var session = Open();
        string file = SeasonDefaults.Mappings + "\nwinter,static,0x0CD7,0x1234\nfall, static, 0x0CE9, 0x0CE9\n";
        var reference = new MUOC.Rendering.Diagnostics.SeasonalGraphicsCheck.Reference(RenderSeasonSeed.Seasons(), file);
        ushort[] winter = PlayersTable("_winterGraphic"), fall = PlayersTable("_fallGraphic");
        (ushort cedar, ushort sapling) = (winter[Cedar], fall[Sapling]);
        try
        {
            winter[Cedar] = 0x1234; fall[Sapling] = Sapling;
            foreach (bool alternate in new[] { false, true })
            for (int season = 0; season < 5; season++)
            for (int g = 0; g < 0x10000; g++)
            {
                var art = new SeasonArt((Season)season, alternate);
                ushort old = SeasonManager.LegacyGetSeasonGraphic((Season)season, (ushort)g);
                if (reference.Graphic(GraphicKind.Static, art, (ushort)g, old) != SeasonManager.GetSeasonGraphic(art, (ushort)g) ||
                    reference.Visible(GraphicKind.Static, art, (ushort)g, false) != SeasonManager.IsVisible(GraphicKind.Static, (ushort)g, art, false))
                    Assert.Fail($"{art} 0x{g:X4}");
            }
            Assert.NotEqual(0x0D3F, reference.Graphic(GraphicKind.Static, new(Season.Fall, true), Ohii, 0x0D3F));
        }
        finally { winter[Cedar] = cedar; fall[Sapling] = sapling; }
    }
#endif
}
