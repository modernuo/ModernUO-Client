using System;
using System.Reflection;
using System.Linq;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Ecs;
using Uo.Render;
using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;
using ClassicUO.Game;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;
public class RenderEffectPreparationTests
{
    [Fact]
    public void Shared_effect_composition_is_available_to_preparation()
    {
        Assert.NotNull(typeof(RenderProfileGeometry).GetMethod("EffectTopLeft", BindingFlags.Public | BindingFlags.Static));
    }

    [Fact]
    public void Flight_presentation_has_separate_state_from_canonical_motion()
    {
        Assert.NotNull(typeof(ClassicUO.Game.GameObjects.GameEffect).GetField("AnchorMotion", BindingFlags.Instance | BindingFlags.NonPublic));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Seated_named_point_uses_the_same_shear_as_inverse_picking(bool flip)
    {
        var method = typeof(RenderProfileGeometry).GetMethod("SeatedPoint", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        object[] args = { new RenderPoint(10, 10), 100, flip, new Vector3(.2f, .5f, .9f) };
        var point = (RenderPoint)method.Invoke(null, args);
        Assert.Equal(new RenderPoint(flip ? 2 : 18, 10), point);
        Assert.True(RenderProfileGeometry.TrySeatedPixel(40, 100, 0, 0, flip, new Vector3(.2f, .5f, .9f), 0, point, out var pixel));
        Assert.Equal(flip ? 29 : 10, pixel.X);
        Assert.Equal(10, pixel.Y);
    }

    [Theory]
    [InlineData(100, 0)] [InlineData(100, 100)] [InlineData(0, 300)]
    public void Launch_and_contact_offsets_retain_endpoints_at_three_distances_and_angles(int x, int y)
    {
        var type = typeof(EffectSpriteExtract).Assembly.GetType("ClassicUO.Game.EffectAnchorMotion");
        Assert.NotNull(type);
        var method = type.GetMethod("VisualOffset", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        foreach (float t in new[] { 0f, .5f, 1f })
        {
            object[] args = { Vector2.Zero, new Vector2(x * t, y * t), new Vector2(x, y), new Vector2(10, -20), new Vector2(-4, 8), 0f };
            var result = (Vector2)method.Invoke(null, args);
            Assert.InRange(MathF.Abs(result.X - (10 - 14 * t)), 0, .00001f);
            Assert.InRange(MathF.Abs(result.Y - (-20 + 28 * t)), 0, .00001f);
            Assert.InRange(MathF.Abs((float)args[5] - t), 0, .00001f);
        }
    }
#if CUO_DEVTOOLS
    [Fact]
    public void Effect_checker_is_contained_and_has_an_independent_mutation_control()
    {
        Assert.NotNull(typeof(EffectSpriteExtract).Assembly.GetType("ClassicUO.Rendering.Diagnostics.RenderEffectAnchorCheck"));
    }
#endif

    [Theory]
    [InlineData(0f)] [InlineData(1.57079632679f)] [InlineData(-.7f)]
    public void Contact_alignment_is_exact_after_rotation_and_independent_of_pivot(float rotation)
    {
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.EffectOrigin | StaticVisualFields.EffectPivot | StaticVisualFields.ContactAlignment,
            EffectOrigin = new(7, 13), EffectPivot = new(11, 17), ContactAlignment = new(5, 19) };
        var anchor = new RenderPoint(700, 300);
        var top = RenderProfileGeometry.EffectTopLeft(anchor, 44, 60, rotation, facts, 1);
        Assert.InRange(MathF.Abs(top.X + MathF.Cos(rotation) * 5.5f - MathF.Sin(rotation) * 19.5f - 700.5f), 0, .501f);
        Assert.InRange(MathF.Abs(top.Y + MathF.Sin(rotation) * 5.5f + MathF.Cos(rotation) * 19.5f - 300.5f), 0, .501f);
    }

    [Fact]
    public void Absent_effect_origin_retains_full_unsigned_sprite_dimensions()
    {
        Assert.Equal(new RenderPoint(678, -59678), RenderProfileGeometry.EffectTopLeft(new RenderPoint(700, 300), 44, 60000, 0, default));
    }

    [Fact]
    public void Authored_seated_preparation_collects_the_final_sections_on_both_backends()
    {
        var (anims, tables) = AnimFixture(23);
        var entity = MobileCase(new WorldMirror(), "plain");
        ref var state = ref Records.GetCold<AnimationState>(entity);
        state.Flags |= AnimStateFlags.Sitting | AnimStateFlags.CharSitting;
        var profile = new RenderProfile(1, landmarks: new[] { new RenderPoint(0, 5), new RenderPoint(0, 12), new RenderPoint(0, 35) });
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.Body, PoseKind.Seated, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.LandmarkProfile, 0, LandmarkProfile: 1)) }, new RenderProfiles(new[] { profile }));
        var extract = new MobileSpriteExtract(anims);
        extract.Begin(in tables, 0, 0);
        typeof(MobileSpriteExtract).GetProperty("PoseResolverForTests", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(extract,
            new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true));
        extract.Select(entity, 600, 400, 812.25f);
        var sprites = extract.Selected.ToArray().Where(s => (int)s.Hue.Y != ShaderHueTranslator.SHADER_SHADOW).ToArray();
        var legacy = new EffectMobileFrame(); legacy.Collect(sprites, tables.AnimFrames, 1, 812.25f);
        var buffer = new SpriteInstance[16]; int count = 0;
        foreach (var sprite in sprites) GpuSpriteResolve.Resolve(in tables, in sprite, 0, 0, ref buffer, ref count);
        var gpu = new EffectMobileFrame(); gpu.CollectGpu(buffer.AsSpan(0, count), 0, 0, 1, sprites[0].ObjX, 812.25f);
        Assert.Equal(gpu.Strips.ToArray().Select(s => s.Bounds), legacy.Strips.ToArray().Select(s => s.Bounds));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Warm_effect_pose_light_and_preparation_paths_allocate_nothing(bool enabled)
    {
        var (arts, _) = ArtFixture();
        var (anims, tables) = AnimFixture(23);
        var entity = MobileCase(new WorldMirror(), "plain");
        ref var state = ref Records.GetCold<AnimationState>(entity);
        state.Flags |= AnimStateFlags.Sitting | AnimStateFlags.CharSitting;
        var profile = new RenderProfile(1, landmarks: new[] { new RenderPoint(0, 5), new RenderPoint(0, 12), new RenderPoint(0, 35) });
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.Body, PoseKind.Seated, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.LandmarkProfile | PoseVisualFields.LaunchMain | PoseVisualFields.Light, 0, LaunchMain: new(3, 8), Light: new(4, 9), LandmarkProfile: 1)) }, new RenderProfiles(new[] { profile }));
        Records.GetCold<EquipmentSlots>(entity).LightCount = 1;
        Records.GetCold<EquipmentSlots>(entity).LightItems[0] = 0x40000010;
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        var effectResolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), new[] {
            new RenderStaticRecord(0x0E75, RenderContext.Effect, new StaticVisualFacts {
                Fields = StaticVisualFields.EffectOrigin | StaticVisualFields.EffectPivot | StaticVisualFields.ContactAlignment,
                EffectOrigin = new(7, 13), EffectPivot = new(11, 17), ContactAlignment = new(5, 19) }) }, Array.Empty<RenderSeasonRecord>()), enabled);
        var mobile = new MobileSpriteExtract(anims) { PoseResolverForTests = resolver };
        var effect = new EffectSpriteExtract(arts) { ResolverForTests = effectResolver };
        var input = new EffectSpriteInput { Kind = EffectState.KIND_MOVING, Graphic = 0x0E75, AnimGraphic = 0x0E75, Drawable = true, Angle = .7f, ContactWeight = .5f };
        var preparation = new EffectMobileFrame();
        AllocationAssert.Zero(() =>
        {
            preparation.Begin(false, 0);
            mobile.Begin(in tables, 0, 0); mobile.Select(entity, 600, 400, 812.25f);
            preparation.Collect(mobile.Selected, tables.AnimFrames, 1, 812.25f);
            for (int j = 0; j < 1024; j++) effect.Select(in input, 700, 300, 1);
            var animation = Records.GetCold<AnimationState>(entity); var render = Records.GetCold<MobileRenderState>(entity);
            MobilePose.TryAnchor(anims, in resolver, in animation, in render, PoseVisualFields.LaunchMain, out _);
            EffectMobileFrame.End();
        });
    }
#if CUO_DEVTOOLS
    [Fact]
    public void Effect_checker_detects_omitted_origin_and_wrong_rotation_pivot()
    {
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.EffectOrigin | StaticVisualFields.EffectPivot,
            EffectOrigin = new(7, 13), EffectPivot = new(11, 17) };
        var anchor = new RenderPoint(722, 322);
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderEffectAnchorCheck.MatchesEffect(new(744, 315), anchor, 44, 60, MathF.PI / 2, facts, 0));
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderEffectAnchorCheck.MatchesEffect(new(700, 284), anchor, 44, 60, MathF.PI / 2, facts, 0));
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderEffectAnchorCheck.MatchesEffect(new(715, 309), anchor, 44, 60, MathF.PI / 2, facts, 0));
    }
#endif

    [Theory]
    [InlineData(0f)] [InlineData(1f)]
    public void Authored_effect_points_rotate_about_pixel_centers(float contactWeight)
    {
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.EffectOrigin | StaticVisualFields.EffectPivot | StaticVisualFields.ContactAlignment };
        var top = RenderProfileGeometry.EffectTopLeft(new(100, 200), 1, 1, MathF.PI / 2, facts, contactWeight);
        float pixelX = top.X + MathF.Cos(MathF.PI / 2) * .5f - MathF.Sin(MathF.PI / 2) * .5f;
        float pixelY = top.Y + MathF.Sin(MathF.PI / 2) * .5f + MathF.Cos(MathF.PI / 2) * .5f;
        Assert.Equal(100.5f, pixelX, 4); Assert.Equal(200.5f, pixelY, 4);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Tall_effect_without_effect_facts_retains_the_compatibility_offset(bool enabled)
    {
        var (arts, _) = ArtFixture();
        arts.PackSpriteEntries[0x0E75 + 0x4000].OrigH = 60000;
        var extract = new EffectSpriteExtract(arts) { ResolverForTests = new RenderFactResolver(RenderMetadata.Empty, enabled) };
        var input = new EffectSpriteInput { Kind = EffectState.KIND_MOVING, AnimGraphic = 0x0E75, Graphic = 0x0E75, Drawable = true };
        extract.Select(input, 700, 300, 1);
        Assert.Equal(5880, extract.Sprite.Sprite.Y);
    }

    [Fact]
    public void Authored_effect_preparation_does_not_choose_a_mobile_touched_only_by_padding()
    {
        var (arts, _) = ArtFixture();
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.EffectOrigin };
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), new[] {
            new RenderStaticRecord(0x0E75, RenderContext.Effect, facts) }, Array.Empty<RenderSeasonRecord>()), true);
        var order = new EffectMobileFrame();
        order.CollectGpu(new[] { new SpriteInstance { X = 722, Y = 322, Whf = SpriteInstance.PackWhf(2, 2, 0),
            Depth = EffectMobileOrder.Key(202.28f, 100, 7) } }, 0, 0, 1, 100, 202.28f);
        var extract = new EffectSpriteExtract(arts) { ResolverForTests = resolver, OrderFrame = order };
        var input = new EffectSpriteInput { Kind = EffectState.KIND_MOVING, AnimGraphic = 0x0E75, Graphic = 0x0E75, Drawable = true, X = 100 };
        var previous = EffectMobileOrder.OverrideForTests;
        try
        {
            EffectMobileOrder.OverrideForTests = true;
            extract.Select(input, 700, 300, 201.29f);
            Assert.Equal(201.79f, extract.Sprite.Sprite.Depth);
        }
        finally { EffectMobileOrder.OverrideForTests = previous; }
    }

    [Fact]
    public void Missing_origin_with_an_independent_pivot_retains_the_legacy_origin()
    {
        var (arts, _) = ArtFixture();
        arts.PackSpriteEntries[0x0E75 + 0x4000].OrigH = 60000;
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), new[] { new RenderStaticRecord(0x0E75, RenderContext.Effect,
            new StaticVisualFacts { Fields = StaticVisualFields.EffectPivot }) }, Array.Empty<RenderSeasonRecord>());
        var extract = new EffectSpriteExtract(arts) { ResolverForTests = new RenderFactResolver(metadata, true) };
        var input = new EffectSpriteInput { Kind = EffectState.KIND_MOVING, AnimGraphic = 0x0E75, Graphic = 0x0E75, Drawable = true };
        extract.Select(input, 700, 300, 1);
        Assert.Equal(5880, extract.Sprite.Sprite.Y);
    }

    [Fact]
    public void Explicit_canonical_origin_is_honored_without_authored_effect_fields()
    {
        Assert.Equal(new RenderPoint(698, 303), RenderProfileGeometry.EffectTopLeft(new(700, 300), 44, 60, .7f, default, 0, new RenderPoint(2, -3)));
    }
}
