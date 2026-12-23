using ClassicUO.Renderer;
using System;
using System.Linq;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;

namespace ClassicUO.UnitTests.Ecs;

public class RenderPoseParityTests
{
    private const ushort HUMAN = 400, ROBE = 0x01F0;
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reviewed_pose_replaces_the_complete_slice_list_only_when_enabled(bool enabled)
    {
        var (anims, tables) = AnimFixture(19);
        var world = new WorldMirror();
        var e = MobileCase(world, "plain");
        ref var state = ref Records.GetCold<AnimationState>(e);
        MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false, out uint first, out int count, out _);
        var frame = tables.AnimFrames[first + Math.Min(state.Frame, count - 1)];
        int w = frame.Sprite.OrigW, h = frame.Sprite.OrigH;
        var profile = new RenderProfile(1, new[] { new RenderSlice(0, 0, w / 2, h, -25, 0), new RenderSlice(w / 2, 0, w, h, 175, 0) });
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.Body, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.SliceProfile, 0, SliceProfile: 1)) }, new RenderProfiles(new[] { profile }));
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled);
        var extract = new MobileSpriteExtract(anims);
        extract.Begin(in tables, 0, 0);
        // Optional injection keeps this a behavioral RED against the pre-T06 extractor.
        typeof(MobileSpriteExtract).GetProperty("PoseResolverForTests", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(extract, resolver);
        extract.Select(e, 600, 400, 812.25f);
        var body = extract.Selected.ToArray().Where(s => (int)s.Hue.Y != ShaderHueTranslator.SHADER_SHADOW).ToArray();
        Assert.NotEmpty(body);
        if (enabled) Assert.Equal(new[] { 813f, 815f }, body.Select(s => s.Depth).ToArray());
        else Assert.All(body, s => Assert.True(s.Depth == 813.25f || s.Depth == 815.25f));
    }
}
