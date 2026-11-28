using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed class RenderLightFactsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Authored_Light_Uses_Untrimmed_Point_Class_And_Zero_Shape(bool enabled)
    {
        var r = RenderStaticConsumerTests.Resolver(enabled,
            new RenderStaticRecord(42, RenderContext.World, new() { Fields = StaticVisualFields.LightPoint | StaticVisualFields.LightClass |
                StaticVisualFields.LightShape | StaticVisualFields.Facing | StaticVisualFields.LightExtent,
                LightPoint = new(7, 13), LightClass = LightClass.Surface, LightShape = 0,
                Facing = StaticFacing.X, LightExtent = new(-2, 31) }));
        var f = StaticRenderFacts.Resolve(r, 42, 43, default, default);
        StaticRenderFacts.LightPoint(f, 100, 200, 100, 150, 22, 44, out int x, out int y);
        Assert.Equal(enabled ? 79 : 22, x);
        Assert.Equal(enabled ? 107 : 44, y);
        Assert.Equal(enabled ? LightOcclusion.FacingSouth : LightOcclusion.FacingNone,
            StaticRenderFacts.Facing(f, 100, 2, 10));
        Assert.Equal(enabled ? 31 : 7, StaticRenderFacts.SourceTop(f, 7));
        Assert.Equal(enabled ? LightClass.Surface : LightClass.Unlisted,
            StaticRenderFacts.LightClass(f, LightClass.Unlisted));
    }

#if CUO_DEVTOOLS
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Classification_Checker_Uses_Effective_Answers_And_Detects_Mutations(bool impassable)
    {
        var canonical = new StaticVisualFacts { Fields = StaticVisualFields.Classification | StaticVisualFields.Tree,
            Classification = impassable ? 0 : StaticClassification.Vegetation,
            Tree = impassable ? TreePresentation.Plain : TreePresentation.None };
        var authored = new StaticVisualFacts { Fields = canonical.Fields | StaticVisualFields.LightShape,
            Classification = StaticClassification.PassableVegetation, Tree = TreePresentation.ImpassablePlain, LightShape = 2 };
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.Different(canonical, authored));
        bool tree = StaticRenderFacts.IsTree(authored, impassable, out int index);
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.FilterDifferent(impassable, tree, 1, index));
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.FilterDifferent(impassable, !tree, 1, index));
        if (tree) Assert.True(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.FilterDifferent(true, true, 1, 0));
        bool vegetation = StaticRenderFacts.IsVegetation(authored, impassable);
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.FilterDifferent(!impassable, vegetation));
    }

    [Fact]
    public void Checker_Detects_Dropped_Shape_And_Anchor_Application()
    {
        var f = new StaticVisualFacts { Fields = StaticVisualFields.LightShape | StaticVisualFields.LightPoint,
            LightShape = 0, LightPoint = new(7, 13) };
        var canonical = new ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.LightSample(9, 0, false, 122, 222);
        var actual = new ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.LightSample(0, 0, false, 79, 107);
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.EmitterMismatch(f, true, 100, 150, canonical, actual));
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.EmitterMismatch(f, true, 100, 150, canonical, actual with { Shape = 9 }));
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.EmitterMismatch(f, true, 100, 150, canonical, actual with { X = 122, Y = 222 }));
    }
#endif
}

