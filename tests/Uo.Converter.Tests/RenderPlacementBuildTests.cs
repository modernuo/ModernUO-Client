using System.Diagnostics;
using System.Security.Cryptography;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPlacementBuildTests
{
    [Fact]
    public void Empty_placement_input_still_requires_a_declared_facet_before_writes()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-placement-empty-facet", Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root, "input"), pack = Path.Combine(root, "pack");
        try
        {
            Directory.CreateDirectory(Path.Combine(input, "placements"));
            File.WriteAllText(Path.Combine(input, "groups.json"), RenderPlacementBehaviorTests.Groups);
            RenderPlacementConvert.Run(pack, input, true, false, true);
            File.WriteAllText(Path.Combine(input, "placements/1.json"), """{"renderMetadata":1,"kind":"placements","facet":1,"records":[]}""");
            var before = Snapshot(pack);
            Assert.Throws<InvalidDataException>(() => RenderPlacementConvert.Run(pack, input, true, true, true));
            Assert.Equal(before.OrderBy(p => p.Key), Snapshot(pack).OrderBy(p => p.Key));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static (int Code, string Output) Cli(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(RenderMetadataConvert).Assembly.Location);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var p = Process.Start(start)!;
        var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(60000)) { p.Kill(true); throw new TimeoutException(); }
        return (p.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
    }

    private static Dictionary<string, string> Snapshot(string path) => Directory.GetFiles(path, "*", SearchOption.AllDirectories)
        .ToDictionary(p => Path.GetRelativePath(path, p), p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));

    [Fact]
    public void Cli_builds_sparse_dependency_set_and_preflights_all_facets_before_writing()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-placement-tests", Guid.NewGuid().ToString("N"));
        string pack = Path.Combine(root, "pack"), input = Path.Combine(root, "input");
        try
        {
            Directory.CreateDirectory(input); Directory.CreateDirectory(pack);
            ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), new Manifest { Facets = new List<FacetInfo>
            {
                new() { Index = 0, Width = 8, Height = 8, BlocksX = 1, BlocksY = 1, RegionBlocks = 64 }
            } });
            var b = RenderPlacementBehaviorTests.Block(RenderPlacementBehaviorTests.Cell(0));
            RegionFile.Write(Path.Combine(pack, "map/0/r_0_0.bin"), new RegionHeader { Facet = 0, BlocksW = 1, BlocksH = 1 }, new[] { b });
            File.WriteAllText(Path.Combine(input, "groups.json"), RenderPlacementBehaviorTests.Groups);
            Directory.CreateDirectory(Path.Combine(input, "placements"));
            File.WriteAllText(Path.Combine(input, "placements/0.json"), RenderPlacementBehaviorTests.Input(b));
            RenderMetadataConvert.BuildItems(pack, RenderMetadataConvert.PrepareItems(null));
            byte[] oldItems = File.ReadAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName));
            var build = Cli("--only", "render-groups,render-placements", "--out", pack, "--render-metadata", input);
            Assert.True(build.Code == 0, build.Output);
            Assert.Equal(oldItems, File.ReadAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName)));
            Assert.True(File.Exists(Path.Combine(pack, "render/placements_0.bin")));
            Assert.DoesNotContain(Directory.GetFiles(pack, "*", SearchOption.AllDirectories), p => p.EndsWith("groups.json"));
            var verify = Cli("--only", "render-groups,render-placements", "--out", pack, "--verify-only", "--render-metadata", input);
            Assert.True(verify.Code == 0, verify.Output);
            Assert.Equal(0, Cli("--only", "render-placements", "--out", pack, "--verify-only").Code);
            var before = Snapshot(pack);
            File.WriteAllText(Path.Combine(input, "placements/1.json"), RenderPlacementBehaviorTests.Input(b).Replace("\"facet\":0", "\"facet\":1"));
            Assert.NotEqual(0, Cli("--only", "render-groups,render-placements", "--out", pack, "--render-metadata", input).Code);
            Assert.Equal(before.OrderBy(p => p.Key), Snapshot(pack).OrderBy(p => p.Key));
            File.Delete(Path.Combine(input, "placements/1.json"));
            File.WriteAllText(Path.Combine(input, "groups.json"), RenderPlacementBehaviorTests.Groups.Replace("\"socket\":9", "\"socket\":10"));
            Assert.NotEqual(0, Cli("--only", "render-groups", "--out", pack, "--render-metadata", input).Code);
            Assert.Equal(before.OrderBy(p => p.Key), Snapshot(pack).OrderBy(p => p.Key));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Corrupt_preserved_descriptor_is_refused_before_groups_only_write()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-placement-descriptor", Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root, "input"), pack = Path.Combine(root, "pack");
        try
        {
            Directory.CreateDirectory(input);
            File.WriteAllText(Path.Combine(input, "groups.json"), RenderPlacementBehaviorTests.Groups);
            RenderPlacementConvert.Run(pack, input, true, false, true);
            var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
            manifest.RenderMetadata![0].SourceSetSha256 = new string('b', 64);
            ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), manifest);
            var before = Snapshot(pack);
            Assert.Throws<InvalidDataException>(() => RenderPlacementConvert.Run(pack, input, true, false, true));
            Assert.Equal(before.OrderBy(p => p.Key), Snapshot(pack).OrderBy(p => p.Key));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Verify_rejects_declared_but_missing_group_tables()
    {
        string pack = Path.Combine(Path.GetTempPath(), "cuo-placement-missing", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(pack);
            var manifest = new Manifest { RenderMetadata = new List<RenderMetadataDescriptor> { new()
            {
                Path = RenderGroupFile.FileName, Schema = 1, Policy = 1,
                SourceSetSha256 = new string('a', 64), Sha256 = new string('a', 64), Dependencies = []
            } } };
            ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), manifest);
            Assert.Throws<InvalidDataException>(() => RenderPlacementConvert.Verify(pack));
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }

    [Fact]
    public void Orphan_region_cannot_authorize_an_undeclared_facet()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-placement-orphan", Guid.NewGuid().ToString("N"));
        string pack = Path.Combine(root, "pack"), input = Path.Combine(root, "input");
        try
        {
            var b = RenderPlacementBehaviorTests.Block(RenderPlacementBehaviorTests.Cell(0));
            RegionFile.Write(Path.Combine(pack, "map/0/r_0_0.bin"), new RegionHeader { Facet = 0, BlocksW = 1, BlocksH = 1 }, new[] { b });
            Directory.CreateDirectory(Path.Combine(input, "placements"));
            File.WriteAllText(Path.Combine(input, "groups.json"), RenderPlacementBehaviorTests.Groups);
            File.WriteAllText(Path.Combine(input, "placements/0.json"), RenderPlacementBehaviorTests.Input(b));
            ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), new Manifest());
            var before = Snapshot(pack);
            Assert.Throws<InvalidDataException>(() => RenderPlacementConvert.Run(pack, input, true, true, true));
            Assert.Equal(before.OrderBy(p => p.Key), Snapshot(pack).OrderBy(p => p.Key));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
