#if CUO_DEVTOOLS
using System;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Ecs;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Ecs;

public class RenderPoseCheckTests
{
    [Theory]
    [InlineData("BeginLayer")] [InlineData("Record")] [InlineData("EndLayer")]
    public void Hooks_are_conditional_so_nodev_callers_omit_argument_evaluation(string name)
    {
        var type = typeof(MobileSpriteExtract).Assembly.GetType("ClassicUO.Rendering.Diagnostics.RenderPoseCheck");
        var method = type.GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var attribute = method.GetCustomAttributes(typeof(System.Diagnostics.ConditionalAttribute), false);
        Assert.Equal("CUO_DEVTOOLS", Assert.IsType<System.Diagnostics.ConditionalAttribute>(Assert.Single(attribute)).ConditionString);
    }

    [Fact]
    public void Independent_checker_rejects_wrong_mirror_band_anchor_missing_strip_and_fallback()
    {
        var type = typeof(MobileSpriteExtract).Assembly.GetType("ClassicUO.Rendering.Diagnostics.RenderPoseCheck");
        Assert.NotNull(type);
        var method = type.GetMethod("Matches", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        var expected = new[] { new DynamicSprite { X = 100, Y = 200, SrcY = 0, SrcH = 3, Depth = 813.25f, Rank = 7 },
            new DynamicSprite { X = 100, Y = 203, SrcY = 3, SrcH = 2, Depth = 814f, Rank = 7 } };
        bool Match(DynamicSprite[] actual) => (bool)method.Invoke(null, new object[] { expected, actual });
        Assert.True(Match(expected));
        var changed = (DynamicSprite[])expected.Clone(); changed[0].Flags = DynamicSpriteFlags.Flip; Assert.False(Match(changed));
        changed = (DynamicSprite[])expected.Clone(); changed[1].SrcY++; Assert.False(Match(changed));
        changed = (DynamicSprite[])expected.Clone(); changed[0].X++; Assert.False(Match(changed));
        Assert.False(Match(new[] { expected[0] }));
        changed = (DynamicSprite[])expected.Clone(); changed[1].Depth = 815.25f; Assert.False(Match(changed));
    }

    [Fact]
    public void Runtime_oracle_checks_fresh_emission_when_enabled()
    {
        var (anims, tables) = DynamicSpriteTests.AnimFixture(61);
        var entity = DynamicSpriteTests.MobileCase(new WorldMirror(), "plain");
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(3, 7))) }, RenderProfiles.Empty);
        var type = typeof(MobileSpriteExtract).Assembly.GetType("ClassicUO.Rendering.Diagnostics.RenderPoseCheck");
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        long before = (long)type.GetField("_checks", flags).GetValue(null);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true) };
        extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
        long after = (long)type.GetField("_checks", flags).GetValue(null);
        Assert.Equal(0L, (long)type.GetField("_mismatches", flags).GetValue(null));
        Assert.Equal((bool)type.GetField("On", flags).GetValue(null), after > before);
    }
}
#endif
