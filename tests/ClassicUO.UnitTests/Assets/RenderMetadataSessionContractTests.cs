using ClassicUO.Assets;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public sealed class RenderMetadataSessionContractTests
{
    [Fact]
    public void Pack_Session_Owns_A_Read_Only_Metadata_Reference()
    {
        var property = typeof(PackAssets).GetProperty("RenderMetadata");
        Assert.NotNull(property);
        Assert.Null(property.SetMethod);
    }
}
