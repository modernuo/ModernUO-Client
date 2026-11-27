using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderSemanticBuildTests
{
    [Fact]
    public void Multi_family_preflight_preserves_items_and_refuses_unbound_dependencies_before_writing()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-semantic-preflight", Guid.NewGuid().ToString("N"));
        try
        {
            RenderMetadataConvert.BuildItems(root, RenderMetadataConvert.PrepareItems(null));
            byte[] items = File.ReadAllBytes(Path.Combine(root, RenderMetadataFile.ItemsFileName));
            var statics = RenderStaticJson.Parse("""{"renderMetadata":1,"kind":"statics","records":[{"graphic":42,"lightShape":0,"lightEnabled":false}]}""");
            var seasons = RenderSeasonJson.Parse("""{"renderMetadata":1,"kind":"seasons","records":[{"kind":"static","graphic":42,"season":3,"replacement":0,"visible":false}]}""");
            RenderSemanticConvert.Build(root, [statics, seasons]);
            Assert.Equal(items, File.ReadAllBytes(Path.Combine(root, RenderMetadataFile.ItemsFileName)));
            Assert.Equal(3,ManifestFileIo.Read(Path.Combine(root,"manifest.json")).RenderMetadata?.Count);
            RenderSemanticConvert.Verify(root,RenderMetadataFamily.Statics,statics);
            RenderSemanticConvert.Verify(root,RenderMetadataFamily.Seasons,seasons);
            var before = Directory.GetFiles(root,"*",SearchOption.AllDirectories).ToDictionary(p=>p,File.ReadAllBytes);
            var bound = new RenderMetadataTable(seasons.Family,seasons.Schema,seasons.Stride,seasons.SourceSetSha256,seasons.Rows,
                [new(RenderDependencyKind.ArtContent,42,new string('b',64))]);
            Assert.Throws<InvalidDataException>(()=>RenderSemanticConvert.Build(root,[statics,bound]));
            foreach(var file in before) Assert.Equal(file.Value,File.ReadAllBytes(file.Key));
            var different = RenderStaticJson.Parse("""{"renderMetadata":1,"kind":"statics","records":[{"graphic":42,"lightShape":1}]}""");
            Assert.Throws<InvalidDataException>(()=>RenderSemanticConvert.Verify(root,RenderMetadataFamily.Statics,different));
            byte[] corrupt = File.ReadAllBytes(Path.Combine(root,RenderSeasonFile.FileName));
            corrupt[^1]=1;
            File.WriteAllBytes(Path.Combine(root,RenderSeasonFile.FileName),corrupt);
            Assert.Throws<InvalidDataException>(()=>RenderSemanticConvert.Verify(root,RenderMetadataFamily.Seasons));
        }
        finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
    }

    internal static (int Code, string Output) Cli(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(RenderMetadataConvert).Assembly.Location);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000)) { process.Kill(true); throw new TimeoutException(); }
        return (process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
    }

    [Theory]
    [InlineData("statics")]
    [InlineData("seasons")]
    public void Export_build_verify_are_install_free_and_preserve_other_families(string family)
    {
        string root = Path.Combine(Path.Combine(Path.GetTempPath(), "cuo-render-semantic-tests"), Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root, "input"), pack = Path.Combine(root, "pack");
        try
        {
            var export = Cli("--export-render-metadata", input);
            Assert.True(export.Code == 0, export.Output);
            Assert.True(File.Exists(Path.Combine(input, family + ".json")), "family default was not exported");
            Directory.CreateDirectory(pack);
            File.WriteAllBytes(Path.Combine(pack, "unrelated.bin"), [12, 34]);
            var build = Cli("--uo", Path.Combine(root, "no-install"), "--only", "render-" + family, "--out", pack, "--render-metadata", input);
            Assert.True(build.Code == 0, build.Output);
            Assert.Equal(new byte[] { 12, 34 }, File.ReadAllBytes(Path.Combine(pack, "unrelated.bin")));
            var verify = Cli("--uo", Path.Combine(root, "no-install"), "--only", "render-" + family, "--out", pack, "--verify-only", "--render-metadata", input);
            Assert.True(verify.Code == 0, verify.Output);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}

