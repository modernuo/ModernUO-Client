using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public sealed class RenderPlacementPatchTests
{
    private static readonly BlockData Block = new(new LandCell[64], [new StaticCell { X = 1, Y = 2, Graphic = 42 }, new StaticCell { X = 1, Y = 2, Graphic = 42 }]);

    [Fact]
    public void Cli_compiles_verifies_and_preflights_patch_facets_without_changing_other_families()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-patch-test-" + Guid.NewGuid().ToString("N"));
        string pack = Path.Combine(root, "pack"), input = Path.Combine(root, "input");
        try
        {
            Directory.CreateDirectory(pack); Directory.CreateDirectory(Path.Combine(input, "placement-patches"));
            ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), new Manifest { Facets = [new() { Index = 0, Width = 8, Height = 8, BlocksX = 1, BlocksY = 1, RegionBlocks = 64 }] });
            RegionFile.Write(Path.Combine(pack, "map/0/r_0_0.bin"), new RegionHeader { Facet = 0, BlocksW = 1, BlocksH = 1 }, [Block]);
            RenderMetadataConvert.BuildItems(pack, RenderMetadataConvert.PrepareItems(null));
            var items = File.ReadAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName));
            string json = RenderPlacementPatchJson.Export(new(0, [new(new(0, 1, 2, 0, 42, 1), RenderContext.World,
                new() { Fields = StaticVisualFields.LightEnabled }, RenderPlacementSource.Hash(Block))]));
            File.WriteAllText(Path.Combine(input, "placement-patches/0.json"), json);
            Assert.Equal(0, Cli(pack, input, false));
            Assert.True(File.Exists(Path.Combine(pack, RenderPlacementPatchFile.FileName(0))));
            Assert.Equal(items, File.ReadAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName)));
            Assert.Equal(0, Cli(pack, input, true));
            var before = Snapshot(pack);
            File.WriteAllText(Path.Combine(input, "placement-patches/1.json"), json.Replace("\"facet\": 0", "\"facet\": 1"));
            Assert.NotEqual(0, Cli(pack, input, false));
            Assert.Equal(before, Snapshot(pack));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static string[] Snapshot(string pack) => Directory.GetFiles(pack, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(p => Path.GetRelativePath(pack, p) + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))).ToArray();

    [Fact]
    public void Reconversion_rebinds_supplied_patches_but_still_refuses_stale_preserved_guards()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-patch-rebind-" + Guid.NewGuid().ToString("N"));
        string pack = Path.Combine(root, "pack"), input = Path.Combine(root, "input");
        const string mapPath = "map/0/r_0_0.bin";
        try
        {
            Directory.CreateDirectory(pack); Directory.CreateDirectory(Path.Combine(input, "placement-patches"));
            var manifest = new Manifest { Facets = [new() { Index = 0, Width = 8, Height = 8, BlocksX = 1, BlocksY = 1, RegionBlocks = 64 }] };
            void Map(BlockData block)
            {
                RegionFile.Write(Path.Combine(pack, mapPath), new RegionHeader { Facet = 0, BlocksW = 1, BlocksH = 1 }, [block]);
                manifest.Files.RemoveAll(f => f.Path == mapPath);
                byte[] bytes = File.ReadAllBytes(Path.Combine(pack, mapPath));
                manifest.Files.Add(new() { Path = mapPath, Size = bytes.Length, Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) });
                ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), manifest);
            }
            void Input(BlockData block) => File.WriteAllText(Path.Combine(input, "placement-patches/0.json"), RenderPlacementPatchJson.Export(new(0,
                [new(new(0, 1, 2, 0, 42, 0), RenderContext.World, new() { Fields = StaticVisualFields.LightShape, LightShape = 7 }, RenderPlacementSource.Hash(block))])));
            Map(Block); Input(Block);
            RenderPlacementPatchConvert.Run(pack, input, true);
            manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
            var changed = new BlockData(Block.Land, Block.Statics.ToArray()); changed.Statics[0].Hue = 29;
            Map(changed); Input(changed);
            RenderPlacementPatchConvert.Run(pack, input, true);
            var admitted = RenderPlacementPatchFile.Read(RenderPlacementPatchFile.Decode(File.ReadAllBytes(Path.Combine(pack, RenderPlacementPatchFile.FileName(0)))));
            Assert.Equal(RenderPlacementSource.Hash(changed), admitted.Rows[0].BlockSha256);
            manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
            changed.Statics[0].Hue = 31; Map(changed);
            Assert.Throws<InvalidDataException>(() => RenderPlacementPatchConvert.Run(pack, null, false));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static int Cli(string pack, string input, bool verify)
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(typeof(RenderMetadataConvert).Assembly.Location);
        foreach (string arg in new[] { "--out", pack, "--only", "render-placement-patches", "--render-metadata", input }) start.ArgumentList.Add(arg);
        if (verify) start.ArgumentList.Add("--verify-only");
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60000)) { process.Kill(true); throw new TimeoutException(); }
        output.GetAwaiter().GetResult(); error.GetAwaiter().GetResult();
        return process.ExitCode;
    }

    [Fact]
    public void Duplicate_occurrences_have_independent_patches_and_deterministic_binary()
    {
        string hash = RenderPlacementSource.Hash(Block);
        var first = new PlacementKey(0, 1, 2, 0, 42, 0);
        var second = new PlacementKey(0, 1, 2, 0, 42, 1);
        var set = new RenderPlacementPatchSet(0, [new(first, RenderContext.World, new() { Fields = StaticVisualFields.LightEnabled }, hash),
            new(second, RenderContext.World, new() { ClearFields = StaticVisualFields.LightEnabled }, hash)]);
        string json = RenderPlacementPatchJson.Export(set);
        Assert.Equal(json, RenderPlacementPatchJson.Export(new(0, set.Rows.ToArray().Reverse())));
        var compiled = RenderPlacementPatchJson.Parse(json, _ => Block);
        var bytes = RenderMetadataFile.Encode(RenderPlacementPatchFile.Table(compiled));
        var copy = RenderPlacementPatchFile.Read(RenderPlacementPatchFile.Decode(bytes));
        Assert.Equal(json, RenderPlacementPatchJson.Export(copy));
        Assert.Equal(bytes, RenderMetadataFile.Encode(RenderPlacementPatchFile.Table(copy)));
        var table = RenderPlacementPatchFile.Table(copy);
        byte[] reversedRows = [..table.Rows[(int)table.Stride..], ..table.Rows[..(int)table.Stride]];
        Assert.Throws<InvalidDataException>(() => RenderPlacementPatchFile.Read(new(table.Family, table.Schema, table.Stride,
            table.SourceSetSha256, reversedRows, table.Dependencies, table.Arrays)));
        var source = new RenderMetadata([], [new RenderStaticRecord(42, RenderContext.World, new() { Fields = StaticVisualFields.LightEnabled, LightEnabled = true })], []);
        var metadata = new RenderMetadata(source, copy);
        Assert.False(metadata.ResolveStatic(42, 43, first).LightEnabled);
        Assert.Equal(StaticVisualFields.LightEnabled, metadata.ResolveStatic(42, 43, second).ClearFields);
        Assert.True(metadata.ResolveStatic(42, 43, default).LightEnabled);
        Assert.Equal(default, metadata.ResolveStatic(42, 43, first, RenderContext.Effect));
    }

    [Fact]
    public void Source_guard_and_missing_occurrence_are_rejected()
    {
        string hash = RenderPlacementSource.Hash(Block);
        var set = new RenderPlacementPatchSet(0, [new(new(0, 1, 2, 0, 42, 2), RenderContext.World, new() { ClearFields = StaticVisualFields.LightEnabled }, hash)]);
        Assert.Throws<InvalidDataException>(() => RenderPlacementPatchJson.Parse(RenderPlacementPatchJson.Export(set), _ => Block));
        var other = new BlockData(new LandCell[64], []);
        Assert.Throws<InvalidDataException>(() => RenderPlacementPatchJson.Parse(RenderPlacementPatchJson.Export(set), _ => other));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lowest_schema_preserves_every_static_field_and_clear(bool extended)
    {
        var key = new PlacementKey(0, 1, 2, 0, 42, 0);
        var facts = new StaticVisualFacts { Fields = extended ? StaticVisualFields.All : (StaticVisualFields)8191 };
        var set = new RenderPlacementPatchSet(0, [new(key, RenderContext.Effect, facts, RenderPlacementSource.Hash(Block))]);
        var table = RenderPlacementPatchFile.Table(set);
        Assert.Equal(extended ? 2 : 1, table.Schema);
        Assert.Equal(facts, RenderPlacementPatchFile.Read(RenderPlacementPatchFile.Decode(RenderMetadataFile.Encode(table))).Find(key, RenderContext.Effect));
        Assert.Equal(RenderPlacementPatchJson.Export(set), RenderPlacementPatchJson.Export(RenderPlacementPatchJson.Parse(RenderPlacementPatchJson.Export(set), _ => Block)));
    }

    [Theory]
    [InlineData("\"bogus\":1,")]
    [InlineData("\"x\":1,")]
    public void Strict_json_rejects_unknown_and_duplicate_keys(string addition)
    {
        var set = new RenderPlacementPatchSet(0, [new(new(0, 1, 2, 0, 42, 0), RenderContext.World,
            new() { ClearFields = StaticVisualFields.LightShape }, RenderPlacementSource.Hash(Block))]);
        string json = RenderPlacementPatchJson.Export(set).Replace("\"x\": 1", addition + "\"x\": 1");
        Assert.Throws<InvalidDataException>(() => RenderPlacementPatchJson.Parse(json, _ => Block));
    }

    [Fact]
    public void Binary_rejects_reordering_reserved_bytes_extra_guards_and_trailing_data()
    {
        var set = new RenderPlacementPatchSet(0, [new(new(0, 1, 2, 0, 42, 0), RenderContext.World,
            new() { Fields = StaticVisualFields.LightShape, LightShape = 7 }, RenderPlacementSource.Hash(Block))]);
        var table = RenderPlacementPatchFile.Table(set);
        var bytes = RenderMetadataFile.Encode(table);
        Assert.Throws<InvalidDataException>(() => RenderPlacementPatchFile.Decode([..bytes, 0]));
        var rows = table.Rows.ToArray(); rows[11] = 1;
        Assert.Throws<InvalidDataException>(() => RenderPlacementPatchFile.Read(new(table.Family, table.Schema, table.Stride, table.SourceSetSha256, rows, table.Dependencies, table.Arrays)));
        var extra = table.Dependencies.ToArray().Append(new RenderMetadataDependency(RenderDependencyKind.MapRegion, 1, new string('0', 64))).ToArray();
        Assert.Throws<InvalidDataException>(() => RenderPlacementPatchFile.Read(new(table.Family, table.Schema, table.Stride, table.SourceSetSha256, table.Rows, extra, table.Arrays)));
        Assert.Throws<InvalidDataException>(() => new RenderPlacementPatchSet(0, [set.Rows[0], set.Rows[0]]));
        Assert.Throws<InvalidDataException>(() => new RenderPlacementPatchSet(0, [set.Rows[0] with { Facts = default }]));
    }
}
