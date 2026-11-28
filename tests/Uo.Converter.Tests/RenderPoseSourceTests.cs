using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPoseSourceTests
{
    private sealed class UppercaseSource(RenderPoseContent source) : IRenderPoseSource
    {
        public IEnumerable<PoseKey> Keys => source.Keys;
        public string? BodyHash(ushort body) => source.BodyHash(body)?.ToUpperInvariant();
        public RenderPoseFrameInfo Frame(in PoseKey key) => source.Frame(key);
        public bool CanMirror(in PoseKey canonical, byte targetDirection) => false;
    }

    [Fact]
    public void ProviderHashCaseDoesNotChangeCanonicalBinary()
    {
        var s = RenderPoseCompilationTests.Source();
        string json = RenderPoseCompilationTests.Poses(s);
        var a = RenderPoseJson.Compile(json, RenderPoseCompilationTests.Profiles, s);
        var b = RenderPoseJson.Compile(json, RenderPoseCompilationTests.Profiles, new UppercaseSource(s));
        Assert.Equal(RenderMetadataFile.Encode(a.Poses), RenderMetadataFile.Encode(b.Poses));
    }

    [Fact]
    public void SourceBudgetIsCheckedBeforeReadingAnyAtlasPage()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-budget-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "anim"));
            var bodies = new AnimBodyEntry[201]; bodies[200].ActionCount = 1;
            var dirs = new AnimDirEntry[8]; dirs[0].FrameCount = 5;
            var sprite = new SpriteEntry { Page = 0, W = 4096, H = 4096, OrigW = 4096, OrigH = 4096 };
            AnimTableFile.Write(Path.Combine(root, "anim", AnimTableFile.FileName), bodies, dirs,
                Enumerable.Repeat(new AnimFrameEntry { Sprite = sprite }, 5).ToArray());
            // No atlas exists: budget rejection must precede both pixel allocation and page decoding.
            Assert.Throws<InvalidDataException>(() => RenderPoseContent.FromPack(root, [200]));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void FrameReorderingInvalidatesReviewedOrdinals()
    {
        RenderContentFrame F(ushort ordinal, uint pixel) => new(new(200, 0, 0, PoseKind.Live, ordinal), 5, 4, 1, -2, Enumerable.Repeat(pixel, 20).ToArray());
        var before = new RenderPoseContent([F(0, 0xFFFFFFFF), F(1, 0xFF000000)]);
        var after = new RenderPoseContent([F(0, 0xFF000000), F(1, 0xFFFFFFFF)]);
        var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(before), RenderPoseCompilationTests.Profiles, before);
        Assert.NotEqual(before.BodyHash(200), after.BodyHash(200));
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bundle.Poses, bundle.Profiles, after));
    }

    [Theory]
    [InlineData(false, true)] [InlineData(true, false)] [InlineData(false, false)] [InlineData(true, true)]
    public void MirrorReuseRequiresActualMirroredSharedArt(bool changedArt, bool mirrored)
    {
        var source = new RenderPoseContent([
            new(new(200, 0, 6, PoseKind.Live, 0), 5, 4, 1, -2, Enumerable.Repeat(0xFFFFFFFFU, 20).ToArray()),
            new(new(200, 0, 0, PoseKind.Live, 0), 5, 4, 1, -2, Enumerable.Repeat(changedArt ? 0xFF000000U : 0xFFFFFFFFU, 20).ToArray(), mirrored)]);
        string json = RenderPoseCompilationTests.Poses(source, "\"action\":0,\"direction\":6,\"mirrorDirection\":0,\"anchors\":{\"contact\":[1,2]}");
        if (!changedArt && mirrored) _ = RenderPoseJson.Compile(json, RenderPoseCompilationTests.Profiles, source);
        else Assert.Throws<InvalidDataException>(() => RenderPoseJson.Compile(json, RenderPoseCompilationTests.Profiles, source));
    }

    [Fact]
    public void SliceDepthOffsetIsSignedHundredthsOfTileSum()
    {
        var property = typeof(RenderSlice).GetProperty("DepthOffset100");
        Assert.NotNull(property);
        Assert.Equal(-75, property.GetValue(new RenderSlice(0, 0, 5, 4, -75, 0)));
    }

    [Fact]
    public void AliasBodyIsRefusedUntilDrawnBodySelectionHasResolved()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-alias-" + Guid.NewGuid());
        try
        {
            RenderPoseTestPack.Write(root, 0);
            string path = Path.Combine(root, "anim", AnimTableFile.FileName);
            var (b, d, f) = AnimTableFile.Read(path); b[199].AliasBody = 200;
            AnimTableFile.Write(path, b, d, f);
            Assert.Throws<InvalidDataException>(() => RenderPoseContent.FromPack(root, [199]));
            Assert.NotNull(RenderPoseContent.FromPack(root, [200]).BodyHash(200));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
