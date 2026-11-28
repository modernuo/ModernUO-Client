using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public partial class RenderPoseCompilationTests
{
    public static RenderPoseContent Source(uint pixel = 0xFFFFFFFF, ushort action = 0) => new([
        new(new(200, action, 0, PoseKind.Live, 0), 5, 4, 1, -2, Enumerable.Repeat(pixel, 20).ToArray()),
        new(new(200, action, 0, PoseKind.Live, 1), 5, 4, 1, -2, Enumerable.Repeat(pixel, 20).ToArray())]);
    public const string Profiles = """{"renderMetadata":1,"kind":"profiles","profiles":[{"name":"body","status":"reviewed","slices":[[0,0,5,4,0,0]],"footprint":[[0,0],[256,0],[0,256]],"landmarks":[[1,1],[2,3]]}]}""";
    public static string Poses(RenderPoseContent source, string patch = "\"anchors\":{\"contact\":[0,0]},\"sliceProfile\":\"body\"") =>
        "{\"renderMetadata\":1,\"kind\":\"poses\",\"records\":[{\"body\":200,\"pose\":\"live\",\"status\":\"reviewed\",\"sourceSha256\":\"" + source.BodyHash(200) + "\"," + patch + "}]}";

    [Fact]
    public void ReviewedCompilationRoundTripsAndBindsActualContent()
    {
        var source = Source();
        var b = RenderPoseJson.Compile(Poses(source), Profiles, source);
        var read = RenderPoseFile.Read(b.Poses, b.Profiles, source);
        Assert.Equal(PoseVisualFields.Contact | PoseVisualFields.SliceProfile, read.Resolve(new(200, 0, 0, PoseKind.Live, 1)).Fields);
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(b.Poses, b.Profiles, Source(0xFF000000)));
        Assert.Equal(source.BodyHash(200), Source().BodyHash(200));
        Assert.NotEqual(source.BodyHash(200), Source(action: 1).BodyHash(200));
    }

    [Fact]
    public void ExportRecompileIsDeterministic()
    {
        var s = Source(); var b = RenderPoseJson.Compile(Poses(s), Profiles, s);
        var exported = RenderPoseJson.Export(b, s);
        var again = RenderPoseJson.Compile(exported.Poses, exported.Profiles, s);
        Assert.Equal(RenderMetadataFile.Encode(b.Poses), RenderMetadataFile.Encode(again.Poses));
        Assert.Equal(RenderMetadataFile.Encode(b.Profiles), RenderMetadataFile.Encode(again.Profiles));
    }

    [Theory]
    [InlineData("\"action\":0,\"direction\":0,\"frames\":[2,3],\"anchors\":{\"contact\":[1,2]}")]
    [InlineData("\"action\":1,\"anchors\":{\"contact\":[1,2]}")]
    [InlineData("\"anchors\":{\"contact\":[1,2],\"unknown\":[0,0]}")]
    [InlineData("\"anchors\":{\"contact\":null}")]
    [InlineData("\"anchors\":{\"contact\":[1,2]},\"clear\":[\"contact\"]")]
    [InlineData("\"sliceProfile\":\"missing\"")]
    [InlineData("\"invisible\":false,\"unknown\":0")]
    public void InvalidPatchesAreRejected(string patch) => Assert.Throws<InvalidDataException>(() => RenderPoseJson.Compile(Poses(Source(), patch), Profiles, Source()));

    [Fact]
    public void UnreviewedAndStaleInputCannotCompile()
    {
        var s = Source();
        Assert.Throws<InvalidDataException>(() => RenderPoseJson.Compile(Poses(s).Replace("reviewed", "draft"), Profiles, s));
        Assert.Throws<InvalidDataException>(() => RenderPoseJson.Compile(Poses(s), Profiles.Replace("reviewed", "draft"), s));
        Assert.Throws<InvalidDataException>(() => RenderPoseJson.Compile(Poses(s), Profiles, Source(0xFF000000)));
    }

    [Fact]
    public void CorruptFramingAndProfileReferencesAreRefusedAtomically()
    {
        var s = Source(); var b = RenderPoseJson.Compile(Poses(s), Profiles, s);
        byte[] bytes = RenderMetadataFile.Encode(b.Poses); bytes[20] = 1;
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.DecodePoses(bytes));
        Assert.Same(RenderPoses.Empty, RenderPoseFile.Load("no-such-vmeta-t05-pack", s, out _));
        var rows = b.Poses.Rows.ToArray(); rows[80] = 99;
        var bad = new RenderMetadataTable(RenderMetadataFamily.Poses, 1, RenderPoseFile.PoseStride, b.Poses.SourceSetSha256, rows, b.Poses.Dependencies);
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bad, b.Profiles, s));
    }
}
