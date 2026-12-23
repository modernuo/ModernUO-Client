using ClassicUO.UnitTests.TestSupport;
using System;
using System.IO;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using ClassicUO.Utility;
using ClassicUO.UnitTests.Assets;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed partial class RenderMetadataFallbackTests
{
    [Fact]
    public void Migration_Switch_Defaults_Off() => Assert.False(new Settings().RenderMetadata);

    [Fact]
    public void Session_Loads_Once_And_Does_Not_Observe_File_Changes()
    {
        using var f = new RenderMountMetadataTests.PackFixture(RenderMountMetadataTests.Defaults());
        using var pack = PackAssets.OpenForTests(f.Root);
        Assert.True(pack.RenderMetadata.ResolveItem(0x3EB4).HasMountBody);
        File.WriteAllBytes(f.ItemsPath, [0]);
        Assert.True(pack.RenderMetadata.ResolveItem(0x3EB4).HasMountBody);
    }

    [Fact]
    public void PackSet_And_Facet_Views_Share_The_Host_Metadata_Object()
    {
        using var f = new RenderMountMetadataTests.PackFixture(RenderMountMetadataTests.Defaults());
        Directory.CreateDirectory(Path.Combine(f.Root, "art"));
        SpriteTable.Write(Path.Combine(f.Root, "art/sprites.bin"), []);
        TileDataFile.Write(Path.Combine(f.Root, TableConst.TileDataFile), new LandTileInfo[0x4000], new StaticTileInfo[0x10000], [0]);
        HueRawFile.Write(Path.Combine(f.Root, TableConst.HueRawFile), []);
        for (int facet = 0; facet < 2; facet++)
        {
            string dir = Path.Combine(f.Root, "map", facet.ToString());
            Directory.CreateDirectory(dir);
            FacetFileIo.Write(dir, new FacetInfo { Index = facet, Width = 8, Height = 8, BlocksX = 1, BlocksY = 1 });
        }
        using var host = PackAssets.OpenForTests(f.Root);
        var tables = new Uo.Render.PackTables { RenderMetadata = host.RenderMetadata };
        var gpu = new Uo.Render.PackSet(f.Root, 0, null, tables);
        Assert.Same(host.RenderMetadata, gpu.RenderMetadata);
        Assert.Same(host.RenderMetadata, gpu.WithFacet(1).RenderMetadata);
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("malformed")]
    [InlineData("schema")]
    [InlineData("policy")]
    [InlineData("hash")]
    [InlineData("source")]
    [InlineData("dependency")]
    [InlineData("duplicate")]
    [InlineData("unadvertised")]
    public void Invalid_Whole_Table_Falls_Back_For_Both_Switch_States(string damage)
    {
        using var f = new RenderMountMetadataTests.PackFixture(RenderMountMetadataTests.Defaults());
        switch (damage)
        {
            case "absent": File.Delete(f.ItemsPath); break;
            case "malformed": File.WriteAllBytes(f.ItemsPath, [0]); f.RehashItems(); break;
            case "schema": f.Manifest.RenderMetadata[0].Schema = 2; break;
            case "policy": f.Manifest.RenderMetadata[0].Policy = 2; break;
            case "hash": f.Manifest.RenderMetadata[0].Sha256 = new string('b', 64); break;
            case "source": f.Manifest.RenderMetadata[0].SourceSetSha256 = new string('b', 64); break;
            case "dependency": f.Manifest.RenderMetadata[0].Dependencies.Add(new(RenderDependencyKind.BodyContent, 1, new string('b', 64))); break;
            case "duplicate": f.Manifest.RenderMetadata.Add(f.Manifest.RenderMetadata[0]); break;
            case "unadvertised": f.Manifest.RenderMetadata = null; break;
        }
        f.SaveManifest();
        using var pack = PackAssets.OpenForTests(f.Root);
        Assert.Same(RenderMetadata.Empty, pack.RenderMetadata);
        foreach (bool enabled in new[] { false, true })
        {
            var r = new RenderFactResolver(pack.RenderMetadata, enabled);
            Assert.Equal(122, r.MountBody(0x3EB4, 0));
            Assert.Equal(-36, r.MountOffsetY(0x3EB4, new MountSeat(-27, false)));
        }
    }

    [Fact]
    public void Unvalidated_Canonical_Dependencies_Reject_The_Complete_Item_Table()
    {
        using var f = new RenderMountMetadataTests.PackFixture(RenderMountMetadataTests.Defaults(),
            [new(RenderDependencyKind.BodyContent, 200, new string('b', 64))]);
        using var pack = PackAssets.OpenForTests(f.Root);
        Assert.Same(RenderMetadata.Empty, pack.RenderMetadata);
        Assert.Contains("dependency", pack.RenderMetadataReason);
    }

    [Fact]
    public void Metadata_And_Switch_Identity_Invalidate_Selection_Cache()
    {
        var metadata = RenderMountMetadataTests.Defaults();
        var a = new MobileFrameCache.SelectKey { MetadataIdentity = metadata, RenderMetadataEnabled = true };
        var b = a;
        Assert.True(a.Equals(b));
        b.RenderMetadataEnabled = false;
        Assert.False(a.Equals(b));
        b = a;
        b.MetadataIdentity = RenderMountMetadataTests.Defaults();
        Assert.False(a.Equals(b));
    }

    [Fact]
    public void Empty_Pack_Sessions_Have_Distinct_Resolver_Identity()
    {
        using var f = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        f.Manifest.RenderMetadata = null;
        f.SaveManifest();
        using var a = PackAssets.OpenForTests(f.Root);
        using var b = PackAssets.OpenForTests(f.Root);
        Assert.Same(RenderMetadata.Empty, a.RenderMetadata);
        Assert.Same(RenderMetadata.Empty, b.RenderMetadata);
        Assert.NotSame(RenderFactResolver.FromPack(a, false).Identity, RenderFactResolver.FromPack(b, false).Identity);
    }

    [Fact]
    public void Shared_Cache_Key_Changes_When_Metadata_Descriptor_Changes()
    {
        using var f = new RenderMountMetadataTests.PackFixture(RenderMountMetadataTests.Defaults());
        string manifest = Path.Combine(f.Root, "manifest.json");
        string old = SharedTableCache.PackKeyOf(manifest);
        f.Manifest.RenderMetadata[0].SourceSetSha256 = new string('b', 64);
        f.SaveManifest();
        Assert.NotEqual(old, SharedTableCache.PackKeyOf(manifest));
    }

    [Fact]
    public void Custom_Row_Reaches_Item_Pick_And_Shared_Extraction_And_Invalidates_Cached_Selection()
    {
        using var seam = new GameSeam();
        var metadata = new RenderMetadata([
            new RenderItemRecord(42, new(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY, MountBodyMode.Explicit, 200, 17)),
            new RenderItemRecord(43, new(ItemVisualFields.MountBody, MountBodyMode.None, 0, 0))]);
        using var f = new RenderMountMetadataTests.PackFixture(metadata);
        using var pack = PackAssets.OpenForTests(f.Root);
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(fm, pack);
        var (fixture, tables) = DynamicSpriteTests.AnimFixture(5);
        fixture.PackBodies[42] = fixture.PackBodies[200];
        foreach (ref var frame in fixture.PackFrames.AsSpan())
        {
            frame.Sprite.TrimX = frame.Sprite.TrimY = 0;
            frame.Sprite.W = frame.Sprite.OrigW;
            frame.Sprite.H = frame.Sprite.OrigH;
        }
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        var saved = Settings.GlobalSettings;
        uint savedTicks = Time.Ticks;
        RandomHelper.State savedRandom = RandomHelper.Save();
        Settings.GlobalSettings = new Settings();
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out _);
            Mobile mobile = world.GetOrCreateMobile(0x1234);
            world.Writer.SetMobileBody(mobile, 400, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.East);
            mobile.AlphaHue = 255;
            Item mount = world.Writer.Equip(0x40001234, 42, Layer.Mount, mobile.Serial, 0, out _, out _);
            Assert.NotNull(mount);
            Assert.True(world.Ecs.Mirror.TryGetEntity(mobile.Serial, out var entity), "mobile mirror missing");
            var extract = new MobileSpriteExtract(fm.Animations);
            var atlas = new DynamicSpriteTests.FakeAtlas(fm.Animations, []);

            foreach (bool enabled in new[] { false, true, false })
            {
                Settings.GlobalSettings.RenderMetadata = enabled;
                world.Ecs.Animation.Update(world, mobile, entity);
                var state = Records.GetCold<AnimationState>(entity);
                Assert.Equal(enabled ? 200 : 42, state.MountBody);
                Assert.Equal(enabled ? 17 : 0, state.MountOffsetY);
                // MobileView's pick asks the real Item and the same seat rule used by Select.
                Assert.Equal(state.MountBody, mount.GetVisualGraphicForAnimation());
                Assert.Equal(state.MountOffsetY, AnimationRules.MountOffsetY(mount.Graphic,
                    seam.Game.UO.Animations.GetMountSeat(mount.GetVisualGraphicForAnimation())));
                Records.GetCold<AnimationState>(entity).Flags &= ~AnimStateFlags.Shadow;

                extract.Begin(in tables, 0, 0);
                extract.Select(entity, 600, 400, 812.25f);
                Assert.True(extract.Selected.Length > 0, $"no selected records: flags={state.Flags}");
                var instances = new Uo.Render.SpriteInstance[256];
                int count = 0;
                foreach (ref readonly var sprite in extract.Selected)
                {
                    Assert.True(LegacySpriteResolve.Resolve(atlas, in sprite, out var legacy), $"Legacy rejected body={sprite.Body} group={sprite.Group} frame={sprite.Frame} srcH={sprite.SrcH}");
                    int before = count;
                    GpuSpriteResolve.Resolve(in tables, in sprite, 0, 0, ref instances, ref count);
                    Assert.True(count > before, $"GPU rejected body={sprite.Body} group={sprite.Group} frame={sprite.Frame} srcH={sprite.SrcH}");
                    Assert.Equal(legacy.Position.Y, instances[before].Y);
                }
                extract.Begin(in tables, 0, 0);
                extract.Emit(entity, 600, 400, 812.25f);
                Assert.Equal(count, extract.Count);

                // Resident synthetic tables and atlas: all three consumers reuse their warmed buffers.
                AllocationAssert.Zero(() =>
                {
                    for (int i = 0; i < 1000; i++)
                    {
                        extract.Begin(in tables, 0, 0);
                        extract.Select(entity, 600, 400, 812.25f);
                        count = 0;
                        foreach (ref readonly var sprite in extract.Selected)
                        {
                            LegacySpriteResolve.Resolve(atlas, in sprite, out _);
                            GpuSpriteResolve.Resolve(in tables, in sprite, 0, 0, ref instances, ref count);
                        }
                        extract.Begin(in tables, 0, 0);
                        extract.Emit(entity, 600, 400, 812.25f);
                    }
                });
                for (int i = 0; i < 1000; i++) world.Ecs.Animation.Update(world, mobile, entity);
                AllocationAssert.Zero(() =>
                {
                    for (int i = 0; i < 1000; i++) world.Ecs.Animation.Update(world, mobile, entity);
                });
            }

            world.Writer.Equip(0x40001234, 43, Layer.Mount, mobile.Serial, 0, out _, out _);
            foreach (bool enabled in new[] { false, true, false })
            {
                Settings.GlobalSettings.RenderMetadata = enabled;
                world.Ecs.Animation.Update(world, mobile, entity);
                var state = Records.GetCold<AnimationState>(entity);
                Assert.True(mobile.IsMounted);
                Assert.True((state.Flags & AnimStateFlags.Mounted) != 0);
                Assert.Equal(!enabled, (state.Flags & AnimStateFlags.MountDrawn) != 0);
            }
        }
        finally
        {
            Settings.GlobalSettings = saved;
            Time.Ticks = savedTicks;
            RandomHelper.Restore(savedRandom);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Actual_Picker_Uses_Custom_Rider_Offset_And_Never_Picks_An_Authored_Tiller_Mount(bool enabled)
    {
        using var seam = new GameSeam();
        var metadata = new RenderMetadata([
            new RenderItemRecord(42, new(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY, MountBodyMode.Explicit, 200, 17)),
            new RenderItemRecord(0x3E96, new(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY, MountBodyMode.Explicit, 200, 17))]);
        using var f = new RenderMountMetadataTests.PackFixture(metadata);
        using var pack = PackAssets.OpenForTests(f.Root);
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        fixture.PackBodies[42] = fixture.PackBodies[200];
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        var saved = Settings.GlobalSettings;
        uint savedTicks = Time.Ticks;
        RandomHelper.State savedRandom = RandomHelper.Save();
        Point savedMouse = SelectedObject.TranslatedMousePositionByViewport;
        Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out _);
            Mobile mobile = world.GetOrCreateMobile(0x12345F);
            world.Writer.SetMobileBody(mobile, 400, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            mobile.RealScreenPosition = Point.Zero;
            mobile.FrameInfo = new Rectangle(0, 100, 200, 200);
            world.Writer.Equip(0x40001234, 42, Layer.Mount, mobile.Serial, 0, out _, out _);
            PickFrames(seam, mountOpaque: false);
            SelectedObject.TranslatedMousePositionByViewport = new Point(23, 28);
            Assert.Equal(enabled, mobile.CheckMouseSelection());

            world.Writer.Equip(0x40001234, 0x3E96, Layer.Mount, mobile.Serial, 0, out _, out _);
            PickFrames(seam, mountOpaque: true);
            SelectedObject.TranslatedMousePositionByViewport = new Point(23, 10);
            Assert.False(mobile.IsMounted);
            Assert.False(mobile.CheckMouseSelection());
        }
        finally
        {
            Settings.GlobalSettings = saved;
            Time.Ticks = savedTicks;
            RandomHelper.Restore(savedRandom);
            SelectedObject.TranslatedMousePositionByViewport = savedMouse;
        }
    }

    [Fact]
    public void Visual_None_Does_Not_Change_Mounted_Gameplay_Or_Step_Pacing()
    {
        using var seam = new GameSeam();
        using var f = new RenderMountMetadataTests.PackFixture(new RenderMetadata([
            new RenderItemRecord(42, new(ItemVisualFields.MountBody, MountBodyMode.None, 0, 0))]));
        using var pack = PackAssets.OpenForTests(f.Root);
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        fixture.PackBodies[42] = fixture.PackBodies[200];
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        var saved = Settings.GlobalSettings;
        uint savedTicks = Time.Ticks;
        RandomHelper.State savedRandom = RandomHelper.Save();
        Settings.GlobalSettings = new Settings();
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out _);
            var mobile = world.GetOrCreateMobile(0x1234);
            world.Writer.SetMobileBody(mobile, 400, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            world.Writer.Equip(0x40001234, 42, Layer.Mount, mobile.Serial, 0, out _, out _);
            Assert.True(world.Ecs.Mirror.TryGetEntity(mobile.Serial, out var entity));
            foreach (bool enabled in new[] { false, true, false })
            {
                Settings.GlobalSettings.RenderMetadata = enabled;
                world.Ecs.Animation.Update(world, mobile, entity);
                var slots = Records.GetCold<EquipmentSlots>(entity);
                var state = Records.GetCold<AnimationState>(entity);
                Assert.True(mobile.IsMounted);
                Assert.True(slots.Mounted);
                Assert.True((state.Flags & AnimStateFlags.Mounted) != 0);
                Assert.Equal(100, MovementSpeed.TimeToCompleteMovement(true, mobile.IsMounted));
                Assert.Equal(200, MovementSpeed.TimeToCompleteMovement(false, slots.Mounted));
                foreach (bool run in new[] { false, true })
                {
                    uint duration = run ? 100u : 200u;
                    var input = new StepInput { Mounted = slots.Mounted, IsPlayer = true, Count = 1,
                        Front = new StepEntry { X = 1, Direction = (byte)Direction.East, Run = run } };
                    StepRules.Decide(in input, duration - 1, 0, out var before);
                    StepRules.Decide(in input, duration, 0, out var after);
                    Assert.False(before.Remove);
                    Assert.True(after.Remove);
                }
                Assert.Equal(!enabled, (state.Flags & AnimStateFlags.MountDrawn) != 0);
                Assert.Equal(enabled ? 0 : 42, state.MountBody);
                Assert.True(new RenderFactResolver(pack.RenderMetadata, enabled).IsMounted(1, 42, 0));
            }
        }
        finally
        {
            Settings.GlobalSettings = saved;
            Time.Ticks = savedTicks;
            RandomHelper.Restore(savedRandom);
        }
    }

    [Theory]
    [InlineData("default")]
    [InlineData("unadvertised")]
    [InlineData("malformed")]
    [InlineData("schema")]
    [InlineData("dependency")]
    public void Tiller_Without_Admitted_Facts_Preserves_Actual_Picking(string damage)
    {
        using var seam = new GameSeam();
        using var f = new RenderMountMetadataTests.PackFixture(RenderMountMetadataTests.Defaults(),
            damage == "dependency" ? [new(RenderDependencyKind.BodyContent, 200, new string('b', 64))] : null);
        switch (damage)
        {
            case "unadvertised": f.Manifest.RenderMetadata = null; break;
            case "malformed": File.WriteAllBytes(f.ItemsPath, [0]); f.RehashItems(); break;
            case "schema": f.Manifest.RenderMetadata[0].Schema = 2; break;
        }
        f.SaveManifest();
        using var pack = PackAssets.OpenForTests(f.Root);
        if (damage != "default") Assert.Same(RenderMetadata.Empty, pack.RenderMetadata);
        if (damage == "dependency") Assert.Contains("dependency", pack.RenderMetadataReason);
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        fm.TileData.StaticData[0x3E96].AnimID = 200;
        var saved = Settings.GlobalSettings;
        uint savedTicks = Time.Ticks;
        RandomHelper.State savedRandom = RandomHelper.Save();
        Point savedMouse = SelectedObject.TranslatedMousePositionByViewport;
        Settings.GlobalSettings = new Settings();
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out _);
            var mobile = world.GetOrCreateMobile(0x12345F);
            world.Writer.SetMobileBody(mobile, 400, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            mobile.RealScreenPosition = Point.Zero;
            mobile.FrameInfo = new Rectangle(0, 100, 200, 200);
            world.Writer.Equip(0x40001234, 0x3E96, Layer.Mount, mobile.Serial, 0, out _, out _);
            PickFrames(seam, mountOpaque: true);
            SelectedObject.TranslatedMousePositionByViewport = new Point(23, 10);
            foreach (bool enabled in new[] { false, true, false })
            {
                Settings.GlobalSettings.RenderMetadata = enabled;
                Assert.False(mobile.IsMounted);
                Assert.Equal(200, mobile.FindItemByLayer(Layer.Mount).GetGraphicForAnimation());
                Assert.True(mobile.CheckMouseSelection());
            }
        }
        finally
        {
            Settings.GlobalSettings = saved;
            Time.Ticks = savedTicks;
            RandomHelper.Restore(savedRandom);
            SelectedObject.TranslatedMousePositionByViewport = savedMouse;
        }
    }

    [Fact]
    public void VisualBodyRemapReachesBothRenderersAndPickerWithoutGameplayClassification()
    {
        using var seam = new GameSeam();
        using var fixturePack = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        using var pack = PackAssets.OpenForTests(fixturePack.Root);
        var profiles = new RenderProfiles(new[] { new RenderProfile(1, weaponClass: WeaponActionClass.TwoHanded) });
        var poses = new RenderPoses(new[] { new RenderPoseRecord(999, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.VisualBodyKind | PoseVisualFields.GhostTarget | PoseVisualFields.ActionProfile, 0,
                VisualBodyKind: VisualBodyKind.Human, GhostTarget: 400, ActionProfile: 1)) }, profiles);
        typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses));
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(fm, pack);
        var (fixture, tables) = DynamicSpriteTests.AnimFixture(5);
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        var saved = Settings.GlobalSettings;
        uint ticks = Time.Ticks;
        var random = RandomHelper.Save();
        var mouse = SelectedObject.TranslatedMousePositionByViewport;
        Settings.GlobalSettings = new Settings();
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out _);
            var mobile = world.GetOrCreateMobile(0x123456);
            world.Writer.SetMobileBody(mobile, 999, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            mobile.RealScreenPosition = Point.Zero;
            mobile.FrameInfo = new Rectangle(0, 100, 200, 200);
            mobile.AlphaHue = 255;
            Assert.True(world.Ecs.Mirror.TryGetEntity(mobile.Serial, out var entity));
            var extract = new MobileSpriteExtract(fm.Animations);
            var atlas = new DynamicSpriteTests.FakeAtlas(fm.Animations, []);
            var instances = new Uo.Render.SpriteInstance[256];
            foreach (bool enabled in new[] { false, true, false })
            {
                Settings.GlobalSettings.RenderMetadata = enabled;
                var actionInput = new AnimGroupInput { ServerGroup = 255, WarMode = true, Hand2 = new HandItem { Present = true, AnimId = 999 } };
                Assert.Equal(7, AnimationGroupRules.Select(actionInput, 400, true, seam.Game.UO.Animations));
                world.Ecs.Animation.Update(world, mobile, entity);
                ref var state = ref Records.GetCold<AnimationState>(entity);
                Assert.Equal(enabled ? 400 : 999, state.Body);
                Assert.Equal(enabled, (state.Flags & AnimStateFlags.Human) != 0);
                Assert.False(mobile.IsHuman); Assert.False(mobile.IsDead); Assert.False(mobile.IsMounted);
                Assert.Equal(999, mobile.GetGraphicForAnimation());
                Assert.Equal(400, MovementSpeed.TimeToCompleteMovement(false, mobile.IsMounted));
                if (!enabled) continue;
                state.Flags &= ~AnimStateFlags.Shadow;
                extract.Begin(tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
                Assert.NotEmpty(extract.Selected.ToArray());
                int count = 0;
                foreach (ref readonly var sprite in extract.Selected)
                {
                    Assert.Equal(400, sprite.Body);
                    Assert.True(LegacySpriteResolve.Resolve(atlas, sprite, out var legacy));
                    int before = count;
                    GpuSpriteResolve.Resolve(tables, sprite, 0, 0, ref instances, ref count);
                    var frame = fixture.PackFrames[sprite.Id].Sprite;
                    int top = Math.Max(sprite.SrcY, frame.TrimY);
                    int bottom = Math.Min(sprite.SrcY + sprite.SrcH, frame.TrimY + frame.H);
                    if (bottom > top)
                    {
                        Assert.Equal(before + 1, count);
                        Assert.Equal(legacy.Position.Y + top - sprite.SrcY, instances[before].Y);
                    }
                    else Assert.Equal(before, count);
                }
                PickFrames(seam, mountOpaque: false);
                SelectedObject.TranslatedMousePositionByViewport = new Point(23, 10);
                Assert.True(mobile.CheckMouseSelection());
            }
        }
        finally { Settings.GlobalSettings = saved; Time.Ticks = ticks; RandomHelper.Restore(random); SelectedObject.TranslatedMousePositionByViewport = mouse; }
    }

    private static void PickFrames(GameSeam seam, bool mountOpaque, ushort equipmentBody = 0, byte equipmentGroup = 0)
    {
        var animations = seam.Game.UO.Animations;
        var cache = new SpriteInfo[1024][][][];
        var picker = (PixelPicker)animations.GetType().GetField("_picker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(animations);
        picker.Clear();
        var texture = GameSeam.TextureWithoutDevice();
        foreach (ushort body in new ushort[] { 42, 200, 400, equipmentBody })
        {
            if (body == 0) continue;
            cache[body] = new SpriteInfo[80][][];
            uint[] pixels = new uint[100];
            if (body == 400 ? !mountOpaque : mountOpaque) Array.Fill(pixels, uint.MaxValue);
            for (byte action = 0; action < 80; action++)
            {
                uint[] framePixels = body == equipmentBody ? new uint[100] : pixels;
                if (body == equipmentBody && action == equipmentGroup) Array.Fill(framePixels, uint.MaxValue);
                cache[body][action] = new SpriteInfo[8][];
                for (byte direction = 0; direction < 8; direction++)
                {
                    cache[body][action][direction] = [new SpriteInfo { Texture = texture, UV = new Rectangle(0, 0, 10, 10) }];
                    picker.Set(body | ((ulong)action << 32) | ((ulong)direction << 40), 10, 10, framePixels);
                }
            }
        }
        animations.GetType().GetField("_cache", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(animations, cache);
    }
}
