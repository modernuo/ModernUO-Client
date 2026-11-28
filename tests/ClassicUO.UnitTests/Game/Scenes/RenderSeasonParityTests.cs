using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed class RenderSeasonParityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Evergreen_Zero_Replacement_And_False_Visibility_Are_Distinct(bool enabled)
    {
        var metadata = new RenderMetadata([], [], [
            new(GraphicKind.Static, 42, 3, new(SeasonVisualFields.Visible, 0, true)),
            new(GraphicKind.Static, 43, 3, new(SeasonVisualFields.Replacement | SeasonVisualFields.Visible, 0, false))]);
        var r = new RenderFactResolver(metadata, enabled);
        Assert.Equal((ushort)0, StaticRenderFacts.SeasonGraphic(r, GraphicKind.Static, 43, 3, 0));
        Assert.Equal(enabled ? (ushort)0 : (ushort)99, StaticRenderFacts.SeasonGraphic(r, GraphicKind.Static, 43, 3, 99));
        Assert.Equal(enabled, StaticRenderFacts.SeasonVisible(r, GraphicKind.Static, 42, 3, false));
        Assert.Equal(!enabled, StaticRenderFacts.SeasonVisible(r, GraphicKind.Static, 43, 3, true));
        for (byte season = 0; season < 5; season++)
            Assert.Equal((ushort)99, StaticRenderFacts.SeasonGraphic(r, GraphicKind.Land, 43, season, 99));
    }
}
