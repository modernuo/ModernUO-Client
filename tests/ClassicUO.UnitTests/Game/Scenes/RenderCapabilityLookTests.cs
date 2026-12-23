using System;
using System.Linq;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Assets;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed partial class RenderMetadataFallbackTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void PrefetchAndReadinessUseTheVisualBodyActionAndEquipment(bool enabled)
    {
        using var seam = new GameSeam();
        using var fixturePack = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        using var pack = PackAssets.OpenForTests(fixturePack.Root);
        var profiles = new RenderProfiles(new[] { new RenderProfile(1, weaponClass: WeaponActionClass.TwoHanded) });
        var poses = new RenderPoses(new[] {
            new RenderPoseRecord(999, PoseKind.Live, null, null, null, 0, null, new(PoseVisualFields.VisualBodyKind | PoseVisualFields.GhostTarget, 0, VisualBodyKind: VisualBodyKind.Human, GhostTarget: 400)),
            new RenderPoseRecord(500, PoseKind.Live, null, null, null, 0, null, new(PoseVisualFields.ActionProfile, 0, ActionProfile: 1))
        }, profiles);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", fields).SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses));
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", fields).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        fixture.PackBodies[999] = fixture.PackBodies[400]; fixture.PackBodies[500] = fixture.PackBodies[496];
        for (int i = 0; i < fixture.PackDirs.Length; i++) fixture.PackDirs[i].FrameCount = 0;
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        fm.TileData.StaticData[42] = new StaticTiles(0,0,0,0,500,0,0,0,"");
        var saved = Settings.GlobalSettings;
        var random = ClassicUO.Utility.RandomHelper.Save();
        Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out var mobile);
            world.Writer.SetMobileBody(mobile, 999, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            world.Writer.SetWarMode(mobile, true);
            world.Writer.Equip(0x40001234, 42, Layer.TwoHanded, mobile.Serial, 0, out _, out _);
            var cache = new SpriteInfo[1024][][][];
            seam.Game.UO.Animations.GetType().GetField("_cache", fields).SetValue(seam.Game.UO.Animations, cache);
            Assert.False(LookPrefetch.LookComplete(mobile));
            long before = LookPrefetch.Requested;
            var method = typeof(LookPrefetch).GetMethod("PrefetchMobile", BindingFlags.Static | BindingFlags.NonPublic, new[] { typeof(Mobile) });
            method.Invoke(null, new object[] { mobile });
            Assert.Equal(enabled ? 2 : 1, LookPrefetch.Requested - before);
            Assert.NotNull(cache[enabled ? 400 : 999]?[enabled ? 8 : 7]?[1]);
            if (enabled) { Assert.Null(cache[999]); Assert.NotNull(cache[500]?[8]?[1]); }
            Assert.True(LookPrefetch.LookComplete(mobile));
            cache = new SpriteInfo[1024][][][];
            seam.Game.UO.Animations.GetType().GetField("_cache", fields).SetValue(seam.Game.UO.Animations, cache);
            world.AsyncTurn.Note(mobile.Serial); world.AsyncTurn.Drain();
            Assert.NotNull(cache[enabled ? 400 : 999]?[enabled ? 8 : 7]);
            if (enabled) Assert.Null(cache[999]);
            Assert.False(mobile.IsHuman);
            Assert.Equal(7, Mobile.GetGroupForAnimation(mobile, 999, true));
        }
        finally { Settings.GlobalSettings = saved; ClassicUO.Utility.RandomHelper.Restore(random); }
    }
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void CustomGargoyleEquipmentPickerUsesTheDrawnLayerAction(bool enabled, bool authored)
    {
        using var seam = new GameSeam();
        using var fixturePack = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        using var pack = PackAssets.OpenForTests(fixturePack.Root);
        ushort body = authored ? (ushort)400 : (ushort)666;
        var poses = authored ? new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new(PoseVisualFields.VisualBodyKind, 0, VisualBodyKind: VisualBodyKind.Gargoyle)) }, RenderProfiles.Empty) : RenderPoses.Empty;
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", fields).SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses));
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", fields).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        fixture.PackBodies[666] = fixture.PackBodies[400];
        var dirs = fixture.PackDirs.ToList();
        var entry = fixture.PackBodies[496];
        uint oldFirst = entry.FirstDir;
        entry.FirstDir = (uint)dirs.Count; entry.ActionCount = 38; entry.Flags = (uint)AnimationFlags.UseUopAnimation;
        for (int action = 0; action < 38; action++) for (int d = 0; d < 8; d++) dirs.Add(fixture.PackDirs[oldFirst + 4 * 8 + d]);
        fixture.PackBodies[496] = entry;
        fm.Animations.SetTablesForTests(fixture.PackBodies, dirs.ToArray(), fixture.PackFrames);
        fm.TileData.StaticData[42] = new StaticTiles(0,0,0,0,496,0,0,0,"");
        var saved = Settings.GlobalSettings;
        var mouse = SelectedObject.TranslatedMousePositionByViewport;
        var random = ClassicUO.Utility.RandomHelper.Save();
        Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out _);
            var mobile = world.GetOrCreateMobile(0x123456);
            world.Writer.SetMobileBody(mobile, body, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            world.Writer.Equip(0x40001234, 42, Layer.Shirt, mobile.Serial, 0, out _, out _);
            mobile.RealScreenPosition = Point.Zero; mobile.FrameInfo = new Rectangle(0, 100, 200, 200);
            Assert.True(world.Ecs.Mirror.TryGetEntity(mobile.Serial, out var entity));
            world.Ecs.Animation.Update(world, mobile, entity);
            var state = Records.GetCold<AnimationState>(entity); var equipment = Records.GetCold<EquipmentSlots>(entity);
            Assert.Equal(4, state.Group); Assert.Equal(1, equipment.Count);
            Assert.Equal(!authored || enabled ? 37 : 255, equipment.Slots[0].Group);
            PickFrames(seam, true, 496, 37);
            if (!authored)
            {
                var cache = (SpriteInfo[][][][])seam.Game.UO.Animations.GetType().GetField("_cache", fields).GetValue(seam.Game.UO.Animations);
                cache[666] = cache[400];
            }
            SelectedObject.TranslatedMousePositionByViewport = new Point(23, 10);
            Assert.Equal(authored && enabled, mobile.CheckMouseSelection());
        }
        finally { Settings.GlobalSettings = saved; SelectedObject.TranslatedMousePositionByViewport = mouse; ClassicUO.Utility.RandomHelper.Restore(random); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void VisualRemapPrefetchPreservesCanonicalRandomState(bool canonicalAnimal)
    {
        using var seam = new GameSeam();
        using var fixturePack = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        using var pack = PackAssets.OpenForTests(fixturePack.Root);
        ushort original = canonicalAnimal ? (ushort)200 : (ushort)400;
        ushort drawn = canonicalAnimal ? (ushort)400 : (ushort)200;
        var poses = new RenderPoses(new[] { new RenderPoseRecord(original, PoseKind.Live, null, null, null, 0, null,
            new(PoseVisualFields.GhostTarget, 0, GhostTarget: drawn)) }, RenderProfiles.Empty);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", fields).SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses));
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", fields).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        fixture.PackBodies[200].Flags = (uint)AnimationFlags.CalculateOffsetLowGroupExtended;
        for (int i = 0; i < fixture.PackDirs.Length; i++) fixture.PackDirs[i].FrameCount = 0;
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        seam.Game.UO.Animations.GetType().GetField("_cache", fields).SetValue(seam.Game.UO.Animations, new SpriteInfo[1024][][][]);
        var saved = Settings.GlobalSettings; var random = ClassicUO.Utility.RandomHelper.Save();
        Settings.GlobalSettings = new Settings();
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out var mobile);
            world.Writer.SetMobileBody(mobile, original, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            world.Writer.AnimateMobile(mobile, 6, fromServer: true);
            var method = typeof(LookPrefetch).GetMethod("PrefetchMobile", BindingFlags.Static | BindingFlags.NonPublic, new[] { typeof(Mobile) });
            var before = ClassicUO.Utility.RandomHelper.Save();
            method.Invoke(null, new object[] { mobile });
            var expected = ClassicUO.Utility.RandomHelper.Save();
            ClassicUO.Utility.RandomHelper.Restore(before);
            Settings.GlobalSettings.RenderMetadata = true;
            uint rolls = AnimationGroupRules.RandomRolls;
            method.Invoke(null, new object[] { mobile });
            Assert.Equal(expected, ClassicUO.Utility.RandomHelper.Save());
            Assert.NotEqual(rolls, AnimationGroupRules.RandomRolls);
        }
        finally { Settings.GlobalSettings = saved; ClassicUO.Utility.RandomHelper.Restore(random); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void VisualHumanMountAdmissionPreservesCanonicalRandomState(bool canonicalHuman)
    {
        using var seam = new GameSeam();
        using var fixturePack = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        using var pack = PackAssets.OpenForTests(fixturePack.Root);
        ushort body = canonicalHuman ? (ushort)400 : (ushort)999;
        var poses = new RenderPoses(new[] { new RenderPoseRecord(body, PoseKind.Live, null, null, null, 0, null,
            new(PoseVisualFields.VisualBodyKind, 0, VisualBodyKind: canonicalHuman ? VisualBodyKind.Other : VisualBodyKind.Human)) }, RenderProfiles.Empty);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", fields).SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses));
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", fields).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        fixture.PackBodies[999] = fixture.PackBodies[400];
        fixture.PackBodies[200].Flags = (uint)AnimationFlags.CalculateOffsetLowGroupExtended;
        for (int i = 0; i < fixture.PackDirs.Length; i++) fixture.PackDirs[i].FrameCount = 0;
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        fm.TileData.StaticData[42] = new StaticTiles(0,0,0,0,200,0,0,0,"");
        var saved = Settings.GlobalSettings; var random = ClassicUO.Utility.RandomHelper.Save();
        Settings.GlobalSettings = new Settings();
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out var mobile);
            world.Writer.SetMobileBody(mobile, body, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            world.Writer.Equip(0x40001234, 42, Layer.Mount, mobile.Serial, 0, out _, out _);
            world.Writer.AnimateMobile(mobile, 6, fromServer: true);
            Assert.True(world.Ecs.Mirror.TryGetEntity(mobile.Serial, out var entity));
            var before = ClassicUO.Utility.RandomHelper.Save();
            uint canonicalRolls = AnimationGroupRules.RandomRolls;
            world.Ecs.Animation.Update(world, mobile, entity);
            canonicalRolls = AnimationGroupRules.RandomRolls - canonicalRolls;
            var expected = ClassicUO.Utility.RandomHelper.Save();
            ClassicUO.Utility.RandomHelper.Restore(before);
            Settings.GlobalSettings.RenderMetadata = true;
            uint rolls = AnimationGroupRules.RandomRolls;
            world.Ecs.Animation.Update(world, mobile, entity);
            Assert.Equal(expected, ClassicUO.Utility.RandomHelper.Save());
            Assert.Equal(canonicalRolls, AnimationGroupRules.RandomRolls - rolls);
            Assert.False(mobile.FrameCache.SelectValid);
            Assert.True(mobile.IsMounted);
            Assert.Equal(canonicalHuman, mobile.IsHuman);
            foreach (bool enabled in new[] { false, true })
            {
                Settings.GlobalSettings.RenderMetadata = enabled;
                world.Ecs.Animation.Update(world, mobile, entity);
                ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
                {
                    for (int i = 0; i < 1000; i++) world.Ecs.Animation.Update(world, mobile, entity);
                }, operationsPerBatch: 1000);
            }
        }
        finally { Settings.GlobalSettings = saved; ClassicUO.Utility.RandomHelper.Restore(random); }
    }

}
