using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderMetadataBuildTests
{
    private static readonly string EvidenceRoot = Path.Combine(Path.GetTempPath(), "cuo-render-metadata-tests");

    private static RenderMetadataTable Seed(bool variants)
    {
        if (variants) return RenderMetadataConvert.PrepareItems(null);
        var mounts = new RenderMetadata(RenderMetadataConvert.DefaultItems().Items.ToArray().Where(row => row.Facts.HasMountBody));
        return RenderMetadataJson.Parse(RenderMetadataJson.Export(mounts));
    }

    private static (int Code, string Output) Cli(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(RenderMetadataConvert).Assembly.Location);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000)) { process.Kill(true); throw new TimeoutException("converter CLI"); }
        return (process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
    }

    [Fact]
    public void Export_partial_build_and_verify_need_no_install_and_preserve_unrelated_files()
    {
        string root = Path.Combine(EvidenceRoot, Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root, "input"), pack = Path.Combine(root, "pack");
        try
        {
            var export = Cli("--uo", Path.Combine(root, "no-install"), "--export-render-metadata", input);
            export.Code.Should().Be(0, export.Output);
            Directory.CreateDirectory(pack);
            File.WriteAllBytes(Path.Combine(pack, "unrelated.bin"), [12, 34]);
            File.WriteAllText(Path.Combine(input, "items.json"), """{"renderMetadata":1,"kind":"items","records":[{"graphic":42,"mount":{"mode":"explicit","body":123},"riderOffsetY":0}]}""");
            var build = Cli("--uo", Path.Combine(root, "no-install"), "--only", "render-items", "--out", pack, "--render-metadata", input);
            build.Code.Should().Be(0, build.Output);
            File.ReadAllBytes(Path.Combine(pack, "unrelated.bin")).Should().Equal(12, 34);
            var facts = RenderMetadataFile.LoadItems(Path.Combine(pack, RenderMetadataFile.ItemsFileName), out var reason);
            reason.Should().BeNull();
            facts.ResolveItem(42).Body.Should().Be(123);
            var verify = Cli("--only", "render-items", "--out", pack, "--verify-only", "--render-metadata", input);
            verify.Code.Should().Be(0, verify.Output);
            Cli("--only", "render-items", "--out", pack, "--verify-only").Code.Should().Be(0);
            var before = Snapshot(pack);
            File.WriteAllText(Path.Combine(input, "items.json"), """{"renderMetadata":1,"kind":"items","records":[{"graphic":42,"riderOffsetY":1}]}""");
            Cli("--only", "render-items", "--out", pack, "--verify-only", "--render-metadata", input).Code.Should().NotBe(0);
            Snapshot(pack).Should().BeEquivalentTo(before);
            File.WriteAllText(Path.Combine(input, "items.json"), "{bad");
            Cli("--only", "render-items", "--out", pack, "--render-metadata", input).Code.Should().NotBe(0);
            Snapshot(pack).Should().BeEquivalentTo(before);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static Dictionary<string, string> Snapshot(string path) => Directory.GetFiles(path, "*", SearchOption.AllDirectories)
        .ToDictionary(p => Path.GetRelativePath(path, p), p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));

    [Fact]
    public void Every_frozen_mount_and_ethereal_exception_matches_legacy_with_and_without_tile_anim_id()
    {
        var metadata = RenderMetadataFile.ReadItems(RenderMetadataConvert.PrepareItems(null));
        metadata.Items.ToArray().Count(row => row.Facts.HasMountBody).Should().Be(FrozenMountItems.Rows.Length);
        foreach (var row in FrozenMountItems.Rows)
        {
            var facts = metadata.ResolveItem(row.Item);
            facts.Body.Should().Be(row.Body);
            facts.RiderOffsetY.Should().Be(row.Offset);
            facts.HasMountBody.Should().BeTrue();
            facts.HasRiderOffsetY.Should().BeTrue();
            foreach (ushort anim in new ushort[] { 0, 1234, ushort.MaxValue })
            {
                bool ethereal = row.Item is 0x3E9B or 0x3E9C or 0x3E9D;
                ushort expected = ethereal || anim == 0 ? row.Body : anim;
                ushort selected = facts.MountMode == MountBodyMode.Explicit || anim == 0 ? facts.Body : anim;
                selected.Should().Be(expected);
                MountTable.MountBody(row.Item, anim).Should().Be(expected);
            }
        }
        // These are deliberately absent. The shared consumer must retain the exact legacy fallback.
        foreach (ushort item in new ushort[] { 0x3E96, 0x1234, 0, ushort.MaxValue })
        {
            metadata.ResolveItem(item).Should().Be(default(ItemVisualFacts));
            MountTable.MountBody(item, 0).Should().Be(item);
            MountTable.MountBody(item, 456).Should().Be(456);
            MountTable.OffsetY(item).Should().Be(0);
        }
        new MountSeat(0, true).RiderOffset(0x3EB4).Should().Be(0);
        new MountSeat(0, false).RiderOffset(0x3EB4).Should().Be(-9);
    }

    [Theory]
    [InlineData("{\"kind\":\"bodyContent\",\"id\":200,\"sha256\":\"bad\"}")]
    [InlineData("{\"kind\":\"bodyContent\",\"id\":200,\"sha256\":null}")]
    [InlineData("{\"kind\":\"bodyContent\",\"id\":-1,\"sha256\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}")]
    [InlineData("{\"kind\":\"path\",\"id\":200,\"sha256\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}")]
    public void Malformed_dependency_input_does_not_touch_existing_pack(string dependency)
    {
        string pack = Path.Combine(EvidenceRoot, Guid.NewGuid().ToString("N"));
        try
        {
            RenderMetadataConvert.BuildItems(pack, RenderMetadataConvert.PrepareItems(null));
            var before = Snapshot(pack);
            Assert.Throws<InvalidDataException>(() => RenderMetadataConvert.BuildItems(pack,
                RenderMetadataJson.Parse("{\"renderMetadata\":1,\"kind\":\"items\",\"records\":[],\"dependencies\":[" + dependency + "]}")));
            Snapshot(pack).Should().BeEquivalentTo(before);
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_dependency_is_rejected_before_any_pack_write(bool variants)
    {
        string pack = Path.Combine(EvidenceRoot, Guid.NewGuid().ToString("N"));
        try
        {
            var seed = Seed(variants);
            RenderMetadataConvert.BuildItems(pack, seed);
            var before = Snapshot(pack);
            var dep = new RenderMetadataTable(seed.Family, seed.Schema, seed.Stride, seed.SourceSetSha256, seed.Rows,
                [new RenderMetadataDependency(RenderDependencyKind.BodyContent, 200, new string('b', 64))], seed.Arrays);
            Assert.Throws<InvalidDataException>(() => RenderMetadataConvert.BuildItems(pack, dep, (_, _) => new string('c', 64)));
            Snapshot(pack).Should().BeEquivalentTo(before);
            RenderMetadataConvert.BuildItems(pack, dep, (_, _) => new string('b', 64));
            RenderMetadataConvert.VerifyItems(pack, dep, (_, _) => new string('b', 64));
            Assert.Throws<InvalidDataException>(() => RenderMetadataConvert.VerifyItems(pack, dep, (_, _) => new string('c', 64)));
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Atlas_only_repack_preserves_semantic_identity_and_manifest_has_no_authoring_paths(bool variants)
    {
        string pack = Path.Combine(EvidenceRoot, Guid.NewGuid().ToString("N"));
        try
        {
            RenderMetadataConvert.BuildItems(pack, Seed(variants));
            byte[] original = File.ReadAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName));
            Directory.CreateDirectory(Path.Combine(pack, "art"));
            File.WriteAllBytes(Path.Combine(pack, "art", "page_0000.bin"), [1, 2, 3]);
            RenderMetadataConvert.BuildItems(pack, Seed(variants));
            File.ReadAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName)).Should().Equal(original);
            File.WriteAllBytes(Path.Combine(pack, "art", "page_0000.bin"), [4, 5]);
            RenderMetadataConvert.BuildItems(pack, Seed(variants));
            File.ReadAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName)).Should().Equal(original);
            var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
            manifest.RenderMetadata.Should().ContainSingle();
            manifest.Files.Should().Contain(f => f.Path == "art/page_0000.bin" && f.Size == 2);
            File.ReadAllText(Path.Combine(pack, "manifest.json")).Should().NotContain(pack).And.NotContain("items.json");
            RenderMetadataConvert.VerifyItems(pack);
            manifest.RenderMetadata![0].Schema = (ushort)(variants ? 3 : 2);
            ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), manifest);
            Assert.Throws<InvalidDataException>(() => RenderMetadataConvert.VerifyItems(pack));
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }

    [Theory]
    [InlineData("version")]
    [InlineData("fileHash")]
    [InlineData("fileSize")]
    [InlineData("missingFile")]
    [InlineData("duplicateFile")]
    [InlineData("bodies")]
    public void Install_free_verify_enforces_the_existing_manifest_contract(string defect)
    {
        string pack = Path.Combine(EvidenceRoot, Guid.NewGuid().ToString("N"));
        try
        {
            RenderMetadataConvert.BuildItems(pack, RenderMetadataConvert.PrepareItems(null));
            string path = Path.Combine(pack, "manifest.json");
            var manifest = ManifestFileIo.Read(path);
            switch (defect)
            {
                case "version": manifest.Version = 99; break;
                case "fileHash": manifest.Files[0].Sha256 = new string('0', 64); break;
                case "fileSize": manifest.Files[0].Size++; break;
                case "missingFile": manifest.Files.Clear(); break;
                case "duplicateFile": manifest.Files.Add(manifest.Files[0]); break;
                case "bodies": manifest.Bodies = new BodyChoicesRecord { Policy = 99 }; break;
            }
            ManifestFileIo.Write(path, manifest);
            var verify = Cli("--out", pack, "--only", "render-items", "--verify-only");
            verify.Code.Should().NotBe(0, $"manifest defect {defect} must fail verification");
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }

    [Fact]
    public void Unsupported_preserved_body_choices_fail_before_metadata_writes()
    {
        string pack = Path.Combine(EvidenceRoot, Guid.NewGuid().ToString("N"));
        try
        {
            RenderMetadataConvert.BuildItems(pack, RenderMetadataConvert.PrepareItems(null));
            string path = Path.Combine(pack, "manifest.json");
            var manifest = ManifestFileIo.Read(path);
            manifest.Bodies = new BodyChoicesRecord { Policy = 99 };
            ManifestFileIo.Write(path, manifest);
            var before = Snapshot(pack);
            var build = Cli("--out", pack, "--only", "render-items");
            build.Code.Should().NotBe(0);
            Snapshot(pack).Should().BeEquivalentTo(before);
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Uppercase_dependency_digest_round_trips_through_binary_and_manifest(bool variants)
    {
        string pack = Path.Combine(EvidenceRoot, Guid.NewGuid().ToString("N"));
        try
        {
            var seed = Seed(variants);
            var table = new RenderMetadataTable(seed.Family, seed.Schema, seed.Stride, seed.SourceSetSha256, seed.Rows,
                [new RenderMetadataDependency(RenderDependencyKind.BodyContent, 200, new string('B', 64))], seed.Arrays);
            RenderMetadataConvert.BuildItems(pack, table, (_, _) => new string('b', 64));
            RenderMetadataConvert.VerifyItems(pack, table, (_, _) => new string('b', 64));
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }

    [Theory]
    [InlineData("nullDescriptor")]
    [InlineData("nullDependencies")]
    [InlineData("badDependencyHash")]
    public void Malformed_existing_descriptors_are_rejected_before_replacing_items(string defect)
    {
        string pack = Path.Combine(EvidenceRoot, Guid.NewGuid().ToString("N"));
        try
        {
            RenderMetadataConvert.BuildItems(pack, RenderMetadataConvert.PrepareItems(null));
            string path = Path.Combine(pack, "manifest.json");
            var manifest = ManifestFileIo.Read(path);
            var descriptor = manifest.RenderMetadata![0];
            switch (defect)
            {
                case "nullDescriptor": manifest.RenderMetadata.Add(null!); break;
                case "nullDependencies": descriptor.Dependencies = null!; break;
                case "badDependencyHash": descriptor.Dependencies.Add(new(RenderDependencyKind.BodyContent, 200, "bad")); break;
            }
            ManifestFileIo.Write(path, manifest);
            var before = Snapshot(pack);
            var changed = RenderMetadataJson.Parse("""{"renderMetadata":1,"kind":"items","records":[{"graphic":42,"riderOffsetY":1}]}""", RenderMetadataConvert.DefaultItems());
            Assert.Throws<InvalidDataException>(() => RenderMetadataConvert.BuildItems(pack, changed));
            Snapshot(pack).Should().BeEquivalentTo(before);
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }
    [Fact]
    public void Optional_metadata_foundation_is_available_without_a_client()
    {
        typeof(MountTable).Assembly.GetType("Uo.Pack.RenderMetadata").Should().NotBeNull();
    }
}

// Frozen independently from the pre-migration table at 626f1ed9d; never regenerate from converter output.
internal static class FrozenMountItems
{
    internal static readonly (ushort Item, ushort Body, sbyte Offset)[] Rows =
    [
        (0x3E90, 0x0114, 0),
        (0x3E91, 0x0115, 0),
        (0x3E92, 0x011C, 0),
        (0x3E94, 0x00F3, 0),
        (0x3E95, 0x00A9, 0),
        (0x3E97, 0x00C3, 0),
        (0x3E98, 0x00C2, 0),
        (0x3E9A, 0x00C1, 0),
        (0x3E9B, 0x00C0, -9),
        (0x3E9D, 0x00C0, -9),
        (0x3E9C, 0x00BF, 0),
        (0x3E9E, 0x00BE, 0),
        (0x3EA0, 0x00E2, 0),
        (0x3EA1, 0x00E4, 0),
        (0x3EA2, 0x00CC, 0),
        (0x3EA3, 0x00D2, 0),
        (0x3EA4, 0x00DA, 0),
        (0x3EA5, 0x00DB, 0),
        (0x3EA6, 0x00DC, 0),
        (0x3EA7, 0x0074, 0),
        (0x3EA8, 0x0075, 0),
        (0x3EA9, 0x0072, 0),
        (0x3EAA, 0x0073, 0),
        (0x3EAB, 0x00AA, 0),
        (0x3EAC, 0x00AB, 0),
        (0x3EAD, 0x0084, 0),
        (0x3EAF, 0x0078, 0),
        (0x3EB0, 0x0079, 0),
        (0x3EB1, 0x0077, 0),
        (0x3EB2, 0x0076, 0),
        (0x3EB3, 0x0090, 0),
        (0x3EB4, 0x007A, -9),
        (0x3EB5, 0x00B1, 0),
        (0x3EB6, 0x00B2, 0),
        (0x3EB7, 0x00B3, 0),
        (0x3EB8, 0x00BC, 0),
        (0x3EBA, 0x00BB, 0),
        (0x3EBB, 0x0319, -9),
        (0x3EBC, 0x0317, 0),
        (0x3EBD, 0x031A, 0),
        (0x3EBE, 0x031F, 0),
        (0x3EC3, 0x02D4, 0),
        (0x3ECE, 0x059A, 0),
        (0x3EC5, 0x00D5, 0),
        (0x3F3A, 0x00D5, 0),
        (0x3EC6, 0x01B0, 9),
        (0x3EC7, 0x04E6, 18),
        (0x3EC8, 0x04E7, 18),
        (0x3EC9, 0x042D, 3),
        (0x3ECA, 0x0579, 9),
        (0x3ECC, 0x0582, 0),
        (0x3ED1, 0x05E6, 0),
        (0x3ECB, 0x057F, 0),
        (0x3ED0, 0x05A1, 18),
        (0x3ED2, 0x05F6, 9),
        (0x3ECD, 0x0580, 0),
        (0x3ECF, 0x05A0, 9),
        (0x3ED3, 0x05F7, 18),
        (0x3ED4, 0x060A, 0),
        (0x3ED5, 0x060B, 0),
        (0x3ED6, 0x060C, 0),
        (0x3ED7, 0x060D, 0),
        (0x3ED8, 0x060F, 0),
        (0x3ED9, 0x0610, 0),
        (0x3EDA, 0x0590, 9),
        (0x3EDB, 0x0611, 12),
        (0x3EDC, 0x0666, 12),
        (0x3EDD, 0x0581, 0),
        (0x3EDE, 0x0673, -10),
        (0x3EDF, 0x0674, -10),
        (0x3EE0, 0x0675, -10),
        (0x3EE1, 0x0678, -10),
        (0x3EE2, 0x0679, -10),
        (0x3EE4, 0x06C1, -4),
    ];
}
