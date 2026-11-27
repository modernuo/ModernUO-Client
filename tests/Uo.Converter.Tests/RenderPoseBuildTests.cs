using System.Diagnostics;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPoseBuildTests
{
    private static (int Code, string Output) Cli(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(RenderPoseJson).Assembly.Location);
        if (!args.Contains("--pack") && !args.Contains("--uo"))
        {
            start.ArgumentList.Add("--uo");
            start.ArgumentList.Add(Path.Combine(Path.GetTempPath(), "vmeta-t05-no-install-" + Guid.NewGuid()));
        }
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var p = Process.Start(start)!;
        var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(120000), "converter did not exit");
        return (p.ExitCode, stdout.Result + stderr.Result);
    }

    [Fact]
    public void CliBuildVerifyAndDraftUseOnlySyntheticPackAndPreserveUnrelatedFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-build-" + Guid.NewGuid());
        string pack = Path.Combine(root, "pack"), input = Path.Combine(root, "input");
        try
        {
            RenderPoseTestPack.Write(pack, 0);
            var source = RenderPoseContent.FromPack(pack, [200]);
            Directory.CreateDirectory(input);
            File.WriteAllText(Path.Combine(input, "poses.json"), RenderPoseCompilationTests.Poses(source));
            File.WriteAllText(Path.Combine(input, "profiles.json"), RenderPoseCompilationTests.Profiles);
            byte[] art = File.ReadAllBytes(PackConst.PagePath(Path.Combine(pack, "anim"), 0));
            var build = Cli("--out", pack, "--only", "render-poses,render-profiles", "--render-metadata", input);
            Assert.True(build.Code == 0, build.Output);
            Assert.Equal(art, File.ReadAllBytes(PackConst.PagePath(Path.Combine(pack, "anim"), 0)));
            Assert.Equal(0, Cli("--out", pack, "--only", "render-poses", "--verify-only").Code);
            var draft = Cli("--pack", pack, "--bodies", "200", "--draft-render-metadata", Path.Combine(root, "draft"));
            Assert.True(draft.Code == 0, draft.Output);
            Assert.True(File.Exists(Path.Combine(root, "draft", "index.html")));
            Assert.Equal(art, File.ReadAllBytes(PackConst.PagePath(Path.Combine(pack, "anim"), 0)));
            Assert.NotEqual(0, Cli("--pack", pack, "--bodies", "200", "--draft-render-metadata", input).Code);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void AtlasMoveKeepsSignatureButChangedPixelsRejectIt()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-repack-" + Guid.NewGuid());
        try
        {
            RenderPoseTestPack.Write(Path.Combine(root, "a"), 0); RenderPoseTestPack.Write(Path.Combine(root, "b"), 1, shiftFrames: true);
            var a = RenderPoseContent.FromPack(Path.Combine(root, "a"), [200]);
            var b = RenderPoseContent.FromPack(Path.Combine(root, "b"), [200]);
            Assert.Equal(a.BodyHash(200), b.BodyHash(200));
            var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(a), RenderPoseCompilationTests.Profiles, a);
            _ = RenderPoseFile.Read(bundle.Poses, bundle.Profiles, b);
            RenderPoseTestPack.Write(Path.Combine(root, "c"), 1, 0xFF000000);
            Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bundle.Poses, bundle.Profiles, RenderPoseContent.FromPack(Path.Combine(root, "c"), [200])));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

}
