using System;
using System.Linq;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderShadowFactsTests
{
    private static RenderMetadata Metadata(ushort body, PoseVisualFacts facts) => new(Array.Empty<RenderItemRecord>(),
        new RenderPoses(new[] { new RenderPoseRecord(body, PoseKind.Live, null, null, null, 0, null, facts) }, RenderProfiles.Empty));
    private static bool Shadow(DynamicSprite s) => s.Hue.Y == ShaderHueTranslator.SHADER_SHADOW;
    private static PoseVisualFacts Never => new(PoseVisualFields.ShadowCaster, 0) { ShadowCaster = StaticShadowCaster.Never };

    [Theory]
    [InlineData(false, "plain")] [InlineData(true, "plain")]
    [InlineData(false, "mounted")] [InlineData(true, "mounted")]
    public void CasterEligibilityIsPerLayerAndNeverChangesBodyOrGameplay(bool enabled, string name)
    {
        var (anims, tables) = DynamicSpriteTests.AnimFixture(5);
        var entity = DynamicSpriteTests.MobileCase(new WorldMirror(), name);
        var before = Records.GetCold<AnimationState>(entity);
        var extract = new MobileSpriteExtract(anims);
        extract.Begin(in tables, 0, 0);
        extract.PoseResolverForTests = new RenderFactResolver(RenderMetadata.Empty, true);
        extract.Select(entity, 600, 400, 812.25f);
        var baseline = extract.Selected.ToArray();
        extract.PoseResolverForTests = new RenderFactResolver(Metadata(400, Never), enabled);
        extract.Select(entity, 600, 400, 812.25f);
        var actual = extract.Selected.ToArray();
        Assert.Equal(baseline.Where(s => !Shadow(s)), actual.Where(s => !Shadow(s)));
        Assert.Equal(baseline.Count(s => Shadow(s) && (s.Body != 400 || !enabled)), actual.Count(Shadow));
        Assert.Equal(before, Records.GetCold<AnimationState>(entity));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void OriginMovesOnlyWholeSilhouetteAndPreservesPhysicalAnchorDepthAndSource(bool enabled)
    {
        var (anims, tables) = DynamicSpriteTests.AnimFixture(5);
        var e = DynamicSpriteTests.MobileCase(new WorldMirror(), "plain");
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(RenderMetadata.Empty, true) };
        extract.Begin(in tables, 0, 0); extract.Select(e, 600, 400, 812.25f);
        var before = extract.Selected.ToArray();
        var facts = new PoseVisualFacts(PoseVisualFields.ShadowOrigin, 0, ShadowOrigin: new RenderPoint(0, 0));
        extract.PoseResolverForTests = new RenderFactResolver(Metadata(400, facts), enabled);
        extract.Select(e, 600, 400, 812.25f);
        var after = extract.Selected.ToArray();
        Assert.Equal(before.Where(s => !Shadow(s)), after.Where(s => !Shadow(s)));
        var old = before.Single(Shadow); var next = after.Single(Shadow);
        Assert.Equal(enabled, old.X != next.X || old.Y != next.Y);
        var normalized = next; normalized.X = old.X; normalized.Y = old.Y;
        Assert.Equal(old, normalized);
        Assert.Equal(0, next.SrcW);
        Assert.Equal(anims.PackFrames[next.Id].Sprite.OrigH, next.SrcH);
    }

    [Fact]
    public void SwitchingCasterFactsInvalidatesCachedEmissionInBothDirections()
    {
        var (anims, tables) = DynamicSpriteTests.AnimFixture(5);
        var e = DynamicSpriteTests.MobileCase(new WorldMirror(), "plain");
        var metadata = Metadata(400, Never);
        var extract = new MobileSpriteExtract(anims);
        var cache = new MobileFrameCache { SelectValid = true };
        foreach (bool enabled in new[] { false, true, false })
        {
            extract.PoseResolverForTests = new RenderFactResolver(metadata, enabled);
            for (int replay = 0; replay < 2; replay++)
            {
                extract.Begin(in tables, 0, 0); extract.Emit(e, 600, 400, 812.25f, cache);
                Assert.Equal(enabled ? 0 : 1, extract.Instances.ToArray().Count(s => s.Mode == HueMode.Shadow));
            }
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ReachContainsIndependentlyAuthoredShadowOrigin(bool enabled)
    {
        var (anims, _) = DynamicSpriteTests.AnimFixture(5);
        var resolver = new RenderFactResolver(Metadata(400, new PoseVisualFacts(PoseVisualFields.ShadowOrigin, 0,
            ShadowOrigin: new RenderPoint(-1000, -500))), enabled);
        var reach = BodyReach.Compute(anims, 400, resolver);
        Assert.Equal(enabled, reach.SideShadow > 900);
        Assert.Equal(enabled, reach.Down > 450);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void WarmSelectAndResolveAllocateZero(bool enabled)
    {
        var (anims, tables) = DynamicSpriteTests.AnimFixture(5);
        var e = DynamicSpriteTests.MobileCase(new WorldMirror(), "mounted");
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(Metadata(400, Never), enabled) };
        AllocationAssert.Zero(() => { extract.Begin(in tables, 0, 0); extract.Select(e, 600, 400, 812.25f); extract.Emit(e, 600, 400, 812.25f); });
    }
}
