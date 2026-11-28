using System;
using System.Linq;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;

namespace ClassicUO.UnitTests.Ecs;

public class RenderPoseIntegrationTests
{
    private const ushort HUMAN = 400, ROBE = 0x01F0;
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Body_reach_tracks_authored_ground_with_the_switch(bool enabled)
    {
        var (anims, _) = AnimFixture(27);
        var poses = new RenderPoses(new[] { new RenderPoseRecord(HUMAN, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(1000, 500))) }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        var reach = BodyReach.Compute(anims, HUMAN, resolver);
        Assert.Equal(enabled, reach.Side >= 900);
        Assert.Equal(enabled, reach.Up >= 400);
    }

    [Fact]
    public void Picking_uses_pixel_centers_and_the_same_rectangular_crop()
    {
        var type = typeof(MobileSpriteExtract).Assembly.GetType("ClassicUO.Game.RenderPosePicking");
        Assert.NotNull(type);
        var method = type.GetMethod("SourcePoint", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        var sprite = new DynamicSprite { X = 100, Y = 202, SrcY = 2, SrcH = 3, Flags = DynamicSpriteFlags.Flip };
        var point = (RenderPoint)method.Invoke(null, new object[] { sprite, 5, 100, 202 });
        Assert.Equal(new RenderPoint(4, 2), point);
    }

    [Fact]
    public void Emit_cache_identity_includes_the_pose_owner_and_enabled_state()
    {
        var (anims, tables) = AnimFixture(31);
        var world = new WorldMirror();
        var e = MobileCase(world, "plain");
        var poses = new RenderPoses(new[] { new RenderPoseRecord(HUMAN, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(0, 0))) }, RenderProfiles.Empty);
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), poses);
        var cache = new MobileFrameCache { SelectGen = 1 };
        var extract = new MobileSpriteExtract(anims);
        var property = typeof(MobileSpriteExtract).GetProperty("PoseResolverForTests", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        property?.SetValue(extract, new RenderFactResolver(metadata, false));
        extract.Begin(in tables, 0, 0);
        extract.Emit(e, 600, 400, 812.25f, cache);
        var off = extract.Instances.ToArray();
        property?.SetValue(extract, new RenderFactResolver(metadata, true));
        extract.Begin(in tables, 0, 0);
        extract.Emit(e, 600, 400, 812.25f, cache);
        var on = extract.Instances.ToArray();
        Assert.NotEqual(off[0].X, on[0].X);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Unknown_body_reach_keeps_the_existing_fallback_with_pose_metadata(bool enabled)
    {
        var (anims, _) = AnimFixture(55);
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0)) }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        var reach = BodyReach.Compute(anims, ushort.MaxValue, resolver);
        Assert.Equal(BodyReach.Default.Side, reach.Side);
        Assert.Equal(BodyReach.Default.Up, reach.Up);
    }

    [Fact]
    public void Culling_uses_the_same_canonical_direction_and_mirror_as_drawing()
    {
        var (anims, _) = AnimFixture(57);
        anims.PackDirs[anims.PackBodies[400].FirstDir] = default;
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, 0, 0, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(1000, 500))) }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        var reach = BodyReach.Compute(anims, 400, resolver);
        Assert.True(reach.Side >= 900);
        Assert.True(reach.Up >= 400);
    }
}
