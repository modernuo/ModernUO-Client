using System;
using System.Linq;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Assets;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public class RenderCorpseMetadataTests
{
    private sealed class ColdMaskSource : ILegacySpriteSource
    {
        private readonly PixelPicker _picker;
        private readonly SpriteInfo[] _frames;
        private SpriteInfo _art;
        internal int Requests;
        internal ColdMaskSource(GameSeam seam)
        {
            _picker = (PixelPicker)seam.Game.UO.Animations.GetType().GetField("_picker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(seam.Game.UO.Animations);
            _frames = new[] { new SpriteInfo { Texture = GameSeam.TextureWithoutDevice(), UV = new Rectangle(0, 0, 21, 8) } };
        }
        public ref readonly SpriteInfo Art(uint graphic) => ref _art;
        public Span<SpriteInfo> Frames(ushort body, byte group, byte dir, bool equip, bool corpse)
        {
            Requests++;
            _picker.Set(body | ((ulong)group << 32) | ((ulong)dir << 40), 21, 8, Enumerable.Repeat(uint.MaxValue, 168).ToArray());
            return _frames;
        }
    }

    [Fact]
    public void First_GPU_corpse_pick_requests_the_direction_that_populates_its_cold_pixel_mask()
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        var extract = new ItemSpriteExtract(null, anims);
        SetResolver(extract, new RenderMetadata([], new RenderPoses(new[] {
            new RenderPoseRecord(400, PoseKind.Corpse, null, null, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Ground, 0)) }, RenderProfiles.Empty)), true);
        var input = Input();
        var source = new ColdMaskSource(seam);
        var method = typeof(RenderCorpsePicking).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .SingleOrDefault(m => m.Name == "TryPick" && m.GetParameters().Length == 6);
        Assert.NotNull(method);
        object[] args = { input, new Point(100, 200), new Point(122, 219), extract, source, false };
        Assert.True((bool)method.Invoke(null, args));
        Assert.True((bool)args[5]);
        Assert.True(source.Requests > 0);
    }
    [Fact]
    public void Transparent_corpse_alias_pixels_do_not_pick_the_distinct_live_alias_mask()
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        anims.PackBodies[400].CorpseBody = 200;
        anims.PackBodies[200].AliasBody = 0x01F0;
        var input = Input();
        var extract = new ItemSpriteExtract(null, anims);
        var poses = new RenderPoses(new[] { new RenderPoseRecord(200, PoseKind.Corpse, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0)) }, RenderProfiles.Empty);
        SetResolver(extract, new RenderMetadata([], poses), true);
        extract.Select(in input, true, 100, 200, 10);
        var record = extract.Selected[0];
        var picker = (PixelPicker)seam.Game.UO.Animations.GetType().GetField("_picker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(seam.Game.UO.Animations);
        ulong suffix = ((ulong)record.Frame << 16) | ((ulong)record.Group << 32) | ((ulong)record.Dir << 40);
        picker.Set(200UL | suffix, 21, 8, new uint[168]);
        picker.Set(0x01F0UL | suffix, 21, 8, Enumerable.Repeat(uint.MaxValue, 168).ToArray());
        Assert.True(RenderCorpsePicking.TryPick(in input, new Point(100, 200), new Point(122, 219), extract,
            new DynamicSpriteTests.FakeAtlas(anims, []), out bool picked));
        Assert.False(picked);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Corpse_preparation_uses_the_trimmed_horizontal_slice_at_the_threshold(bool flip)
    {
        var frame = new EffectMobileFrame();
        frame.Begin(false, 0);
        var frames = new[] { new AnimFrameEntry { Sprite = new SpriteEntry { OrigW = 21, OrigH = 8, W = 15, H = 6, TrimX = 3, TrimY = 1 } } };
        var sprite = new DynamicSprite { Kind = DynamicSpriteKind.Animation, Id = 0, X = 118, Y = 213,
            SrcX = 9, SrcW = 12, SrcH = 8, Depth = 11, Hue = new Vector3(0, 0, 1), Flags = flip ? DynamicSpriteFlags.Flip : 0 };
        // A mobile at this depth makes the corpse slice a boundary candidate.
        frame.Collect(new[] { sprite }, frames, 1, 11);
        frame.CollectScenerySprites(new[] { sprite }, [], frames);
        Assert.Single(frame.Scenery.ToArray());
        Assert.Equal(new Rectangle(flip ? 121 : 127, 214, 9, 6), frame.Scenery[0].Bounds);
    }
#if CUO_DEVTOOLS
    [Fact]
    public void Independent_checker_detects_anchor_mirror_crop_depth_and_omitted_record_mutations()
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        var facts = new PoseVisualFacts(PoseVisualFields.Ground | PoseVisualFields.SliceProfile, 0,
            Ground: new RenderPoint(4, 6), SliceProfile: 1);
        var profile = new RenderProfile(1, new[] { new RenderSlice(0, 0, 9, 8, -50, 0), new RenderSlice(9, 0, 21, 8, 125, 0) });
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), new RenderPoses(new[] {
            new RenderPoseRecord(400, PoseKind.Corpse, null, null, null, 0, null, facts) }, new RenderProfiles(new[] { profile })));
        var resolver = new RenderFactResolver(metadata, true);
        var extract = new ItemSpriteExtract(null, anims);
        SetResolver(extract, metadata, true);
        var input = Input();
        extract.Select(in input, true, 100, 200, 10);
        var records = extract.Selected.ToArray();
        var first = records[0];
        var key = new PoseKey(400, first.Group, 3, PoseKind.Corpse, first.Frame);
        var checker = typeof(ItemSpriteExtract).Assembly.GetType("ClassicUO.Rendering.Diagnostics.RenderCorpseCheck");
        Assert.NotNull(checker);
        var method = checker.GetMethod("Matches", BindingFlags.Static | BindingFlags.NonPublic);
        bool Matches(DynamicSprite[] actual) => (bool)method.Invoke(null, new object[] {
            resolver, key, anims.PackFrames[first.Id], new RenderPoint(122, 219), false, 10f, actual });
        Assert.True(Matches(records));
        var bad = (DynamicSprite[])records.Clone(); bad[0].X++; Assert.False(Matches(bad));
        bad = (DynamicSprite[])records.Clone(); bad[0].Flags ^= DynamicSpriteFlags.Flip; Assert.False(Matches(bad));
        bad = (DynamicSprite[])records.Clone(); bad[0].SrcX++; Assert.False(Matches(bad));
        bad = (DynamicSprite[])records.Clone(); bad[0].Depth++; Assert.False(Matches(bad));
        Assert.False(Matches(records.Take(1).ToArray()));
    }
#endif
    private static (AnimationsLoader Anims, GpuSpriteTables Tables) Fixture(GameSeam seam)
    {
        var result = DynamicSpriteTests.AnimFixture(71);
        foreach (ref var frame in result.Anims.PackFrames.AsSpan())
        {
            frame.Sprite = new SpriteEntry { OrigW = 21, OrigH = 8, W = 21, H = 8 };
            frame.CenterX = 10; frame.CenterY = -3;
        }
        seam.Game.UO.FileManager.Animations.SetTablesForTests(result.Anims.PackBodies, result.Anims.PackDirs, result.Anims.PackFrames);
        return result;
    }

    private static ItemSpriteInput Input(byte facing = 3, ushort body = 400) => new()
    {
        Graphic = 0x2006, Amount = body, AnimGraphic = body, Layer = facing,
        AllowedToDraw = true, AlphaHue = 255, CorpseSource = new World().GetOrCreateItem(0x40000001)
    };

    private static void SetResolver(ItemSpriteExtract extract, RenderMetadata metadata, bool enabled) =>
        typeof(ItemSpriteExtract).GetProperty("PoseResolverForTests", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(extract, new RenderFactResolver(metadata, enabled));

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ItemView_picking_reads_the_settings_switch_and_the_same_final_bounds(bool enabled)
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), new RenderPoses(new[] {
            new RenderPoseRecord(400, PoseKind.Corpse, null, null, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(4, 6))) }, RenderProfiles.Empty));
        using var fixture = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        using var pack = PackAssets.OpenForTests(fixture.Root);
        typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pack, metadata);
        typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(seam.Game.UO.FileManager, pack);
        var savedSettings = Settings.GlobalSettings;
        var savedMouse = SelectedObject.TranslatedMousePositionByViewport;
        Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
        try
        {
            var world = new World();
            var corpse = world.Writer.UpsertWorldItem(0x40000001, 0x2006, 0, 400, 1000, 1000, 0,
                (Direction)3, 0, 0, 0, out _, out _);
            corpse.RealScreenPosition = new Point(100, 200);
            var input = Input();
            var extract = new ItemSpriteExtract(null, anims);
            SetResolver(extract, RenderMetadata.Empty, false);
            extract.Select(in input, true, 100, 200, 10);
            var first = extract.Selected[0];
            MobileSpriteExtract.TryGetFrames(anims, 400, first.Group, first.Dir, false, true, out _, out int count, out _);
            var animations = seam.Game.UO.Animations;
            var picker = (PixelPicker)animations.GetType().GetField("_picker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(animations);
            var cache = new SpriteInfo[1024][][][];
            cache[400] = new SpriteInfo[80][][];
            cache[400][first.Group] = new SpriteInfo[8][];
            var frames = new SpriteInfo[count];
            for (int i = 0; i < count; i++)
            {
                frames[i] = new SpriteInfo { Texture = GameSeam.TextureWithoutDevice(), UV = new Rectangle(0, 0, 21, 8), Center = new Point(10, -3) };
                picker.Set(400UL | ((ulong)i << 16) | ((ulong)first.Group << 32) | ((ulong)first.Dir << 40),
                    21, 8, Enumerable.Repeat(uint.MaxValue, 21 * 8).ToArray());
            }
            cache[400][first.Group][first.Dir] = frames;
            animations.GetType().GetField("_cache", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(animations, cache);
            SelectedObject.TranslatedMousePositionByViewport = new Point(138, 220);
            Assert.Equal(enabled, corpse.CheckMouseSelection());
            Assert.Equal((ushort)400, corpse.Amount);
            AllocationAssert.Zero(() => corpse.CheckMouseSelection(), operationsPerBatch: 100);
            if (enabled)
            {
                var method = typeof(RenderCorpsePicking).GetMethod("TryVisibleInY", BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(method);
                object[] args = { corpse, 219f, 220f, false };
                Assert.True((bool)method.Invoke(null, args));
                Assert.True((bool)args[3]);
            }
        }
        finally
        {
            Settings.GlobalSettings = savedSettings;
            SelectedObject.TranslatedMousePositionByViewport = savedMouse;
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Invisible_corpse_pose_suppresses_the_complete_body_without_using_live_visibility(bool enabled)
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        var input = Input();
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Corpse, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Invisible, 0, Invisible: true)) }, RenderProfiles.Empty);
        var extract = new ItemSpriteExtract(null, anims);
        SetResolver(extract, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        extract.Select(in input, true, 100, 200, 10);
        Assert.Equal(enabled, extract.Selected.IsEmpty);
    }

    [Theory]
    [InlineData((ushort)400)] [InlineData((ushort)200)]
    public void Human_equipment_and_nonhuman_corpses_keep_the_existing_layer_policy(ushort body)
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        var input = Input(body: body);
        var world = input.CorpseSource.World;
        seam.Game.UO.FileManager.TileData.StaticData[0x1517].AnimID = 0x01F0;
        world.Writer.PlaceInContainer(0x40000002, 0x1517, 1, 0, 0, 0, input.CorpseSource.Serial, out _);
        world.Writer.PlaceCorpseEquipment(input.CorpseSource, 0x40000002, Layer.Shirt);
        var poses = new RenderPoses(new[] { new RenderPoseRecord(0x01F0, PoseKind.Corpse, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(0, 0))) }, RenderProfiles.Empty);
        var extract = new ItemSpriteExtract(null, anims);
        SetResolver(extract, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        extract.Select(in input, true, 100, 200, 10);
        var records = extract.Selected.ToArray();
        Assert.Equal(body == 400 ? 4 : 2, records.Length);
        if (body == 400)
        {
            Assert.Equal((ushort)0x01F0, records[2].Body);
            Assert.Equal(122, records[2].X);
            Assert.Equal(219, records[2].Y);
            Assert.Equal(DynamicSpriteFlags.Equip, records[2].Flags);
        }
        input.CorpseLootSelected = true;
        extract.Select(in input, true, 100, 200, 10);
        var loot = extract.Selected.ToArray();
        Assert.Equal(records.Select(r => (r.X, r.Y, r.SrcY, r.SrcH)), loot.Select(r => (r.X, r.Y, r.SrcY, r.SrcH)));
        Assert.All(loot, r => Assert.Equal(ShaderHueTranslator.GetHueVector(0x34, false, 1), r.Hue));
        Assert.Equal(body, input.Amount);
    }

    [Fact]
    public void Explicit_mirror_reuse_reflects_only_the_marked_corpse_fields()
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        var input = Input(0);
        var extract = new ItemSpriteExtract(null, anims);
        extract.Select(in input, true, 100, 200, 10);
        byte group = extract.Selected[0].Group;
        var profile = new RenderProfile(1, new[] { new RenderSlice(0, 0, 9, 8, -50, 0), new RenderSlice(9, 0, 21, 8, 125, 0) });
        var poses = new RenderPoses(new[] {
            new RenderPoseRecord(400, PoseKind.Corpse, group, 6, null, 0, 0,
                new PoseVisualFacts(PoseVisualFields.Ground | PoseVisualFields.SliceProfile, 0,
                    Ground: new RenderPoint(4, 6), SliceProfile: 1)),
            new RenderPoseRecord(400, PoseKind.Corpse, group, 0, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(0, 0))) }, new RenderProfiles(new[] { profile }));
        SetResolver(extract, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        extract.Select(in input, true, 100, 200, 10);
        Assert.Equal(122, extract.Selected[0].X);
        Assert.Equal(219, extract.Selected[0].Y);
        Assert.Equal(0, extract.Selected[0].SrcX);
        Assert.Equal(9, extract.Selected[0].SrcW);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Maximum_slice_list_is_complete_and_has_no_warm_select_or_GPU_allocation(bool enabled)
    {
        using var seam = new GameSeam();
        var (anims, tables) = Fixture(seam);
        foreach (ref var frame in anims.PackFrames.AsSpan())
            frame.Sprite = new SpriteEntry { OrigW = 512, OrigH = 1, W = 512, H = 1 };
        var profile = new RenderProfile(1, Enumerable.Range(0, 512).Select(i => new RenderSlice(i, 0, i + 1, 1, i - 256, 0)).ToArray());
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Corpse, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.SliceProfile, 0, SliceProfile: 1)) }, new RenderProfiles(new[] { profile }));
        var input = Input();
        var extract = new ItemSpriteExtract(null, anims);
        SetResolver(extract, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        extract.Select(in input, true, 100, 200, 10);
        Assert.Equal(enabled ? 512 : 2, extract.Selected.Length);
        if (enabled) Assert.Equal(Enumerable.Range(0, 512), extract.Selected.ToArray().Select(s => s.SrcX));
        extract.Emit(in input, in tables, 0, 0, 100, 200, 10);
        Assert.Equal(enabled ? 512 : 1, extract.Instances.Length);
        AllocationAssert.Zero(() => {
            for (int i = 0; i < 100; i++)
            {
                extract.Select(in input, true, 100, 200, 10);
                extract.Emit(in input, in tables, 0, 0, 100, 200, 10);
            }
        });
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void All_facings_share_rectangles_between_both_sinks_and_pick_coverage(byte facing)
    {
        using var seam = new GameSeam();
        var (anims, tables) = Fixture(seam);
        var input = Input(facing);
        var profile = new RenderProfile(1, new[] { new RenderSlice(0, 0, 9, 8, -50, 0), new RenderSlice(9, 0, 21, 8, 125, 0) });
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Corpse, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground | PoseVisualFields.SliceProfile, 0, Ground: new RenderPoint(4, 6), SliceProfile: 1)) },
            new RenderProfiles(new[] { profile }));
        var extract = new ItemSpriteExtract(null, anims);
        SetResolver(extract, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        extract.Select(in input, true, 100, 200, 10);
        var selected = extract.Selected.ToArray();
        var atlas = new DynamicSpriteTests.FakeAtlas(anims, []);
        var gpu = new Uo.Render.SpriteInstance[4]; int count = 0;
        foreach (var sprite in selected)
        {
            Assert.Equal(AnimConst.MapDirection(facing).Mirrored, sprite.Flipped);
            Assert.True(LegacySpriteResolve.Resolve(atlas, in sprite, out var legacy));
            GpuSpriteResolve.Resolve(in tables, in sprite, 0, 0, ref gpu, ref count);
            Assert.Equal(legacy.Position.X, gpu[count - 1].X);
            Assert.Equal(legacy.Position.Y, gpu[count - 1].Y);
            Assert.Equal(legacy.Source.Width, gpu[count - 1].Width);
            Assert.Equal(legacy.Source.Height, gpu[count - 1].Height);
            Assert.Equal(118 + (sprite.Flipped ? 21 - sprite.SrcX - sprite.SrcW : sprite.SrcX), legacy.Position.X);
        }
        Assert.Equal(2, count);
        // Seed the canonical pixel cache, independently of atlas readiness. Test every boundary of the final footprint.
        var picker = (PixelPicker)seam.Game.UO.Animations.GetType().GetField("_picker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(seam.Game.UO.Animations);
        var pixels = Enumerable.Repeat(uint.MaxValue, 21 * 8).ToArray();
        foreach (var sprite in selected)
            picker.Set(sprite.Body | ((ulong)sprite.Frame << 16) | ((ulong)sprite.Group << 32) | ((ulong)sprite.Dir << 40), 21, 8, pixels);
        var type = typeof(ItemSpriteExtract).Assembly.GetType("ClassicUO.Game.RenderCorpsePicking");
        Assert.NotNull(type);
        var method = type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Single(m => m.Name == "TryPick" && m.GetParameters().Length == 6);
        foreach (var probe in new[] { (118, 213, true), (138, 220, true), (117, 213, false), (139, 213, false), (118, 212, false), (118, 221, false) })
        {
            object[] args = { input, new Point(100, 200), new Point(probe.Item1, probe.Item2), extract, atlas, false };
            Assert.True((bool)method.Invoke(null, args));
            Assert.Equal(probe.Item3, (bool)args[5]);
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Corpse_alias_and_clamped_frame_select_the_authored_death_patch(bool enabled)
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        anims.PackBodies[400].AliasBody = 0x01F0;
        anims.PackBodies[400].CorpseBody = 200;
        var extract = new ItemSpriteExtract(null, anims);
        var input = Input();
        extract.Select(in input, true, 100, 200, 10);
        byte group = extract.Selected[0].Group;
        int directory = (int)anims.PackBodies[200].FirstDir + group * 8 + 3;
        anims.PackDirs[directory].FrameCount = 2;
        var poses = new RenderPoses(new[] { new RenderPoseRecord(200, PoseKind.Corpse, group, 3, 1, 2, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(0, 0))) }, RenderProfiles.Empty);
        SetResolver(extract, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        input.AnimIndex = 0;
        extract.Select(in input, true, 100, 200, 10);
        Assert.Equal(112, extract.Selected[0].X);
        input.AnimIndex = 255;
        extract.Select(in input, true, 100, 200, 10);
        Assert.Equal((byte)1, extract.Selected[0].Frame);
        Assert.Equal(enabled ? 122 : 112, extract.Selected[0].X);
        anims.PackDirs[directory].FrameCount = 0;
        extract.Select(in input, true, 100, 200, 10);
        Assert.Empty(extract.Selected.ToArray());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Live_only_metadata_keeps_corpse_fallback_and_warm_extraction_allocates_nothing(bool enabled)
    {
        using var seam = new GameSeam();
        var (anims, _) = Fixture(seam);
        var input = Input();
        var extract = new ItemSpriteExtract(null, anims);
        extract.Select(in input, true, 100, 200, 10);
        var baseline = extract.Selected.ToArray();
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(999, 999))) }, RenderProfiles.Empty);
        SetResolver(extract, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        extract.Select(in input, true, 100, 200, 10);
        Assert.Equal(baseline, extract.Selected.ToArray());
        AllocationAssert.Zero(() => { for (int i = 0; i < 100; i++) extract.Select(in input, true, 100, 200, 10); });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Corpse_ground_and_slices_replace_only_the_corpse_pose(bool enabled)
    {
        using var seam = new GameSeam();
        var (anims, tables) = DynamicSpriteTests.AnimFixture(71);
        seam.Game.UO.FileManager.Animations.SetTablesForTests(anims.PackBodies, anims.PackDirs, anims.PackFrames);
        var profiles = new RenderProfiles(new[] { new RenderProfile(1, new[] {
            new RenderSlice(0, 0, 9, 8, -50, 0), new RenderSlice(9, 0, 21, 8, 125, 0) }) });
        foreach (ref var frame in anims.PackFrames.AsSpan())
        {
            frame.Sprite = new SpriteEntry { OrigW = 21, OrigH = 8, W = 21, H = 8 };
            frame.CenterX = 10; frame.CenterY = -3;
        }
        var poses = new RenderPoses(new[] {
            new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(999, 999))),
            new RenderPoseRecord(400, PoseKind.Corpse, null, null, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Ground | PoseVisualFields.SliceProfile, 0,
                    Ground: new RenderPoint(4, 6), SliceProfile: 1)) }, profiles);
        var extract = new ItemSpriteExtract(null, anims);
        typeof(ItemSpriteExtract).GetProperty("PoseResolverForTests", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(extract, new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled));
        var input = new ItemSpriteInput { Graphic = 0x2006, Amount = 400, AnimGraphic = 400,
            Layer = 3, AllowedToDraw = true, AlphaHue = 255,
            CorpseSource = new World().GetOrCreateItem(0x40000001) };
        Assert.True(extract.Select(in input, true, 100, 200, 10));
        var selected = extract.Selected.ToArray();
        Assert.Equal(2, selected.Length);
        Assert.Equal(enabled ? 118 : 112, selected[0].X);
        Assert.Equal(enabled ? 213 : 214, selected[0].Y);
        Assert.Equal(enabled ? 9 : 0, selected[0].SrcW);
        Assert.Equal(enabled ? 10.5f : 11f, selected[0].Depth);
        Assert.Equal(enabled ? 12.25f : 13f, selected[1].Depth);
    }
}
