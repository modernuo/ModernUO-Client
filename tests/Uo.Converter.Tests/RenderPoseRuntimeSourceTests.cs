using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPoseRuntimeSourceTests
{
    [Fact]
    public void Runtime_source_matches_offline_signatures_and_admits_only_current_content()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-runtime-" + Guid.NewGuid());
        try
        {
            WriteRuntime(root, 0);
            var offline = RenderPoseContent.FromPack(root, [200]);
            var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(offline), RenderPoseCompilationTests.Profiles, offline);
            RenderPoseConvert.Build(root, bundle, offline);
            var type = typeof(IRenderPoseSource).Assembly.GetType("Uo.Pack.PackRenderPoseSource");
            Assert.NotNull(type);
            var source = (IRenderPoseSource)type.GetMethod("FromPack").Invoke(null, new object[] { root, new ushort[] { 200 } });
            Assert.Equal(offline.BodyHash(200), source.BodyHash(200));
            Assert.NotSame(RenderPoses.Empty, RenderPoseFile.Load(root, source, out var reason));
            Assert.Null(reason);
            WriteRuntime(root, 2, shiftFrames: true);
            var relocated = (IRenderPoseSource)type.GetMethod("FromPack").Invoke(null, new object[] { root, new ushort[] { 200 } });
            Assert.Equal(offline.BodyHash(200), relocated.BodyHash(200));
            WriteRuntime(root, 2, pixel: 0xFF00FF00);
            var changed = (IRenderPoseSource)type.GetMethod("FromPack").Invoke(null, new object[] { root, new ushort[] { 200 } });
            Assert.NotEqual(offline.BodyHash(200), changed.BodyHash(200));
            Assert.Same(RenderPoses.Empty, RenderPoseFile.Load(root, changed, out reason));
            Assert.NotNull(reason);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(PixelFormat.Rgba8)] [InlineData(PixelFormat.B5G5R5A1)]
    [InlineData(PixelFormat.Indexed8)] [InlineData(PixelFormat.Bc7)]
    public void Runtime_signature_matches_offline_for_native_encodings_and_actual_mirror_flags(PixelFormat format)
    {
        using var fixture = new RenderPoseEncodingTests();
        var write = typeof(RenderPoseEncodingTests).GetMethod("Pack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        string root = (string)write.Invoke(fixture, ["runtime", format, 0xFE0000FEU, true, (ushort)0x9000, (ushort)0x9000, true])!;
        var offline = RenderPoseContent.FromPack(root, [200]);
        var runtime = PackRenderPoseSource.FromPack(root, [200]);
        Assert.Equal(offline.BodyHash(200), runtime.BodyHash(200));
        Assert.Equal(offline.Keys, runtime.Keys);
        var key = new PoseKey(200, 0, 6, PoseKind.Live, 0);
        Assert.Equal(offline.Frame(key), runtime.Frame(key));
        Assert.True(runtime.CanMirror(key, 0));
    }

    private static void WriteRuntime(string root, int page, uint pixel = 0xFFFFFFFF, bool shiftFrames = false)
    {
        RenderPoseTestPack.Write(root, page, pixel, shiftFrames);
        string path = Path.Combine(root, "anim", AnimTableFile.FileName);
        var (bodies, directions, frames) = AnimTableFile.Read(path);
        directions[6] = directions[0];
        directions[0].Flags = AnimDirFlags.Mirrored;
        AnimTableFile.Write(path, bodies, directions, frames);
        var manifest = ManifestFileIo.Read(Path.Combine(root, "manifest.json"));
        var file = manifest.Files.Single(f => f.Path == "anim/" + AnimTableFile.FileName);
        byte[] bytes = File.ReadAllBytes(path);
        file.Size = bytes.Length;
        file.Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        ManifestFileIo.Write(Path.Combine(root, "manifest.json"), manifest);
    }

    [Fact]
    public void Runtime_binding_rejects_logical_art_the_mobile_reader_does_not_draw()
    {
        using var fixture = new RenderPoseEncodingTests();
        var write = typeof(RenderPoseEncodingTests).GetMethod("Pack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        string root = (string)write.Invoke(fixture, ["mismatched-logical", PixelFormat.Indexed8, 0xFFFFFFFFU, true, (ushort)0x8400, (ushort)0x9000, false])!;
        var offline = RenderPoseContent.FromPack(root, [200]);
        var runtime = PackRenderPoseSource.FromPack(root, [200]);
        // The mobile's world direction 0 samples canonical direction 6, including its palette, then mirrors.
        Assert.NotEqual(offline.BodyHash(200), runtime.BodyHash(200));
        var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(offline), RenderPoseCompilationTests.Profiles, offline);
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bundle.Poses, bundle.Profiles, runtime));
    }
}
