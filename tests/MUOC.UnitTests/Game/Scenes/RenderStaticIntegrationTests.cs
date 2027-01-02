using System;
using System.Reflection;
using MUOC.UnitTests.TestSupport;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using MUOC.Game.Map;
using MUOC.UnitTests.Assets;
using MUOC.UnitTests.Network.Packets;
using MUOC.UnitTests.Ecs;
using Uo.Pack;
using Xunit;

namespace MUOC.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderStaticIntegrationTests
{
    [Theory]
    [InlineData(false, "inherit")] [InlineData(true, "inherit")]
    [InlineData(false, "override")] [InlineData(true, "override")]
    [InlineData(false, "clear")] [InlineData(true, "clear")]
    [InlineData(false, "off")] [InlineData(true, "off")]
    [InlineData(false, "absent")] [InlineData(true, "absent")]
    public void Seasonal_Chair_Uses_Effective_Original_And_Drawn_Facts_And_Retains_Provenance(bool multi, string policy)
    {
        bool enabled = policy != "off";
        using var fixture = new Session(enabled);
        var rows = new System.Collections.Generic.List<RenderStaticRecord>();
        if (policy != "absent") rows.Add(new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.Chair, Chair = new(0, -1, 4, -1, 7, 11, true) }));
        if (policy == "override") rows.Add(new(43, RenderContext.World,
            new() { Fields = StaticVisualFields.Chair, Chair = new(0, 2, 4, 6, 13, 17, false) }));
        if (policy == "clear") rows.Add(new(43, RenderContext.World, new() { ClearFields = StaticVisualFields.Chair }));
        fixture.Metadata(new RenderMetadata([], rows, [new(GraphicKind.Static, 42, 3, new(SeasonVisualFields.Replacement, 43, false))]));
        bool old42 = ChairTable.Table.TryGetValue(42, out var chair42), old43 = ChairTable.Table.TryGetValue(43, out var chair43);
        var oldData = Chunk.StaticTileData;
        Chunk chunk = null;
        try
        {
            ChairTable.Table[42] = new(42, 0, -1, 4, -1, 1, 2, false);
            ChairTable.Table[43] = new(43, 0, -1, 4, -1, 2, 3, false);
            Chunk.StaticTileData = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
            var world = new World();
            typeof(World).GetProperty(nameof(World.Season)).SetValue(world, Season.Winter);
            var map = new MUOC.Game.Map.Map(world, 0, 4, 4);
            typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
            chunk = map.LoadEmptyChunkForTest(0, 0);
            var mobile = world.GetOrCreateMobile(1);
            mobile.SetInWorldTile(1, 1, 0);
            GameObject chair = multi ? Multi.Create(world, 42) : Static.Create(world, 42, 0, 0);
            chair.SetInWorldTile(1, 1, 0);
            Assert.Equal(enabled && !multi ? 43 : 42, chair.Graphic); // a house keeps its graphics
            Assert.True(mobile.FindChair(out var seat));
            bool authored = enabled && (multi ? policy != "absent" : policy is "inherit" or "override");
            Assert.Equal(multi || policy == "inherit" || !enabled ? 42 : 43, seat.Graphic);
            Assert.Equal(!enabled ? 1 : multi ? (authored ? 7 : 1) : policy == "inherit" ? 7 : policy == "override" ? 13 : 2, seat.OffsetY);
            var state = new MUOC.Ecs.AnimationState { Flags = MUOC.Ecs.AnimStateFlags.Sitting };
            Assert.Equal(authored, MobilePose.HasChairGeometry(RenderFactResolver.Current, state, seat.Graphic));
        }
        finally
        {
            chunk?.Destroy();
            Chunk.StaticTileData = oldData;
            if (old42) ChairTable.Table[42] = chair42; else ChairTable.Table.Remove(42);
            if (old43) ChairTable.Table[43] = chair43; else ChairTable.Table.Remove(43);
        }
    }

    [Theory]
    [InlineData(false, 1, 0)] [InlineData(false, 1, 1)]
    [InlineData(true, 0, 0)] [InlineData(true, 0, 1)]
    [InlineData(true, 1, 0)] [InlineData(true, 1, 1)]
    [InlineData(true, 2, 0)] [InlineData(true, 2, 1)]
    [InlineData(true, 3, 0)] [InlineData(true, 3, 1)]
    public void Effect_Light_Point_Composes_With_Actual_Origin_Pivot_And_Contact_Geometry(bool enabled, int field, int quarterTurns)
    {
        using var fixture = new Session(enabled);
        var geometry = field switch { 1 => StaticVisualFields.EffectOrigin, 2 => StaticVisualFields.EffectPivot,
            3 => StaticVisualFields.ContactAlignment, _ => (StaticVisualFields)0 };
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.LightPoint | StaticVisualFields.LightShape | StaticVisualFields.LightColor | geometry,
            LightPoint = new(2, 9), EffectOrigin = field == 1 ? new(7, 13) : default,
            EffectPivot = field == 2 ? new(11, 17) : default, ContactAlignment = field == 3 ? new(3, 5) : default,
            LightShape = 0, LightColor = new(5, true) };
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.Effect, facts)], []));
        var sprites = new SpriteEntry[0x14000];
        sprites[42 + 0x4000] = new() { OrigW = 44, OrigH = 44, W = 44, H = 44 };
        fixture.Seam.Game.UO.FileManager.Arts.SetTablesForTests(sprites);
        var world = new World();
        var map = new MUOC.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        map.LoadEmptyChunkForTest(0, 0);
        var source = world.GetOrCreateMobile(1);
        source.TestSetGraphic(45);
        world.Effects.CreateEffect(GraphicEffectType.DragEffect, 1, 0, 42, 0, 0, 0, 0, 1, 1, 0,
            2, 3000, false, false, false, GraphicEffectBlendMode.Normal);
        var effect = Assert.IsType<DragEffect>(world.Effects.Items);
        Records.GetCold<MUOC.Ecs.EffectState>(effect.EcsEntity).AnimGraphic = 42;
        Assert.Equal((ushort)42, StaticRenderFacts.Drawn(effect));
        var extract = new EffectSpriteExtract(fixture.Seam.Game.UO.FileManager.Arts);
        var input = new EffectSpriteInput { Kind = MUOC.Ecs.EffectState.KIND_MOVING, Drawable = true,
            Graphic = 42, AnimGraphic = 42, Angle = quarterTurns * MathF.PI / 2, ContactWeight = 1,
            TileLight = true, Source = source };
        Assert.True(extract.Select(input, 100, 100, 1));
        Assert.True(extract.Light);
        int expectedX = 122, expectedY = 122;
        if (enabled && field != 0)
        {
            expectedX = extract.Sprite.Sprite.X + (quarterTurns == 0 ? 2 : -10);
            expectedY = extract.Sprite.Sprite.Y + (quarterTurns == 0 ? 9 : 2);
        }
        Assert.Equal(expectedX, extract.LightX);
        Assert.Equal(expectedY, extract.LightY);
        Assert.Equal(enabled && field != 0, extract.AuthoredLightPoint);
        ProfileManager.CurrentProfile.UseAlternativeLights = true;
        ProfileManager.CurrentProfile.UseColoredLights = true;
        typeof(LightsLoader).GetField("_lights", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(
            fixture.Seam.Game.UO.FileManager.Lights, new LightEntry[] { new() { Width = 1, Height = 1 }, new() { Width = 1, Height = 1 } });
        var scene = new GameScene(world);
        void Set(string name, object value) => typeof(GameScene).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(scene, value);
        Set("_lvLeft", -1000); Set("_lvTop", -1000); Set("_lvRight", 1000); Set("_lvBottom", 1000);
        scene.AddEffectLight(effect, source, extract.LightX, extract.LightY, extract.AuthoredLightPoint);
        Assert.Equal(1, scene.LightCount);
        Assert.Equal(enabled && field == 0 ? 102 : expectedX, scene.LightAt(0).X);
        Assert.Equal(enabled && field == 0 ? 109 : expectedY, scene.LightAt(0).Y);
        if (enabled)
        {
            Assert.Equal(0, scene.LightAt(0).Id);
            Assert.Equal(6, scene.LightAt(0).Color);
            Assert.True(scene.LightAt(0).IsHue);
        }
        void Batch()
        {
            for (int i = 0; i < 1000; i++)
            {
                extract.Select(input, 100, 100, 1);
                scene.TruncateLights(0);
                scene.AddEffectLight(effect, source, extract.LightX, extract.LightY, extract.AuthoredLightPoint);
            }
        }
        AllocationAssert.Zero(Batch);
        input.Drawable = false;
        Assert.False(extract.Select(input, 100, 100, 1));
        Assert.False(extract.AuthoredLightPoint);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Held_Light_Collector_Retains_Authored_Anchor_And_Canonical_Facing_Fallback(bool authored, bool staticPoint)
    {
        using var fixture = new Session(true);
        fixture.Metadata(staticPoint ? new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.LightPoint | StaticVisualFields.LightShape | StaticVisualFields.LightColor,
                LightPoint = new(0, 0), LightShape = 1, LightColor = new(5, true) })], []) : RenderMetadata.Empty);
        var sprites = new SpriteEntry[0x14000];
        sprites[42 + 0x4000] = new() { OrigW = 44, OrigH = 44, W = 44, H = 44 };
        fixture.Seam.Game.UO.FileManager.Arts.SetTablesForTests(sprites);
        var world = new World();
        var map = new MUOC.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        map.LoadEmptyChunkForTest(0, 0);
        var mobile = world.GetOrCreateMobile(1);
        mobile.TestSetGraphic(45);
        mobile.TestSetDirection(Direction.Right);
        var item = world.GetOrCreateItem(0x40000001);
        item.TestSetGraphic(42);
        fixture.Seam.Game.UO.FileManager.TileData.StaticData[42].Layer = 0;
        ProfileManager.CurrentProfile.UseAlternativeLights = true;
        typeof(LightsLoader).GetField("_lights", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(
            fixture.Seam.Game.UO.FileManager.Lights, new LightEntry[] { new() { Width = 1, Height = 1 }, new() { Width = 1, Height = 1 } });
        var scene = new GameScene(world);
        void Set(string name, object value) => typeof(GameScene).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(scene, value);
        Set("_lvLeft", -1000); Set("_lvTop", -1000); Set("_lvRight", 1000); Set("_lvBottom", 1000);
        scene.AddLight(mobile, item, 100, 100, authored);
        Assert.Equal(1, scene.LightCount);
        Assert.Equal(authored ? 100 : staticPoint ? 100 : 122, scene.LightAt(0).X);
        Assert.Equal(authored ? 100 : staticPoint ? 111 : 133, scene.LightAt(0).Y);
        if (staticPoint)
        {
            Assert.Equal(1, scene.LightAt(0).Id);
            Assert.Equal(6, scene.LightAt(0).Color);
            Assert.True(scene.LightAt(0).IsHue);
        }
        scene.TruncateLights(0);
        scene.AddLight(mobile, item, 100, 100);
        Assert.Equal(1, scene.LightCount);
        Assert.Equal(staticPoint ? 100 : 122, scene.LightAt(0).X);
        Assert.Equal(staticPoint ? 111 : 133, scene.LightAt(0).Y);
    }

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
        Assert.Equal((ushort)42, m.Graphic); // a house keeps its graphics
        Assert.Equal((ushort)42, s.OriginalGraphic);
        Assert.Equal((ushort)42, m.OriginalGraphic);
        Assert.Equal(123, s.Index);
        Assert.Equal(enabled, s.IsVegetation);
        Assert.Equal(enabled, m.IsVegetation);
        Assert.Equal(enabled ? (ushort)0 : (ushort)44, SeasonManager.GetSeasonGraphic(new(Season.Winter), 44));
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
            Assert.Equal(enabled ? (ushort)46 : (ushort)99, SeasonManager.GetSeasonGraphic(new(Season.Winter), 46));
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
        var inputs = StaticBakeInputs.Build(new(Season.Winter), data);
        Assert.True(inputs.StaticVisible[42]);
        Assert.Equal(!enabled, inputs.StaticVisible[44]);
        Assert.Equal((byte)2, inputs.Cot[42]);
        Assert.Equal(enabled ? (ushort)43 : (ushort)42, SeasonManager.GetSeasonGraphic(new(Season.Winter), 42));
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
            var map = new MUOC.Game.Map.Map(world, 0, 4, 4);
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
        var item = s.World.GetOrCreateItem(0x40001000);
        s.World.Ecs.CommitItem(item, new ItemState
            { Serial = item.Serial, Graphic = 46, Container = 0xFFFFFFFF });
        var field = s.World.GetOrCreateItem(0x40001001);
        s.World.Ecs.CommitItem(field, new ItemState
            { Serial = field.Serial, Graphic = 0x3914, Container = 0xFFFFFFFF });
        int sink = 0;
        void Batch()
        {
            for (int i = 0; i < 1000; i++)
            {
                sink += StaticFilters.IsVegetation(42, 43) ? 1 : 0;
                sink += SeasonManager.GetSeasonGraphic(new(Season.Winter), 42);
                sink += LightEmitters.EnabledFor(s, false) ? 1 : 0;
                sink += LightEmitters.ShapeOf(42, 9, true);
                sink += LightEmitters.DrawsNow(item, 9, true) ? 1 : 0;
                sink += LightEmitters.DrawsNow(field, 99, true) ? 1 : 0;
            }
        }
        for (int i = 0; i < 10; i++) Batch();
        AllocationAssert.Zero(Batch);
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
        Assert.False(m.TransparentTest(5)); // a house keeps its graphics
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
        var map = new MUOC.Game.Map.Map(world, 0, 4, 4);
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
        AllocationAssert.Zero(Batch);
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
