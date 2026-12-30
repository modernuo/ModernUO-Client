using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

/// <summary>The converter removes manifest.sig before it changes a pack's first file, and no manifest lists it.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class PackSignatureWriterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"uo_sig_listing_{Guid.NewGuid():N}");
    private readonly string _pack;

    public PackSignatureWriterTests()
    {
        _pack = Path.Combine(_root, "pack");
        Directory.CreateDirectory(_pack);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private void Sign() => File.WriteAllBytes(Path.Combine(_pack, PackSignature.FileName), [1, 2, 3]);

    private void AssertUnsignedAndUnlisted()
    {
        var files = ManifestFileIo.Read(Path.Combine(_pack, "manifest.json")).Files;
        files.Select(f => f.Path).Should().NotContain(PackSignature.FileName).And.NotBeEmpty();
        File.Exists(Path.Combine(_pack, PackSignature.FileName)).Should().BeFalse();
    }

    [Fact]
    public void The_render_items_command_does_not_list_the_signature()
    {
        Sign();
        RenderMetadataConvert.BuildItems(_pack, RenderMetadataConvert.PrepareItems(null));
        AssertUnsignedAndUnlisted();
    }

    [Fact]
    public void The_semantic_tables_do_not_list_the_signature()
    {
        Sign();
        RenderSemanticConvert.Build(_pack, [RenderSemanticConvert.Prepare("render-statics", null)]);
        AssertUnsignedAndUnlisted();
    }

    [Fact]
    public void The_placement_tables_do_not_list_the_signature()
    {
        string input = Path.Combine(_root, "input");
        Directory.CreateDirectory(input);
        File.WriteAllText(Path.Combine(input, "groups.json"), RenderPlacementBehaviorTests.Groups);
        Sign();
        RenderPlacementConvert.Run(_pack, input, true, false, true);
        AssertUnsignedAndUnlisted();
    }

    [Fact]
    public void A_signature_name_in_a_subfolder_is_an_ordinary_file()
    {
        Directory.CreateDirectory(Path.Combine(_pack, "render"));
        File.WriteAllBytes(Path.Combine(_pack, "render", PackSignature.FileName), [4]);

        RenderSemanticConvert.Build(_pack, [RenderSemanticConvert.Prepare("render-statics", null)]);

        ManifestFileIo.Read(Path.Combine(_pack, "manifest.json")).Files.Select(f => f.Path).Should().Contain("render/manifest.sig");
    }

    [Theory]
    [InlineData("layers")]
    [InlineData("items")]
    [InlineData("statics")]
    [InlineData("groups")]
    public void No_listing_takes_a_file_that_is_no_part_of_a_pack(string writer)
    {
        string[] ignored = ["desktop.ini", "render/Thumbs.db", ".DS_Store"];
        Directory.CreateDirectory(Path.Combine(_pack, "render"));
        foreach (string file in ignored) File.WriteAllBytes(Path.Combine(_pack, file), [1]);
        File.WriteAllBytes(Path.Combine(_pack, "render", "manifest.json"), [1]); // only the root's is the manifest

        switch (writer)
        {
            case "layers":
                ConverterCommand.Run("--uo", Client(), "--client-version", "7.0.50.0", "--out", _pack, "--debug", Path.Combine(_root, "debug"),
                    "--only", "layers").Should().Be(0);
                break;
            case "items": RenderMetadataConvert.BuildItems(_pack, RenderMetadataConvert.PrepareItems(null)); break;
            case "statics": RenderSemanticConvert.Build(_pack, [RenderSemanticConvert.Prepare("render-statics", null)]); break;
            default:
                string input = Path.Combine(_root, "input");
                Directory.CreateDirectory(input);
                File.WriteAllText(Path.Combine(input, "groups.json"), RenderPlacementBehaviorTests.Groups);
                RenderPlacementConvert.Run(_pack, input, true, false, true);
                break;
        }

        ManifestFileIo.Read(Path.Combine(_pack, "manifest.json")).Files.Select(f => f.Path)
            .Should().Contain("render/manifest.json").And.NotContain(ignored).And.NotContain("manifest.json");
    }

    /// <summary>A folder in an output's place stops the run at that file.</summary>
    private void Block(string relative) => Directory.CreateDirectory(Path.Combine(_pack, relative));

    private void AssertUnsignedAfterFailure(Action run)
    {
        Sign();
        Record.Exception(run).Should().NotBeNull();
        File.Exists(Path.Combine(_pack, PackSignature.FileName)).Should().BeFalse();
    }

    [Fact]
    public void A_stopped_render_items_command_leaves_no_signature()
    {
        Block(RenderMetadataFile.ItemsFileName);
        AssertUnsignedAfterFailure(() => RenderMetadataConvert.BuildItems(_pack, RenderMetadataConvert.PrepareItems(null)));
    }

    [Fact]
    public void A_stopped_semantic_build_leaves_no_signature()
    {
        Block(RenderSemanticConvert.PathOf(RenderMetadataFamily.Statics));
        AssertUnsignedAfterFailure(() => RenderSemanticConvert.Build(_pack,
            [RenderSemanticConvert.Prepare("render-items", null), RenderSemanticConvert.Prepare("render-statics", null)]));
    }

    [Fact]
    public void A_stopped_placement_build_leaves_no_signature()
    {
        string input = Path.Combine(_root, "input");
        Directory.CreateDirectory(input);
        File.WriteAllText(Path.Combine(input, "groups.json"), RenderPlacementBehaviorTests.Groups);
        Block("render/groups.bin");
        AssertUnsignedAfterFailure(() => RenderPlacementConvert.Run(_pack, input, true, false, true));
    }

    [Fact]
    public void A_stopped_pose_build_leaves_no_signature()
    {
        var source = new RenderPoseContent([]);
        var bundle = RenderPoseJson.Compile(RenderPoseJson.EmptyPoses, RenderPoseJson.EmptyProfiles, source);
        Block(RenderPoseFile.PosesPath);
        AssertUnsignedAfterFailure(() => RenderPoseConvert.Build(_pack, bundle, source));
    }

    private RenderMetadataTable Clips()
    {
        const string profiles = """{"renderMetadata":1,"kind":"profiles","profiles":[{"name":"counter","status":"reviewed","footprint":[[0,0],[128,0],[128,128],[0,128]]}]}""";
        var source = new RenderPoseContent([]);
        RenderPoseConvert.Build(_pack, RenderPoseJson.Compile(RenderPoseJson.EmptyPoses, profiles, source), source);
        return RenderClipJson.Parse("""{"renderMetadata":1,"kind":"clips","records":[{"graphic":42,"profile":"counter","cover":[0,40]}]}""",
            RenderClipConvert.ReadProfiles(_pack, ManifestFileIo.Read(Path.Combine(_pack, "manifest.json"))));
    }

    [Fact]
    public void A_stopped_clip_build_leaves_no_signature()
    {
        var clips = Clips();
        Block(RenderClipFile.FileName);
        AssertUnsignedAfterFailure(() => RenderClipConvert.Build(_pack, clips));
    }

    /// <summary>Signs the pack and adds the signature to the manifest's files, as a writer of an earlier build could.</summary>
    private void SignAndList()
    {
        Sign();
        string path = Path.Combine(_pack, "manifest.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        json["files"]!.AsArray().Add(new System.Text.Json.Nodes.JsonObject
        {
            ["path"] = PackSignature.FileName, ["size"] = 3,
            ["sha256"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(new byte[] { 1, 2, 3 })),
        });
        File.WriteAllText(path, json.ToJsonString());
    }

    [Fact]
    public void A_clip_build_drops_a_listed_signature()
    {
        var clips = Clips();
        SignAndList();

        RenderClipConvert.Build(_pack, clips);

        AssertUnsignedAndUnlisted();
        RenderClipConvert.Verify(_pack);
    }

    [Fact]
    public void A_pose_build_drops_a_listed_signature()
    {
        var source = new RenderPoseContent([]);
        var bundle = RenderPoseJson.Compile(RenderPoseJson.EmptyPoses, RenderPoseJson.EmptyProfiles, source);
        RenderPoseConvert.Build(_pack, bundle, source);
        SignAndList();

        RenderPoseConvert.Build(_pack, bundle, source);

        AssertUnsignedAndUnlisted();
    }

    [Fact]
    public void A_stopped_placement_patch_build_leaves_no_signature()
    {
        string input = PatchInput();
        Block(RenderPlacementPatchFile.FileName(0));
        AssertUnsignedAfterFailure(() => RenderPlacementPatchConvert.Run(_pack, input, true));
    }

    [Fact]
    public void A_placement_patch_build_drops_a_listed_signature()
    {
        string input = PatchInput();
        SignAndList();

        RenderPlacementPatchConvert.Run(_pack, input, true);

        AssertUnsignedAndUnlisted();
    }

    private string PatchInput()
    {
        var block = new BlockData(new LandCell[64], [new StaticCell { X = 1, Y = 2, Graphic = 42 }]);
        string input = Path.Combine(_root, "input");
        Directory.CreateDirectory(Path.Combine(input, "placement-patches"));
        ManifestFileIo.Write(Path.Combine(_pack, "manifest.json"), new Manifest { Facets = [new() { Index = 0, Width = 8, Height = 8, BlocksX = 1, BlocksY = 1, RegionBlocks = 64 }] });
        RegionFile.Write(Path.Combine(_pack, "map/0/r_0_0.bin"), new RegionHeader { Facet = 0, BlocksW = 1, BlocksH = 1 }, [block]);
        RenderMetadataConvert.BuildItems(_pack, RenderMetadataConvert.PrepareItems(null));
        File.WriteAllText(Path.Combine(input, "placement-patches/0.json"), RenderPlacementPatchJson.Export(new(0, [new(new(0, 1, 2, 0, 42, 0),
            RenderContext.World, new() { Fields = StaticVisualFields.LightEnabled }, RenderPlacementSource.Hash(block))])));
        return input;
    }

    [Fact]
    public void A_stopped_conversion_leaves_no_signature()
    {
        string uo = Client();
        Block(LightClassFile.FileName);
        AssertUnsignedAfterFailure(() => ConverterCommand.Run("--uo", uo, "--client-version", "7.0.50.0", "--out", _pack,
            "--debug", Path.Combine(_root, "debug"), "--only", "layers,lightclass").Should().Be(0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_conversion_with_refused_map_options_keeps_the_signature(bool mapsOnly)
    {
        string uo = Client();
        ManifestFileIo.Write(Path.Combine(_pack, "manifest.json"), new Manifest());
        Sign();
        string[] stages = mapsOnly ? ["--only", "maps"] : ["--no-anims"];

        ConverterCommand.Run(["--uo", uo, "--client-version", "7.0.50.0", "--out", _pack, "--debug", Path.Combine(_root, "debug"),
            "--regions", "1", "--facet-base", "1=0", .. stages]).Should().Be(1);

        File.Exists(Path.Combine(_pack, PackSignature.FileName)).Should().BeTrue();
        File.Exists(Path.Combine(_pack, "manifest.json")).Should().BeTrue("nothing was cleared");
    }

    [Fact]
    public void The_conversion_does_not_list_the_signature()
    {
        string uo = Client();
        Sign();

        ConverterCommand.Run("--uo", uo, "--client-version", "7.0.50.0", "--out", _pack, "--debug", Path.Combine(_root, "debug"), "--only", "layers")
                        .Should().Be(0);

        AssertUnsignedAndUnlisted();
    }

    private string Client()
    {
        // The least client folder a run that converts only the layer rules loads: empty tables.
        string uo = Path.Combine(_root, "uo");
        Directory.CreateDirectory(uo);
        void Source(string name, int size) => File.WriteAllBytes(Path.Combine(uo, name), new byte[size]);
        Source("tiledata.mul", 512 * 964 + 2048 * 1316);
        Source("art.mul", 16);
        File.WriteAllBytes(Path.Combine(uo, "artidx.mul"), Enumerable.Repeat((byte)0xFF, 12 * 0x14000).ToArray());
        Source("hues.mul", 708 * 375);
        Source("radarcol.mul", 0x28000);
        Source("texmaps.mul", 0x10000);
        Source("texidx.mul", 0x10000);
        return uo;
    }
}
