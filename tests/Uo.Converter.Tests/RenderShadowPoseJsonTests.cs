using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderShadowPoseJsonTests
{
    [Theory]
    [InlineData("\"shadowCaster\":\"default\"")]
    [InlineData("\"shadowCaster\":\"never\"")]
    [InlineData("\"shadowCaster\":\"classicSilhouette\"")]
    [InlineData("\"clear\":[\"shadowCaster\"]")]
    public void CasterPolicyRoundTripsAdditivelyInSchemaTwo(string patch)
    {
        var source = RenderPoseCompilationTests.Source();
        var b = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(source, patch), RenderPoseJson.EmptyProfiles, source);
        Assert.Equal(2, b.Poses.Schema);
        Assert.Equal(104u, b.Poses.Stride);
        Assert.Equal(1, b.Profiles.Schema);
        var e = RenderPoseJson.Export(b, source);
        var again = RenderPoseJson.Compile(e.Poses, e.Profiles, source);
        Assert.Equal(RenderMetadataFile.Encode(b.Poses), RenderMetadataFile.Encode(again.Poses));
        Assert.Contains("shadowCaster", e.Poses);
    }

    [Theory]
    [InlineData("\"shadowCaster\":false")]
    [InlineData("\"shadowCaster\":\"projected\"")]
    [InlineData("\"shadowCaster\":\"never\",\"clear\":[\"shadowCaster\"]")]
    public void InvalidPolicyRejected(string patch)
    {
        var s = RenderPoseCompilationTests.Source();
        Assert.Throws<InvalidDataException>(() => RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(s, patch), RenderPoseJson.EmptyProfiles, s));
    }
}
