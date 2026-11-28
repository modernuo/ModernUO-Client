#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.Reflection;
using ClassicUO.Renderer;
using ClassicUO.Rendering.Diagnostics;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class RenderShadowCheckTests
{
    [Fact]
    public void ReferenceRejectsPivotMirrorAndPolicyMutationsAndHooksAreConditional()
    {
        var frame = new AnimFrameEntry { Sprite = new SpriteEntry { OrigW = 9, OrigH = 11 } };
        var facts = new PoseVisualFacts(PoseVisualFields.ShadowOrigin, 0, ShadowOrigin: new(2, 4), Mirrored: PoseVisualFields.ShadowOrigin);
        var anchor = new RenderPoint(100, 200);
        var actual = RenderProfileGeometry.ShadowTopLeft(in frame, anchor, false, in facts);
        Assert.True(RenderShadowFactsCheck.MatchesPose(in frame, anchor, false, in facts, actual));
        Assert.False(RenderShadowFactsCheck.MatchesPose(in frame, anchor, false, in facts, new(actual.X + 1, actual.Y)));
        Assert.False(RenderShadowFactsCheck.MatchesPose(in frame, anchor, false, facts with { Mirrored = 0 }, actual));
        Assert.True(RenderShadowFactsCheck.MatchesCaster(StaticShadowCaster.Never, true, false));
        Assert.False(RenderShadowFactsCheck.MatchesCaster(StaticShadowCaster.Never, true, true));
        foreach (string name in new[] { "Pose", "StaticCaster", "StaticOrigin" })
            Assert.Equal("CUO_DEVTOOLS", typeof(RenderShadowFactsCheck).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetCustomAttribute<ConditionalAttribute>()!.ConditionString);
    }
}
#endif
