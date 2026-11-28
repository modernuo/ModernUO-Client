using Uo.Pack;
using Uo.Converter;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPlacementJsonTests
{
    [Fact]
    public void Placement_key_has_versioned_source_identity()
    {
        Assert.NotNull(typeof(PlacementKey).GetProperty("Schema"));
        Assert.NotNull(typeof(PlacementKey).GetProperty("Occurrence"));
        Assert.NotNull(typeof(PlacementKey).GetProperty("OriginalGraphic"));
    }

    [Theory]
    [InlineData("Uo.Converter.RenderGroupJson")]
    [InlineData("Uo.Converter.RenderPlacementJson")]
    public void Explicit_group_and_placement_compilers_exist(string name)
        => Assert.NotNull(typeof(RenderMetadataJson).Assembly.GetType(name));

    [Fact]
    public void Block_signatures_have_a_span_output_entry_point_for_warm_runtime_loads()
        => Assert.NotNull(typeof(RenderPlacementSource).GetMethod("WriteHash"));
}
