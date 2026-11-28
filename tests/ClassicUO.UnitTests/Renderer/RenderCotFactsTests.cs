using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.UnitTests.Game.Scenes;
using Uo.Pack;
using Xunit;
using System.Reflection;
using ClassicUO.Game.Scenes;

namespace ClassicUO.UnitTests.Renderer;

[Collection("SpanBuffersCollection")]
public sealed class RenderCotFactsTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void Baked_Roof_Membership_Does_Not_Change_Physical_Cot_Capability(bool roof, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(true);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = roof ? StaticRoofRole.RoofComponent : StaticRoofRole.None })], []));
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        data[42].Height = 1; data[42].Flags = roof ? 0 : ClassicUO.Assets.TileFlag.Roof;
        var pack = (Uo.Render.PackSet)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.PackSet));
        pack.StaticFacts = StaticBakeInputs.Build(ClassicUO.Game.Managers.Season.Summer, data);
        var saved = Uo.Render.BakeJob.Pack; Uo.Render.BakeJob.Pack = pack;
        try
        {
            var tiles = new StaticTileData[64];
            tiles[42].Height = 1; tiles[42].Flags = roof ? 0UL : 0x10000000UL;
            uint bits = Uo.Render.BakeJob.ZInfo(42, 20, tiles, 0, false, 42) >> 16;
            Assert.Equal(roof, (bits & Uo.Render.SpriteInstance.ZRoof) != 0);
            Assert.Equal(!roof, (bits & Uo.Render.SpriteInstance.ZCotCapable) != 0);
        }
        finally { Uo.Render.BakeJob.Pack = saved; }
    }

    [Theory]
    [InlineData(StaticVisualFields.RoofRole, false)] [InlineData(StaticVisualFields.RoofRole, true)]
    [InlineData(StaticVisualFields.Cot, false)] [InlineData(StaticVisualFields.Cot, true)]
    [InlineData(StaticVisualFields.CotExtent, false)] [InlineData(StaticVisualFields.CotExtent, true)]
    public void Placement_Clear_Routes_Away_From_The_Authored_Graphic_Bake(StaticVisualFields field, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(true);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        var facts = new StaticVisualFacts { Fields = field,
            RoofRole = field == StaticVisualFields.RoofRole ? StaticRoofRole.RoofComponent : default,
            Cot = field == StaticVisualFields.Cot ? CotOverride.Exempt : default,
            CotExtent = field == StaticVisualFields.CotExtent ? new(0, 3) : default };
        var metadata = new RenderMetadata([], [new(42, RenderContext.World, facts)], []);
        session.Metadata(metadata);
        session.Seam.Game.UO.FileManager.TileData.StaticData[42].Height = 20;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        var s = Static.Create(world, 42, 0, 0); s.InChunkMesh = true;
        var block = new BlockData(new LandCell[64], [new() { Graphic = 42 }]);
        var key = new PlacementKey(0, 0, 0, 0, 42, 0);
        var set = new RenderPlacementPatchSet(0, [new(key, RenderContext.World,
            new() { ClearFields = field }, RenderPlacementSource.Hash(block))]);
        var index = new ClassicUO.Game.Map.RenderPlacementPatchIndex(metadata, set, true, _ => block, new());
        index.BindSourceObject(s, key.Block, 0);
        typeof(ClassicUO.Game.Map.Map).GetField("<RenderPlacementPatches>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(map, index);
        Assert.False(RenderRoofFacts.IsRoof(s, false));
        Assert.True(s.TransparentTest(5));
        var method = typeof(GameScene).GetMethod("GpuNeedsStaticView", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.True((bool)method.Invoke(null, [s]));
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void Identical_Placements_Use_Last_Overrides_And_Source_Revocation(bool enabled, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        var original = new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.CotExtent, CotExtent = new(0, 3) })], []);
        session.Metadata(original);
        session.Seam.Game.UO.FileManager.TileData.StaticData[42].Height = 20;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        var a = Static.Create(world, 42, 0, 0); var b = Static.Create(world, 42, 0, 1);
        var block = new BlockData(new LandCell[64], [new() { Graphic = 42 }, new() { Graphic = 42 }]);
        var ka = new PlacementKey(0, 0, 0, 0, 42, 0); var kb = new PlacementKey(0, 0, 0, 0, 42, 1);
        string hash = RenderPlacementSource.Hash(block);
        var set = new RenderPlacementPatchSet(0, [new(ka, RenderContext.World,
            new() { Fields = StaticVisualFields.Cot, Cot = CotOverride.Exempt }, hash), new(kb, RenderContext.World,
            new() { Fields = StaticVisualFields.CotExtent, CotExtent = new(0, 12) }, hash)]);
        var index = new ClassicUO.Game.Map.RenderPlacementPatchIndex(original, set, enabled, _ => block, new());
        index.BindSourceObject(a, ka.Block, 0); index.BindSourceObject(b, kb.Block, 1);
        typeof(ClassicUO.Game.Map.Map).GetField("<RenderPlacementPatches>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(map, index);
        Assert.Equal(!enabled, a.TransparentTest(5));
        Assert.True(b.TransparentTest(5));
        ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
        {
            for (int i = 0; i < 100; i++) { a.TransparentTest(5); b.TransparentTest(5); RenderRoofFacts.RequiresView(b); }
        });
        index.ReplaceBlock(ka.Block);
        Assert.Equal(!enabled, a.TransparentTest(5));
        Assert.Equal(!enabled, b.TransparentTest(5));
    }

#if CUO_DEVTOOLS
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Opacity_Oracle_Detects_A_Production_Admission_Mutation(bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(true);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.CotExtent, CotExtent = new(0, 12) })], []));
        session.Seam.Game.UO.FileManager.TileData.StaticData[42].Height = 20;
        var world = new World(); world.CreatePlayer(1, []);
        var source = Static.Create(world, 42, 0, 0);
        source.Z = 20;
        // Corrupt only the production cache; canonical inputs remain intact for the oracle.
        typeof(Static).GetField("_canBeTransparent", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(source, 0);
        Assert.False(source.TransparentTest(5));
        var scene = new GameScene(world);
        typeof(GameScene).GetField("_maxZ", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scene, 127);
        var profile = ClassicUO.Configuration.ProfileManager.CurrentProfile;
        profile.UseCircleOfTransparency = true; profile.CircleOfTransparencyType = 1; profile.CircleOfTransparencyRadius = 100;
        var reference = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)
            .GetMethod("ReferenceEligible", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.True((bool)reference.Invoke(null, [scene, source]));
    }

    [Fact]
    public void Checker_Rejects_Omitted_Role_Wrong_Role_And_Wrong_Extent_Results()
    {
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.RoofRole | StaticVisualFields.CotExtent,
            RoofRole = StaticRoofRole.RoofComponent, CotExtent = new(-3, 12) };
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.RoofMatches(facts, false, true));
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.RoofMatches(facts, false, false));
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.RoofMatches(
            facts with { RoofRole = StaticRoofRole.None }, true, true));
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.CotMatches(facts, 0, 5, 1, false, true));
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.CotMatches(facts, 0, 5, 1, false, false));
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.CotMatches(facts, 0, 12, 20, true, true));
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.CotMatches(facts, 0, 12, 20, true, false));
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void Independent_Opacity_Reference_Admits_Authored_Roof_Inputs_Before_Queueing(bool enabled, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.RoofComponent })], []));
        session.Seam.Game.UO.FileManager.TileData.StaticData[42].Height = 20;
        var world = new World(); world.CreatePlayer(1, []);
        var s = Static.Create(world, 42, 0, 0);
        var scene = new GameScene(world);
        typeof(GameScene).GetField("_maxZ", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scene, 127);
        typeof(GameScene).GetField("_noDrawRoofs", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scene, true);
        var profile = ClassicUO.Configuration.ProfileManager.CurrentProfile;
        profile.UseCircleOfTransparency = true; profile.CircleOfTransparencyType = 1; profile.CircleOfTransparencyRadius = 100;
        var reference = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)
            .GetMethod("ReferenceEligible", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.Equal(!enabled, (bool)reference.Invoke(null, [scene, s]));
    }
#endif

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void Baked_Roof_Bit_Uses_Authored_Role_And_Leaves_Physical_Height_Alone(bool enabled, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.RoofComponent })], []));
        var pack = (Uo.Render.PackSet)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.PackSet));
        pack.StaticFacts = StaticBakeInputs.Build(ClassicUO.Game.Managers.Season.Summer,
            session.Seam.Game.UO.FileManager.TileData.StaticData);
        var saved = Uo.Render.BakeJob.Pack;
        Uo.Render.BakeJob.Pack = pack;
        try
        {
            var tiles = new StaticTileData[64];
            tiles[42].Height = 7;
            uint corners = Uo.Render.BakeJob.ZInfo(42, 20, tiles, 0, false, 42);
            Assert.Equal(enabled, (corners >> 16 & Uo.Render.SpriteInstance.ZRoof) != 0);
            Assert.Equal(20u, corners & 255);
            Assert.Equal(7u, corners >> 8 & 255);
        }
        finally { Uo.Render.BakeJob.Pack = saved; }
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void Sparse_Extent_Uses_The_Gpu_View_Instead_Of_The_Canonical_Bake(bool enabled, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.CotExtent, CotExtent = new(-3, 12) })], []));
        var world = new World(); world.CreatePlayer(1, []);
        var s = Static.Create(world, 42, 0, 0);
        s.InChunkMesh = true;
        var method = typeof(GameScene).GetMethod("GpuNeedsStaticView", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.Equal(enabled, (bool)method.Invoke(null, [s]));
#if CUO_DEVTOOLS
        var reference = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)
            .GetMethod("CotReferenceBaked", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.Equal(!enabled, (bool)reference.Invoke(null, [s, new GameScene(world), (byte)255]));
#endif
    }

    [Theory]
    [InlineData(false, false, 11, true, false)] [InlineData(false, false, 11, true, true)] [InlineData(false, true, 11, true, false)] [InlineData(false, true, 11, true, true)]
    [InlineData(true, false, 11, true, false)] [InlineData(true, false, 11, true, true)] [InlineData(true, true, 11, true, false)] [InlineData(true, true, 11, true, true)]
    [InlineData(false, false, 12, true, false)] [InlineData(false, false, 12, true, true)] [InlineData(false, true, 12, true, false)] [InlineData(false, true, 12, true, true)]
    [InlineData(true, false, 12, false, false)] [InlineData(true, false, 12, false, true)] [InlineData(true, true, 12, false, false)] [InlineData(true, true, 12, false, true)]
    public void Extent_Upper_Bound_Is_Exclusive_In_Both_Static_And_Multi_Views(bool enabled, bool multi, int playerZ5, bool expected, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.CotExtent, CotExtent = new(-3, 12) })], []));
        session.Seam.Game.UO.FileManager.TileData.StaticData[42].Height = 20;
        GameObject s = multi ? Multi.Create(new World(), 42) : Static.Create(new World(), 42, 0, 0);
        Assert.Equal(expected, s.TransparentTest(playerZ5));
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(false, false, true)]
    [InlineData(true, true, false)] [InlineData(true, true, true)]
    public void Independent_Cot_Extent_Replaces_Height_Without_Changing_World_Z(bool enabled, bool expected, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.CotExtent, CotExtent = new(-3, 12) })], []));
        session.Seam.Game.UO.FileManager.TileData.StaticData[42].Height = 1;
        var s = Static.Create(new World(), 42, 0, 0);
        Assert.Equal(expected, s.TransparentTest(5));
        Assert.Equal(0, s.Z);
        Assert.Equal(1, s.ItemData.Height);
    }
}
