using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Uo.Render;
using Xunit;
using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;

namespace ClassicUO.UnitTests.Ecs;

[Collection("LookPrefetch")]
public class RenderPoseCacheTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Cropped_Legacy_replay_keeps_the_resolved_horizontal_position(bool flip)
    {
        var (anims, _) = AnimFixture(43);
        var entity = MobileCase(new WorldMirror(), "plain");
        ref var state = ref Records.GetCold<AnimationState>(entity);
        if (flip) state.Flags |= AnimStateFlags.Mirror;
        MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false, out uint first, out int count, out _);
        var frame = anims.PackFrames[first + Math.Min(state.Frame, count - 1)];
        int w = frame.Sprite.OrigW, h = frame.Sprite.OrigH;
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.Body, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.SliceProfile, 0, SliceProfile: 1)) }, new RenderProfiles(new[] {
                new RenderProfile(1, new[] { new RenderSlice(0, 0, w / 2, h, 0, 0), new RenderSlice(w / 2, 0, w, h, 75, 0) }) }));
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true) };
        var atlas = new FakeAtlas(anims, Array.Empty<SpriteEntry>());
        var cache = new MobileFrameCache { SelectGen = 1 };
        var draw = typeof(DynamicSpriteTests).GetMethod("DrawLegacyCalls", BindingFlags.Static | BindingFlags.NonPublic);
        List<LegacyDraw> Calls() => (List<LegacyDraw>)draw.Invoke(null, new object[] { extract, atlas, entity, 600, 400, 812.25f, cache });
        var fresh = Calls(); var replay = Calls();
        Assert.Equal(fresh.Count, replay.Count);
        for (int i = 0; i < fresh.Count; i++) Assert.True(fresh[i].Same(replay[i]), $"record {i}: {fresh[i]} vs {replay[i]}");
    }

    private sealed class Residency : IDynamicPageResidency
    {
        public bool Missing;
        public bool Resident(in SpriteInstance instance) => !Missing;
        public void Request(in SpriteInstance instance) { }
    }

    [Fact]
    public void Picking_records_keep_the_drawn_look_during_a_page_hold()
    {
        var (anims, tables) = AnimFixture(47);
        var entity = MobileCase(new WorldMirror(), "plain");
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(0, 0))) }, RenderProfiles.Empty);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true) };
        var pages = new Residency(); extract.PageResidency = pages;
        var cache = new MobileFrameCache { SelectGen = 1 };
        var recordsProperty = typeof(MobileFrameCache).GetProperty("PosePickRecords");
        Assert.NotNull(recordsProperty);
        LookPrefetch.TicksForTests = 1000;
        try
        {
            extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache);
            var before = ((DynamicSprite[])recordsProperty.GetValue(cache)).ToArray();
            Assert.Contains(before, r => r.Body == 400);
            Records.GetCold<AnimationState>(entity).Dir = 3;
            Records.GetCold<AnimationState>(entity).Facing = 3;
            cache.SelectGen++; pages.Missing = true;
            extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache);
            var held = (DynamicSprite[])recordsProperty.GetValue(cache);
            Assert.Equal(before[0].Id, held[0].Id);
            Assert.Equal(before[0].Dir, held[0].Dir);
        }
        finally { LookPrefetch.TicksForTests = null; }
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void Unannotated_mobile_keeps_the_frozen_picker(bool enabled, bool sameBody)
    {
        var (anims, _) = AnimFixture(49);
        var entity = MobileCase(new WorldMirror(), "plain");
        var poses = new RenderPoses(new[] { new RenderPoseRecord(sameBody ? (ushort)400 : (ushort)401, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0)) }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        var method = typeof(MobilePose).GetMethod("HasGeometry", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        Assert.Equal(enabled && sameBody, (bool)method.Invoke(null, new object[] { anims, resolver,
            Records.GetCold<AnimationState>(entity), Records.GetCold<EquipmentSlots>(entity) }));
    }

    [Fact]
    public void Explicit_seat_equal_to_legacy_offset_still_has_transformed_bounds()
    {
        var (anims, tables) = AnimFixture(51);
        var entity = MobileCase(new WorldMirror(), "mounted");
        var state = Records.GetCold<AnimationState>(entity);
        MobileSpriteExtract.TryGetFrames(anims, state.MountBody, state.MountGroup, state.Dir, false, false, out uint mf, out int mc, out _);
        MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false, out uint bf, out int bc, out _);
        int mi = (int)mf + Math.Min(state.Frame, mc - 1), bi = (int)bf + Math.Min(state.Frame, bc - 1);
        tables.AnimFrames[mi] = new AnimFrameEntry { Sprite = new SpriteEntry { OrigW = 5, OrigH = 10, W = 5, H = 10 }, CenterX = 2, CenterY = -1 };
        tables.AnimFrames[bi] = new AnimFrameEntry { Sprite = new SpriteEntry { OrigW = 5, OrigH = 100, W = 5, H = 100 }, CenterX = 2, CenterY = -1 };
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.MountBody, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.RiderSeat, 0, RiderSeat: new RenderPoint(2, 0))) }, RenderProfiles.Empty);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true) };
        extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
        Assert.Equal(new Microsoft.Xna.Framework.Rectangle(2, 111, 5, 111), extract.FrameInfo);
    }

    [Fact]
    public void First_sight_wait_records_an_empty_pick_even_when_only_equipment_is_ready()
    {
        var (anims, _) = AnimFixture(53);
        var entity = MobileCase(new WorldMirror(), "equipped");
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0)) }, RenderProfiles.Empty);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true) };
        var atlas = new FakeAtlas(anims, Array.Empty<SpriteEntry>()) { PendingBody = 400 };
        var cache = new MobileFrameCache { SelectGen = 1 };
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            var draw = typeof(DynamicSpriteTests).GetMethod("DrawLegacyCalls", BindingFlags.Static | BindingFlags.NonPublic);
            var calls = (List<LegacyDraw>)draw.Invoke(null, new object[] { extract, atlas, entity, 600, 400, 812.25f, cache });
            Assert.Empty(calls);
            Assert.True(cache.PosePickValid);
            Assert.Equal(0, cache.PosePickCount);
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Fact]
    public void Unannotated_to_annotated_transition_picks_the_held_drawn_look()
    {
        var (anims, tables) = AnimFixture(59);
        var entity = MobileCase(new WorldMirror(), "plain");
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, 4, 3, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0)) }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = resolver };
        var pages = new Residency(); extract.PageResidency = pages;
        var cache = new MobileFrameCache { SelectGen = 1 };
        LookPrefetch.TicksForTests = 1000;
        try
        {
            extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache);
            Assert.NotEmpty(cache.PosePickRecords);
            byte oldDirection = cache.PosePickRecords[0].Dir;
            var choose = typeof(RenderPosePicking).GetMethod("UseRecordedLook", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(choose);
            Assert.False((bool)choose.Invoke(null, new object[] { cache, resolver, false }));
            Records.GetCold<AnimationState>(entity).Dir = 0;
            Records.GetCold<AnimationState>(entity).Facing = 3;
            cache.SelectGen++; pages.Missing = true;
            extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache);
            Assert.Equal(oldDirection, cache.PosePickRecords[0].Dir);
            Assert.True((bool)choose.Invoke(null, new object[] { cache, resolver, true }));
        }
        finally { LookPrefetch.TicksForTests = null; }
    }

    [Fact]
    public void Invisible_pose_does_not_hold_a_visible_Legacy_look_for_an_unused_atlas_frame()
    {
        var (anims, _) = AnimFixture(63);
        var entity = MobileCase(new WorldMirror(), "plain");
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, 4, 3, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Invisible, 0, Invisible: true)) }, RenderProfiles.Empty);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true) };
        var atlas = new FakeAtlas(anims, Array.Empty<SpriteEntry>());
        var cache = new MobileFrameCache { SelectGen = 1 };
        LookPrefetch.TicksForTests = 1000;
        try
        {
            var draw = typeof(DynamicSpriteTests).GetMethod("DrawLegacyCalls", BindingFlags.Static | BindingFlags.NonPublic);
            List<LegacyDraw> Calls() => (List<LegacyDraw>)draw.Invoke(null, new object[] { extract, atlas, entity, 600, 400, 812.25f, cache });
            Assert.NotEmpty(Calls());
            Records.GetCold<AnimationState>(entity).Dir = 0;
            Records.GetCold<AnimationState>(entity).Facing = 3;
            cache.SelectGen++; atlas.PendingBody = 400;
            Assert.Empty(Calls());
            Assert.Equal(0, cache.PosePickCount);
        }
        finally { LookPrefetch.TicksForTests = null; }
    }
}
