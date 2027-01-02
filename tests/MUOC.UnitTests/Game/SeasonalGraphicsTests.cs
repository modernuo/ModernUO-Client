using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        ushort ohii = on && flag ? (ushort)0xA65C : (ushort)0x0D3F, sapling = 0x0D3F;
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
                Assert.Equal(0, saved);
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

    // the EA client walks by what it draws. Alternate: with the newer art
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_Static_Is_Drawn_As_What_It_Blocks_By(bool alternate)
    {
        using var session = Open();
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        foreach (var (_, burnt) in SeasonDefaults.BurntTrees) data[burnt].Name = "burnt tree";
        Settings.GlobalSettings.ClassicUOWinter = false;
        SeasonalWalking.OverrideForTests = true;
        try
        {
            foreach (var season in System.Enum.GetValues<Season>())
            {
                var world = NewWorld(season, alternate);
                Assert.Equal(alternate, world.SeasonArt.Alternate);
                for (int g = 0; g < 0x10000; g++)
                {
                    ushort drawn = SeasonManager.GetSeasonGraphic(world.SeasonArt, (ushort)g), walked = SeasonalWalking.Graphic(world, (ushort)g, 1, 1);
                    if (drawn != walked) Assert.Fail($"{season} 0x{g:X4}: drawn 0x{drawn:X4}, walked 0x{walked:X4}");
                }
            }
        }
        finally { SeasonalWalking.OverrideForTests = null; }
    }

    [Fact]
    public void Some_Areas_Keep_The_Maps_Graphics()
    {
        using var session = Open();
        var world = NewWorld(Season.Fall);
        ushort At(int x, int y) => Static.Create(world, Ohii, 0, 0, false, null, x, y).Graphic;
        Assert.Equal(0xA65C, At(3459, 1020));
        Assert.Equal(Ohii, At(3460, 1020));
        Assert.Equal(Ohii, At(3840, 1440));
        Assert.Equal(0xA65C, At(3841, 1440));
        Assert.Equal(0x0D3F, SeasonManager.GetSeasonGraphic(new(Season.Fall), Ohii, 3460, 1020)); // only with the newer art
        Assert.True(SeasonManager.DependsOnPlace(world.SeasonArt));
        Assert.False(SeasonManager.DependsOnPlace(new(Season.Burnt, true)));
        var bake = SeasonBakeTiles.For(world.SeasonArt, 0, session.Seam.Game.UO.FileManager.TileData.StaticData);
        Assert.True(bake.KeepsStatics(3460, 1020));
        Assert.False(bake.KeepsStatics(3459, 1020));
        Assert.Null(SeasonBakeTiles.For(new(Season.Winter), 0, []));
    }

    [Theory]
    [InlineData(true, 0x17CD, 0x011A)]
    [InlineData(false, 0x0CB6, 3)]
    public void ClassicUOs_Winter_Is_The_Players_Choice(bool on, int plant, int land)
    {
        foreach (bool renderMetadata in new[] { false, true })
        {
            using var session = Open(renderMetadata);
            Settings.GlobalSettings.ClassicUOWinter = on;
            var art = NewWorld(Season.Winter, flag: false).SeasonArt;
            Assert.Equal(!on, art.MapWinter);
            Assert.Equal(plant, SeasonManager.GetSeasonGraphic(art, 0x0CB6));
            Assert.Equal(land, SeasonManager.GetLandSeasonGraphic(art, 3));
            // these three would show a way where there is none, or the reverse
            foreach (ushort g in new ushort[] { Sapling, 0x0C99, 0x0CAC }) Assert.Equal(g, SeasonManager.GetSeasonGraphic(art, g));
            Assert.False(NewWorld(Season.Winter).SeasonArt.MapWinter); // the newer art decides
            Assert.False(NewWorld(Season.Fall, flag: false).SeasonArt.MapWinter);
        }
    }

    // a pack and a seasons.txt from before the stock table was corrected
    [Fact]
    public void Old_Stock_Rows_Count_As_The_New_Ones()
    {
        using var session = Open(renderMetadata: true);
        session.Metadata(new RenderMetadata([], [], SeasonDefaults.Replaced.Select(r =>
            new RenderSeasonRecord(GraphicKind.Static, r.Graphic, r.Season, new(SeasonVisualFields.Replacement, r.Replacement, false))).ToArray()));
        foreach (var row in SeasonDefaults.Replaced)
            Assert.Equal(row.Now, SeasonManager.GetSeasonGraphic(new((Season)row.Season), row.Graphic));
        Assert.Equal(0x0C4A, SeasonManager.GetSeasonGraphic(new(Season.Spring), 0x0CB5));
    }

    [Fact]
    public void Burnt_Is_Desolation_With_Burnt_Trees_And_Land()
    {
        using var session = Open();
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        data[0xA70A].Name = null;
        Assert.Equal(0x1182, SeasonManager.GetSeasonGraphic(new(Season.Burnt), Ohii)); // no such art: as in desolation
        data[0xA70A].Name = "burnt tree";
        Assert.Equal(0xA70A, SeasonManager.GetSeasonGraphic(new(Season.Burnt), Ohii));
        Assert.Equal(0x0ED7, SeasonManager.GetSeasonGraphic(new(Season.Burnt), Sapling));
        Assert.Equal(3, SeasonManager.GetLandSeasonGraphic(new(Season.Burnt), 3));
        Assert.Equal(13000, SeasonManager.GetLandSeasonGraphic(new(Season.Burnt, true), 3));
        Assert.Equal(13003, SeasonManager.GetLandSeasonGraphic(new(Season.Burnt, true), 6));
        Assert.Equal(7, SeasonManager.GetLandSeasonGraphic(new(Season.Burnt, true), 7));
    }

    // a server that blocks by its map (UOAlive): the o'hii tree of winter would show a way where there is none
    [Theory]
    [InlineData(true, 0xA669)]
    [InlineData(false, Ohii)]
    public void Art_That_Blocks_Unlike_The_Map_Needs_Seasonal_Walking(bool walking, int expected)
    {
        using var session = Open();
        session.Seam.Game.UO.FileManager.TileData.StaticData[Ohii].Flags = TileFlag.Impassable;
        SeasonalWalking.OverrideForTests = walking;
        try { Assert.Equal(expected, SeasonManager.GetSeasonGraphic(NewWorld(Season.Winter).SeasonArt, Ohii)); }
        finally { SeasonalWalking.OverrideForTests = null; }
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
                ushort old = SeasonManager.KeepsMapGraphic(GraphicKind.Static, art, (ushort)g) ? (ushort)g
                    : SeasonManager.LegacyGetSeasonGraphic((Season)season, (ushort)g);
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
