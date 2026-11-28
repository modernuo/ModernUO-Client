using ClassicUO.Assets;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderStaticReplacementPolicyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Authored_Original_Conditional_Fields_Inherit_When_Replacement_Has_No_Row(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        var conditional = new StaticVisualFacts { Fields = StaticVisualFields.Tree | StaticVisualFields.Classification,
            Tree = TreePresentation.ImpassablePlain, Classification = StaticClassification.PassableVegetation };
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World, conditional)], []));
        data[43] = new StaticTiles { Height = 1 };
        Assert.Equal(enabled, StaticFilters.IsVegetation(42, 43));
        Assert.False(StaticFilters.IsTree(42, 43, out _));
        data[43].Flags = TileFlag.Impassable;
        Assert.False(StaticFilters.IsVegetation(42, 43));
        Assert.Equal(enabled, StaticFilters.IsTree(42, 43, out int stump));
        if (enabled) Assert.Equal(1, stump);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replacement_Policy_Retains_Explicit_Original_And_Drawn_Authorship_And_Clears(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        data[43] = new StaticTiles { Height = 1 };
        var explicitFacts = new StaticVisualFacts { Fields = StaticVisualFields.Tree | StaticVisualFields.Classification,
            Tree = TreePresentation.Plain, Classification = StaticClassification.Vegetation };
        var conditional = explicitFacts with { Tree = TreePresentation.ImpassableHatched,
            Classification = StaticClassification.PassableVegetation };
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World, explicitFacts)], []));
        Assert.Equal(enabled, StaticFilters.IsVegetation(42, 43));
        Assert.Equal(enabled, StaticFilters.IsTree(42, 43, out _));

        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World, conditional),
            new(43, RenderContext.World, conditional)], []));
        Assert.Equal(enabled, StaticFilters.IsVegetation(42, 43));
        Assert.False(StaticFilters.IsTree(42, 43, out _));
        data[43].Flags = TileFlag.Impassable;
        Assert.False(StaticFilters.IsVegetation(42, 43));
        Assert.Equal(enabled, StaticFilters.IsTree(42, 43, out int stump));
        Assert.Equal(0, stump);

        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World, explicitFacts),
            new(43, RenderContext.World, new() { ClearFields = StaticVisualFields.Tree | StaticVisualFields.Classification })], []));
        Assert.False(StaticFilters.IsVegetation(42, 43));
        Assert.False(StaticFilters.IsTree(42, 43, out _));
    }
}
