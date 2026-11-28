using System;
using System.Reflection;
using ClassicUO.Game.Data;
using ClassicUO.Renderer;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class RenderShadowGeometryTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void StaticEligibilityUsesDrawnOverridesAndClears(bool enabled)
    {
        var method = typeof(RenderProfileGeometry).GetMethod("CastsClassicShadow");
        Assert.NotNull(method);
        foreach (bool canonical in new[] { false, true })
        foreach (StaticShadowCaster policy in Enum.GetValues<StaticShadowCaster>())
        {
            var r = new RenderFactResolver(new RenderMetadata([], new[] { new RenderStaticRecord(42, RenderContext.World,
                new StaticVisualFacts { Fields = StaticVisualFields.ShadowCaster, ShadowCaster = policy }) }, []), enabled);
            var facts = StaticRenderFacts.Resolve(r, 42, 43, default, default);
            Assert.Equal(enabled && policy != StaticShadowCaster.Default ? policy == StaticShadowCaster.ClassicSilhouette : canonical,
                (bool)method.Invoke(null, new object[] { facts.ShadowCaster, canonical }));
            r = new RenderFactResolver(new RenderMetadata([], new[] {
                new RenderStaticRecord(42, RenderContext.World, new StaticVisualFacts { Fields = StaticVisualFields.ShadowCaster, ShadowCaster = policy }),
                new RenderStaticRecord(43, RenderContext.World, new StaticVisualFacts { ClearFields = StaticVisualFields.ShadowCaster }) }, []), enabled);
            facts = StaticRenderFacts.Resolve(r, 42, 43, default, default);
            Assert.Equal(canonical, (bool)method.Invoke(null, new object[] { facts.ShadowCaster, canonical }));
        }
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void ShadowOriginHasIndependentPixelCenterMirrorAndKeepsTrimOutOfPlacement(bool flip, bool reused)
    {
        var method = typeof(RenderProfileGeometry).GetMethod("ShadowTopLeft");
        Assert.NotNull(method);
        var frame = new AnimFrameEntry { CenterX = 2, CenterY = -3,
            Sprite = new SpriteEntry { OrigW = 9, OrigH = 11, W = 5, H = 7, TrimX = 1, TrimY = 3 } };
        var facts = new PoseVisualFacts(PoseVisualFields.ShadowOrigin | PoseVisualFields.Ground, 0,
            Ground: new(90, 80), ShadowOrigin: new(2, 4), Mirrored: reused ? PoseVisualFields.ShadowOrigin : 0);
        var actual = (RenderPoint)method.Invoke(null, new object[] { frame, new RenderPoint(100, 200), flip, facts });
        Assert.Equal(new RenderPoint(reused ? 94 : 98, 196), actual);
        Assert.Equal(new RenderPoint(10, 120), RenderProfileGeometry.TopLeft(frame, new(100, 200), flip, facts));
    }
    [Fact]
    public void StaticOriginKeepsCanonicalBottomAnchorAndIndependentEffectContext()
    {
        var method = typeof(RenderProfileGeometry).GetMethod("StaticShadowTopLeft");
        Assert.NotNull(method);
        var anchor = new RenderPoint(100, 200);
        Assert.Equal(new RenderPoint(118, 233), (RenderPoint)method.Invoke(null, new object[] { anchor, 9, 11, default(StaticVisualFacts) }));
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.ShadowOrigin | StaticVisualFields.EffectOrigin,
            ShadowOrigin = new(2, 4), EffectOrigin = new(90, 80) };
        Assert.Equal(new RenderPoint(120, 240), (RenderPoint)method.Invoke(null, new object[] { anchor, 9, 11, facts }));
    }

}
