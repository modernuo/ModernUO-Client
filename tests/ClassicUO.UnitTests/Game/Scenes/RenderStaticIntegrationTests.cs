using System;
using System.Reflection;
using System.Threading;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.Map;
using ClassicUO.UnitTests.Assets;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.Ecs;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderStaticIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Static_And_Multi_Keep_Original_Identity_After_Season_Replacement(bool enabled)
    {
        using var fixture = new Session(enabled);
        var world = new World();
        typeof(World).GetProperty(nameof(World.Season)).SetValue(world, Season.Winter);
        var s = Static.Create(world, 42, 0, 123);
        var m = Multi.Create(world, 42);
        Assert.Equal(enabled ? (ushort)43 : (ushort)42, s.Graphic);
        Assert.Equal(s.Graphic, m.Graphic);
        Assert.Equal((ushort)42, s.OriginalGraphic);
        Assert.Equal((ushort)42, m.OriginalGraphic);
        Assert.Equal(123, s.Index);
        Assert.Equal(enabled, s.IsVegetation);
        Assert.Equal(enabled, m.IsVegetation);
        Assert.Equal(enabled ? (ushort)0 : (ushort)44, SeasonManager.GetSeasonGraphic(Season.Winter, 44));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Emitter_Availability_Uses_Explicit_Enable_And_Zero_Shape(bool enabled)
    {
        using var fixture = new Session(enabled);
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        data[45].Flags = TileFlag.LightSource;
        data[45].Layer = 9;
        var table = LightEmitters.BuildTable(data, id => id == 0 || id == 9);
        Assert.Equal(enabled, table[42]);
        Assert.Equal(!enabled, table[45]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Present_Families_Suppress_Loose_Overrides_Even_For_Missing_Rows(bool enabled)
    {
        using var fixture = new Session(enabled);
        var loose = (ushort[])typeof(SeasonManager).GetField("_winterGraphic", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        ushort saved = loose[46];
        try
        {
            loose[46] = 99;
            Assert.Equal(enabled ? (ushort)46 : (ushort)99, SeasonManager.GetSeasonGraphic(Season.Winter, 46));
        }
        finally { loose[46] = saved; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bake_Visibility_And_Cot_Use_Original_Identity_And_Drawn_Canonical_Flags(bool enabled)
    {
        using var fixture = new Session(enabled);
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.Tree | StaticVisualFields.Cot, Tree = TreePresentation.Plain, Cot = CotOverride.Eligible })], [
            new(GraphicKind.Static, 42, 3, new(SeasonVisualFields.Replacement | SeasonVisualFields.Visible, 43, true)),
            new(GraphicKind.Static, 44, 3, new(SeasonVisualFields.Replacement | SeasonVisualFields.Visible, 0, false))]));
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        data[43].Flags = TileFlag.Foliage;
        var inputs = StaticBakeInputs.Build(Season.Winter, data);
        Assert.True(inputs.StaticVisible[42]);
        Assert.Equal(!enabled, inputs.StaticVisible[44]);
        Assert.Equal((byte)2, inputs.Cot[42]);
        Assert.Equal(enabled ? (ushort)43 : (ushort)42, SeasonManager.GetSeasonGraphic(Season.Winter, 42));
        // The authored evergreen can be drawn despite canonical winter foliage hiding.
        Assert.False(inputs.StaticVisible[43]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rebuild_Updates_Cap_Roof_Overhang_Light_And_Mesh_Once(bool enabled)
    {
        using var fixture = new Session(enabled);
        var old = Chunk.StaticTileData;
        var emitters = LightEmitters.OverrideForTests;
        try
        {
            var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
            data[43].Height = 37;
            data[43].Flags = TileFlag.Roof;
            Chunk.StaticTileData = data;
            LightEmitters.OverrideForTests = new bool[65536];
            var world = new World();
            var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
            typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
            var chunk = map.LoadEmptyChunkForTest(0, 0);
            var s = Static.Create(world, 42, 0, 7);
            s.X = s.Y = 1;
            chunk.AddGameObject(s, 1, 1);
            var before = chunk.CapVersion;
            var rows = chunk.OccluderVersion;
            uint epoch = LightEmitters.Epoch;
            chunk.Mesh.IsDirty = false;
            Assert.True(world.UpdateSeasonGraphics(Season.Winter));
            Assert.True(chunk.CapVersion > before);
            Assert.True(chunk.OccluderVersion > rows);
            Assert.True(chunk.Mesh.IsDirty);
            Assert.Equal(epoch + 1, LightEmitters.Epoch);
            var cap = chunk.CapVersion;
            var occluders = chunk.OccluderVersion;
            Assert.False(world.UpdateSeasonGraphics(Season.Winter));
            Assert.Equal(cap, chunk.CapVersion);
            Assert.Equal(occluders, chunk.OccluderVersion);
            Assert.Equal(epoch + 1, LightEmitters.Epoch);
            Assert.Equal(enabled ? 37 : Chunk.CapNone, chunk.CapTop[9]);
            Assert.Equal((ushort)42, s.OriginalGraphic);
            Assert.Equal(7, s.Index);
            chunk.Destroy();
        }
        finally { Chunk.StaticTileData = old; LightEmitters.OverrideForTests = emitters; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Warm_Filter_Season_And_Emitter_Consumers_Allocate_Zero(bool enabled)
    {
        using var fixture = new Session(enabled);
        var s = Static.Create(new World(), 42, 0, 0);
        int sink = 0;
        void Batch()
        {
            for (int i = 0; i < 1000; i++)
            {
                sink += StaticFilters.IsVegetation(42, 43) ? 1 : 0;
                sink += SeasonManager.GetSeasonGraphic(Season.Winter, 42);
                sink += LightEmitters.EnabledFor(s, false) ? 1 : 0;
                sink += LightEmitters.ShapeOf(42, 9, true);
            }
        }
        for (int i = 0; i < 10; i++) Batch();
        long best = long.MaxValue;
        for (int attempt = 0; attempt < 40 && best > 0; attempt++)
        {
            if (attempt > 0) Thread.Sleep(50);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Batch();
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, best);
        Assert.True(sink > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cot_Exemption_Is_Shared_By_Mesh_Gradient_Pick_And_Light_Predicates(bool enabled)
    {
        using var fixture = new Session(enabled);
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.Cot, Cot = CotOverride.Exempt })], []));
        var world = new World();
        var s = Static.Create(world, 42, 0, 0);
        var m = Multi.Create(world, 42);
        s.Z = m.Z = 20;
        Assert.Equal(!enabled, s.TransparentTest(5));
        Assert.Equal(!enabled, m.TransparentTest(5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replacement_Recomputes_Canonical_Transparency_Capability(bool enabled)
    {
        using var fixture = new Session(enabled);
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        data[42].Height = 1;
        data[43].Height = 20;
        data[43].Flags = TileFlag.Wall;
        var world = new World();
        var s = Static.Create(world, 42, 0, 0);
        var m = Multi.Create(world, 42);
        s.Z = m.Z = 20;
        Assert.False(s.TransparentTest(5));
        Assert.False(m.TransparentTest(5));
        world.UpdateSeasonGraphics(Season.Winter);
        s.UpdateGraphicBySeason();
        m.UpdateGraphicBySeason();
        Assert.Equal(enabled, s.TransparentTest(5));
        Assert.Equal(enabled, m.TransparentTest(5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Enabling_A_Drag_Emitter_Preserves_Its_Live_Source(bool enabled)
    {
        using var fixture = new Session(enabled);
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.Effect,
            new() { Fields = StaticVisualFields.LightEnabled, LightEnabled = true })], []));
        var world = new World();
        var source = world.GetOrCreateMobile(1);
        world.Effects.CreateEffect(GraphicEffectType.DragEffect, 1, 0, 42, 0, 0, 0, 0, 1, 1, 0,
            2, 3000, false, false, false, GraphicEffectBlendMode.Normal);
        var effect = Assert.IsType<DragEffect>(world.Effects.Items);
        Assert.True(RenderEmitterInput.Gather(effect, out var input));
        Assert.Equal(enabled, input.TileLight);
        if (enabled) Assert.Same(source, input.Source);
        else Assert.Null(input.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Effect_Light_Collector_Uses_Effect_Context_And_Retains_Physical_Source(bool enabled)
    {
        using var fixture = new Session(enabled);
        fixture.Metadata(new RenderMetadata([], [
            new(42, RenderContext.Effect, new() { Fields = StaticVisualFields.LightEnabled | StaticVisualFields.LightShape |
                StaticVisualFields.LightColor | StaticVisualFields.LightClass | StaticVisualFields.Facing | StaticVisualFields.LightExtent,
                LightEnabled = true, LightShape = 0, LightColor = new(5, true), LightClass = LightClass.Surface,
                Facing = StaticFacing.X, LightExtent = new(-3, 31) }),
            new(45, RenderContext.World, new() { Fields = StaticVisualFields.LightEnabled, LightEnabled = false })], []));
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        map.LoadEmptyChunkForTest(0, 0);
        var source = world.GetOrCreateMobile(1);
        source.TestSetGraphic(45);
        world.Effects.CreateEffect(GraphicEffectType.DragEffect, 1, 0, 42, 0, 0, 0, 0, 1, 1, 0,
            2, 3000, false, false, false, GraphicEffectBlendMode.Normal);
        var effect = Assert.IsType<DragEffect>(world.Effects.Items);
        Assert.True(RenderEmitterInput.Gather(effect, out var input));
        ProfileManager.CurrentProfile.UseAlternativeLights = true;
        ProfileManager.CurrentProfile.UseColoredLights = true;
        typeof(LightsLoader).GetField("_lights", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(
            fixture.Seam.Game.UO.FileManager.Lights, new LightEntry[] { new() { Width = 1, Height = 1 }, new() { Width = 1, Height = 1 } });
        var scene = new GameScene(world);
        void Set(string name, object value) => typeof(GameScene).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(scene, value);
        Set("_lvLeft", -1000); Set("_lvTop", -1000); Set("_lvRight", 1000); Set("_lvBottom", 1000);
        var lights = (FrameLights)typeof(GameScene).GetField("_frameLights", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(scene);
        lights.BeginFrame(0);
        if (input.TileLight) scene.AddEffectLight(effect, input.Source, 100, 100);
        Assert.Equal(enabled ? 1 : 0, scene.LightCount);
        if (enabled)
        {
            Assert.Same(source, lights[0].Source);
            Assert.Equal(0, lights[0].ID);
            Assert.Equal(6, lights[0].Color);
            Assert.True(lights[0].IsHue);
            Assert.Equal(LightClass.Surface, lights[0].Facts.LightClass);
            Assert.Equal(StaticFacing.X, lights[0].Facts.Facing);
            Assert.Equal(new StaticLightExtent(-3, 31), lights[0].Facts.LightExtent);
        }
        void Batch()
        {
            for (int i = 0; i < 1000; i++)
            {
                lights.BeginFrame(0);
                if (input.TileLight) scene.AddEffectLight(effect, input.Source, 100, 100);
                else scene.AddLight(source, source, 100, 100);
            }
        }
        for (int i = 0; i < 10; i++) Batch();
        long best = long.MaxValue;
        for (int attempt = 0; attempt < 40 && best > 0; attempt++)
        {
            if (attempt > 0) Thread.Sleep(50);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Batch();
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, best);
    }

    [Fact]
    public void Explicit_Unlisted_Light_Class_Uses_Canonical_Wall_Fallback()
    {
        using var fixture = new Session(true);
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.LightClass, LightClass = LightClass.Unlisted })], []));
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        data[42].Flags = TileFlag.Wall;
        fixture.Seam.Game.UO.FileManager.Lights.SetClasses([(byte)LightClass.Radial]);
        var s = Static.Create(new World(), 42, 0, 0);
        var glow = typeof(GameScene).GetMethod("SurfaceGlow", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.True((bool)glow.Invoke(null, [s, (byte)0, data, StaticRenderFacts.For(s)]));
    }

    internal sealed class Session : IDisposable
    {
        internal readonly GameSeam Seam = new();
        private readonly RenderMountMetadataTests.PackFixture _fixture = new(RenderMetadata.Empty);
        private readonly PackAssets _pack;
        private readonly Settings _settings = Settings.GlobalSettings;
        internal Session(bool enabled)
        {
            _pack = PackAssets.OpenForTests(_fixture.Root);
            var metadata = new RenderMetadata([], [
                new(42, RenderContext.World, new() { Fields = StaticVisualFields.Classification | StaticVisualFields.LightEnabled | StaticVisualFields.LightShape,
                    Classification = StaticClassification.Vegetation, LightEnabled = true, LightShape = 0 }),
                new(45, RenderContext.World, new() { Fields = StaticVisualFields.LightEnabled, LightEnabled = false })], [
                new(GraphicKind.Static, 42, 3, new(SeasonVisualFields.Replacement, 43, false)),
                new(GraphicKind.Static, 44, 3, new(SeasonVisualFields.Replacement, 0, false))]);
            Metadata(metadata);
            Set(_pack, "RenderStaticsPresent", true);
            Set(_pack, "RenderSeasonsPresent", true);
            Set(Seam.Game.UO.FileManager, "Pack", _pack);
            Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
        }
        internal void Metadata(RenderMetadata metadata) => Set(_pack, "RenderMetadata", metadata);
        private static void Set(object target, string property, object value) => target.GetType()
            .GetField("<" + property + ">k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        public void Dispose()
        {
            Settings.GlobalSettings = _settings;
            LightEmitters.Reset();
            _pack.Dispose();
            _fixture.Dispose();
            Seam.Dispose();
        }
    }
}
