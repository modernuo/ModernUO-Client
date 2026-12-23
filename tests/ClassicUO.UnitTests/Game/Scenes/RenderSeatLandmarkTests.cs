using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using ClassicUO.Game.Scenes;
using Uo.Render;
using Microsoft.Xna.Framework;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Renderer;
using Uo.Pack;
using Xunit;
using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;

namespace ClassicUO.UnitTests.Game.Scenes;
public class RenderSeatLandmarkTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Seated_body_uses_reviewed_waist_knees_and_feet_in_both_neutral_paths(bool enabled)
    {
        var (anims, tables) = AnimFixture(23);
        var e = MobileCase(new WorldMirror(), "plain");
        ref var state = ref Records.GetCold<AnimationState>(e);
        state.Flags |= AnimStateFlags.Sitting | AnimStateFlags.CharSitting;
        MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false, out uint first, out int count, out _);
        int h = tables.AnimFrames[first + Math.Min(state.Frame, count - 1)].Sprite.OrigH;
        var profile = new RenderProfile(1, landmarks: new[] { new RenderPoint(0, 5), new RenderPoint(0, 12), new RenderPoint(0, h - 1) });
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.Body, PoseKind.Seated, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.LandmarkProfile, 0, LandmarkProfile: 1)) }, new RenderProfiles(new[] { profile }));
        var extract = new MobileSpriteExtract(anims);
        extract.Begin(in tables, 0, 0);
        typeof(MobileSpriteExtract).GetProperty("PoseResolverForTests", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(extract,
            new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled));
        extract.Select(e, 600, 400, 812.25f);
        var body = extract.Selected.ToArray().First(s => (int)s.Hue.Y != ShaderHueTranslator.SHADER_SHADOW);
        Assert.Equal(enabled ? 5f / h : .35f, body.SitMod.X);
        Assert.Equal(enabled ? 12f / h : .60f, body.SitMod.Y);
        Assert.Equal(enabled ? (h - 1f) / h : .94f, body.SitMod.Z);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Held_light_is_an_absolute_pose_point_instead_of_a_second_facing_correction(bool enabled)
    {
        var (anims, tables) = AnimFixture(23);
        var e = MobileCase(new WorldMirror(), "plain");
        ref var state = ref Records.GetCold<AnimationState>(e);
        ref var eq = ref Records.GetCold<EquipmentSlots>(e);
        eq.Count = 1;
        eq.Slots[0] = new EquipSlot { Item = 0x40000010, DrawBody = 0x01F0, Layer = 1, Group = 0xFF, Bits = EquipSlotBits.Light };
        var poses = new RenderPoses(new[] { new RenderPoseRecord(0x01F0, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Light, 0, Light: new RenderPoint(3, 8))) }, RenderProfiles.Empty);
        var extract = new MobileSpriteExtract(anims);
        extract.Begin(in tables, 0, 0);
        typeof(MobileSpriteExtract).GetProperty("PoseResolverForTests", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(extract,
            new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled));
        extract.Select(e, 600, 400, 812.25f);
        var worn = extract.Selected.ToArray().First(s => s.Body == 0x01F0);
        Assert.Single(extract.Lights.ToArray());
        var light = extract.Lights[0];
        Assert.Equal(enabled ? worn.X + 3 : worn.X, light.X);
        Assert.Equal(enabled ? worn.Y - worn.SrcY + 8 : worn.Y - worn.SrcY, light.Y);
        Assert.Equal(enabled, (bool?)typeof(MobileSpriteExtract.LightRequest).GetField("Authored")?.GetValue(light) ?? false);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Authored_chair_facing_and_offsets_are_visual_only(bool enabled)
    {
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.Chair, Chair = new ChairVisual(0, -1, 4, -1, 7, 11, true) };
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), new[] {
            new RenderStaticRecord(0xFFFA, RenderContext.World, facts) }, Array.Empty<RenderSeasonRecord>()), enabled);
        var method = typeof(ChairTable).GetMethod("TryGet", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        object[] args = { (ushort)0xFFFA, resolver, default(ClassicUO.Assets.AnimationsLoader.SittingInfoData) };
        Assert.Equal(enabled, (bool)method.Invoke(null, args));
        if (enabled)
        {
            var chair = (ClassicUO.Assets.AnimationsLoader.SittingInfoData)args[2];
            Assert.Equal(7, chair.OffsetY); Assert.Equal(11, chair.MirrorOffsetY); Assert.True(chair.DrawBack);
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Body_light_point_serves_a_held_emitter_without_an_animation_layer(bool enabled)
    {
        var (anims, tables) = AnimFixture(23);
        var entity = MobileCase(new WorldMirror(), "plain");
        var state = Records.GetCold<AnimationState>(entity);
        ref var eq = ref Records.GetCold<EquipmentSlots>(entity);
        eq.LightCount = 1; eq.LightItems[0] = 0x40000010;
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.Body, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Light, 0, Light: new(3, 8))) }, RenderProfiles.Empty);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled) };
        extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
        var body = extract.Selected.ToArray().First(s => (int)s.Hue.Y != ShaderHueTranslator.SHADER_SHADOW);
        var light = Assert.Single(extract.Lights.ToArray());
        Assert.Equal(enabled ? body.X + 3 : 622, light.X);
        Assert.Equal(enabled ? body.Y - body.SrcY + 8 : 419, light.Y);
        Assert.Equal(enabled, light.Authored);
    }

    private sealed class PendingPages : IDynamicPageResidency
    {
        public bool Missing;
        public bool Resident(in SpriteInstance instance) => !Missing;
        public void Request(in SpriteInstance instance) { }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Light_only_look_cannot_be_held_across_switch_off(bool legacy)
    {
        var (anims, tables) = AnimFixture(47);
        var entity = MobileCase(new WorldMirror(), "plain");
        Records.GetCold<EquipmentSlots>(entity).LightCount = 1;
        Records.GetCold<EquipmentSlots>(entity).LightItems[0] = 0x40000010;
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Light, 0, Light: new(3, 8))) }, RenderProfiles.Empty);
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), poses);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(metadata, true) };
        var pages = new PendingPages(); extract.PageResidency = pages;
        var cache = new MobileFrameCache { SelectGen = 1 };
        var atlas = new FakeAtlas(anims, Array.Empty<SpriteEntry>());
        var draw = typeof(ClassicUO.UnitTests.Ecs.DynamicSpriteTests).GetMethod("DrawLegacyCalls", BindingFlags.Static | BindingFlags.NonPublic);
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            int Draw()
            {
                if (legacy) return ((List<LegacyDraw>)draw.Invoke(null, new object[] { extract, atlas, entity, 600, 400, 812.25f, cache })).Count;
                extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache); return extract.Instances.Length;
            }
            Assert.True(Draw() > 0);
            extract.PoseResolverForTests = new RenderFactResolver(metadata, false);
            Records.GetCold<AnimationState>(entity).Dir = 0; Records.GetCold<AnimationState>(entity).Facing = 3;
            cache.SelectGen++; pages.Missing = true; atlas.PendingBody = 400;
            Draw();
            Assert.False(legacy ? cache.LegacyValid : cache.EmitPoseAuthored);
            Assert.All(extract.Lights.ToArray(), light => Assert.False(light.Authored));
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Fact]
    public void Presented_contact_uses_held_pose_and_suppresses_a_blank_first_sight()
    {
        var (anims, tables) = AnimFixture(47);
        var entity = MobileCase(new WorldMirror(), "plain");
        var poses = new RenderPoses(new[] {
            new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null, new PoseVisualFacts(PoseVisualFields.Contact, 0, Contact: new(3, 8))),
            new RenderPoseRecord(400, PoseKind.Live, Records.GetCold<AnimationState>(entity).Group, 3, null, 0, null, new PoseVisualFacts(PoseVisualFields.Contact, 0, Contact: new(30, 80))) }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = resolver };
        var pages = new PendingPages(); extract.PageResidency = pages;
        var cache = new MobileFrameCache { SelectGen = 1 };
        var method = typeof(MobilePose).GetMethod("TryPresentedAnchor", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            object[] Read() => new object[] { cache, resolver, Records.GetCold<MobileRenderState>(entity), PoseVisualFields.Contact, default(RenderPoint) };
            extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache);
            var first = Read(); Assert.True((bool)method.Invoke(null, first));
            Records.GetCold<AnimationState>(entity).Dir = 0; Records.GetCold<AnimationState>(entity).Facing = 3;
            cache.SelectGen++; pages.Missing = true;
            extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache);
            var held = Read(); Assert.True((bool)method.Invoke(null, held)); Assert.Equal(first[4], held[4]);
            cache = new MobileFrameCache { SelectGen = 1 };
            extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache);
            var blank = Read(); Assert.False((bool)method.Invoke(null, blank));
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

#if CUO_DEVTOOLS
    [Fact]
    public void Pose_checker_accepts_equipment_inheriting_body_landmarks()
    {
        var (anims, tables) = AnimFixture(23);
        var entity = MobileCase(new WorldMirror(), "equipped");
        ref var state = ref Records.GetCold<AnimationState>(entity);
        state.Flags |= AnimStateFlags.Sitting | AnimStateFlags.CharSitting;
        var profile = new RenderProfile(1, landmarks: new[] { new RenderPoint(0, 5), new RenderPoint(0, 12), new RenderPoint(0, 35) });
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), new RenderPoses(new[] {
            new RenderPoseRecord(state.Body, PoseKind.Seated, null, null, null, 0, null, new PoseVisualFacts(PoseVisualFields.LandmarkProfile, 0, LandmarkProfile: 1)) }, new RenderProfiles(new[] { profile }))), true);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = resolver };
        extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
        var records = extract.Selected.ToArray().Where(r => (int)r.Hue.Y != ShaderHueTranslator.SHADER_SHADOW).ToArray();
        Assert.True(records.Length > 1);
        var type = typeof(ClassicUO.Rendering.Diagnostics.RenderPoseCheck);
        var names = new[] { "_actual", "_active", "_count", "_expected", "_bad", "_mismatches" };
        var saved = names.Select(n => type.GetField(n, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)).ToArray();
        void Set(string n, object value) => type.GetField(n, BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, value);
        try
        {
            foreach (var r in records)
            {
                Set("_actual", new[] { r }); Set("_active", true); Set("_count", 1); Set("_expected", 0); Set("_bad", false);
                var frame = tables.AnimFrames[r.Id];
                bool equip = (r.Flags & DynamicSpriteFlags.Equip) != 0;
                ClassicUO.Rendering.Diagnostics.RenderPoseCheck.EndLayer(anims, in resolver, r.Body, r.Group, r.Dir, r.Frame, equip, false,
                    r.X + (r.Flipped ? frame.Sprite.OrigW - frame.CenterX : frame.CenterX), r.Y + frame.Sprite.OrigH + frame.CenterY,
                    r.Flipped, 812.25f, 0, true, state.Facing, PoseKind.Seated, 0, false, false, false, null);
                Assert.False((bool)type.GetField("_bad", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
            }
        }
        finally { for (int j = 0; j < names.Length; j++) Set(names[j], saved[j]); }
    }
#endif

    [Theory]
    [InlineData(false, false, true)] [InlineData(false, true, true)]
    [InlineData(true, false, true)] [InlineData(true, true, true)]
    [InlineData(false, true, false)] [InlineData(true, true, false)]
    public void Chair_only_metadata_keeps_shared_draw_pick_records_without_a_pose_family(bool legacy, bool enabled, bool hasRow)
    {
        var (anims, tables) = AnimFixture(31);
        var entity = MobileCase(new WorldMirror(), "plain");
        ref var state = ref Records.GetCold<AnimationState>(entity);
        state.Flags |= AnimStateFlags.Sitting | AnimStateFlags.CharSitting;
        state.Frame = 0;
        var seat = enabled && hasRow ? new ClassicUO.Assets.AnimationsLoader.SittingInfoData(0x0459, 0, 2, 4, 6, 7, 11, false) :
            new ClassicUO.Assets.AnimationsLoader.SittingInfoData(0x0459, 0, -1, 4, -1, 2, 2, false);
        byte direction = state.Facing; bool flip = false; int x = 0, y = 0;
        anims.FixSittingDirection(ref direction, ref flip, ref x, ref y, ref seat);
        state.Dir = direction; state.SitX = (short)x; state.SitY = (short)(y + AnimationRules.SIT_OFFSET_Y);
        if (flip) state.Flags |= AnimStateFlags.Mirror; else state.Flags &= ~AnimStateFlags.Mirror;
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), new[] { new RenderStaticRecord(hasRow ? (ushort)0x0459 : (ushort)0x045A,
            RenderContext.World, new StaticVisualFacts { Fields = StaticVisualFields.Chair, Chair = new(0, 2, 4, 6, 7, 11, false) }) }, Array.Empty<RenderSeasonRecord>());
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(metadata, enabled) };
        var cache = new MobileFrameCache { SelectGen = 1 };
        typeof(MobileFrameCache).GetField("ChairGraphic", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(cache, 0x0459);
#if CUO_DEVTOOLS
        var checkCount = typeof(ClassicUO.Rendering.Diagnostics.RenderPoseCheck).GetField("_mismatches", BindingFlags.Static | BindingFlags.NonPublic);
        long beforeChecks = (long)checkCount.GetValue(null);
#endif
        if (legacy)
        {
            var atlas = new FakeAtlas(anims, Array.Empty<SpriteEntry>());
            var draw = typeof(ClassicUO.UnitTests.Ecs.DynamicSpriteTests).GetMethod("DrawLegacyCalls", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotEmpty((List<LegacyDraw>)draw.Invoke(null, new object[] { extract, atlas, entity, 600, 400, 812.25f, cache }));
        }
        else { extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache); Assert.False(extract.Instances.IsEmpty); }
#if CUO_DEVTOOLS
        Assert.Equal(beforeChecks, (long)checkCount.GetValue(null));
#endif
        Assert.Equal(hasRow, cache.PosePickValid);
        Assert.Equal(enabled && hasRow, cache.PosePickAuthored);
        if (hasRow)
        {
            Assert.True(cache.PosePickCount > 0);
            var body = cache.PosePickRecords[0]; var frame = tables.AnimFrames[body.Id];
            Assert.Equal(22 + state.SitX - (flip ? frame.Sprite.OrigW - frame.CenterX : frame.CenterX), body.X);
            Assert.Equal(19 + state.SitY - frame.Sprite.OrigH - frame.CenterY, body.Y);
            Assert.Equal(enabled, (body.Flags & DynamicSpriteFlags.AuthoredSeat) != 0);
        }
        if (!legacy) ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() => {
            extract.Begin(in tables, 0, 0); extract.Emit(entity, 600, 400, 812.25f, cache);
        });
    }

    [Fact]
    public void Forced_chair_facing_uses_the_drawn_direction_for_contact_and_held_light()
    {
        var (anims, tables) = AnimFixture(31);
        var entity = MobileCase(new WorldMirror(), "plain");
        ref var state = ref Records.GetCold<AnimationState>(entity);
        state.Flags |= AnimStateFlags.Sitting | AnimStateFlags.CharSitting;
        state.Frame = 0; state.Facing = 2;
        var seat = new ClassicUO.Assets.AnimationsLoader.SittingInfoData(0x0459, 0, 4, 4, 6, 7, 11, false);
        byte direction = state.Facing; bool flip = false; int x = 0, y = 0;
        anims.FixSittingDirection(ref direction, ref flip, ref x, ref y, ref seat);
        state.Dir = direction; state.SitX = (short)x; state.SitY = (short)(y + AnimationRules.SIT_OFFSET_Y);
        if (flip) state.Flags |= AnimStateFlags.Mirror; else state.Flags &= ~AnimStateFlags.Mirror;
        Assert.Equal((byte)1, state.Dir); Assert.False(flip);
        var poses = new RenderPoses(new[] {
            new RenderPoseRecord(state.Body, PoseKind.Seated, state.Group, 2, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Contact | PoseVisualFields.Light, 0, Contact: new(30, 80), Light: new(30, 80))),
            new RenderPoseRecord(state.Body, PoseKind.Seated, state.Group, 4, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Contact | PoseVisualFields.Light, 0, Contact: new(3, 8), Light: new(3, 8))) }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        Records.GetCold<EquipmentSlots>(entity).LightCount = 1;
        Records.GetCold<EquipmentSlots>(entity).LightItems[0] = 0x40000010;
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = resolver };
        extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
        var body = extract.Selected[0]; var light = Assert.Single(extract.Lights.ToArray());
        Assert.Equal(body.X + 11, light.X); Assert.Equal(body.Y + 8, light.Y);
        var render = Records.GetCold<MobileRenderState>(entity);
        Assert.True(MobilePose.TryAnchor(anims, in resolver, in state, in render, PoseVisualFields.Contact, out var contact));
        Assert.Equal(new RenderPoint(body.X + 11 - 622, body.Y + 8 - 422), contact);
        Assert.Equal((byte)2, state.Facing);
    }
}
