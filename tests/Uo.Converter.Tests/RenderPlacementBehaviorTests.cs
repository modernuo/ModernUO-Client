using System;
using System.IO;
using System.Linq;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPlacementBehaviorTests
{
    public const string Groups = """{"renderMetadata":1,"kind":"groups","records":[{"id":7,"members":[{"graphic":"0x100","x":0,"y":0,"z":0,"role":"component","socket":0},{"graphic":256,"x":1,"y":0,"z":0,"role":"roof","socket":9}]}]}""";
    public static BlockData Block(params StaticCell[] statics) => new(new LandCell[64], statics);
    public static StaticCell Cell(byte x, ushort hue = 0) => new() { Graphic = 256, X = x, Hue = hue };
    public static string Input(BlockData block, uint occurrence = 0, ushort x = 0, uint member = 0, uint group = 12) =>
        $$"""{"renderMetadata":1,"kind":"placements","facet":0,"records":[{"x":{{x}},"y":0,"z":0,"graphic":256,"occurrence":{{occurrence}},"blockSha256":"{{RenderPlacementSource.Hash(block)}}","group":{{group}},"template":7,"member":{{member}}}]}""";

    [Fact]
    public void Identical_occurrences_are_distinct_and_hue_is_only_a_guard()
    {
        var b = Block(Cell(0, 4), Cell(0, 4));
        var groups = RenderGroupJson.Parse(Groups);
        var a = RenderPlacementJson.Parse(Input(b), groups, _ => b);
        var second = RenderPlacementJson.Parse(Input(b, 1), groups, _ => b);
        Assert.NotEqual(a.Records[0].Key, second.Records[0].Key);
        Assert.Equal(RenderPlacementSource.Hash(b), RenderPlacementSource.Hash(Block(b.Statics.Reverse().ToArray())));
        Assert.Throws<InvalidDataException>(() => RenderPlacementJson.Parse(Input(b), groups, _ => Block(Cell(0, 5), Cell(0, 4))));
    }

    [Fact]
    public void Missing_target_and_changed_source_order_are_rejected()
    {
        var b = Block(Cell(0), Cell(1));
        var groups = RenderGroupJson.Parse(Groups);
        Assert.Throws<InvalidDataException>(() => RenderPlacementJson.Parse(Input(b, 1), groups, _ => b));
        Assert.Throws<InvalidDataException>(() => RenderPlacementJson.Parse(Input(b), groups, _ => Block(Cell(1), Cell(0))));
        Assert.Throws<InvalidDataException>(() => RenderPlacementJson.Parse(Input(b), groups, _ => default));
    }

    [Fact]
    public void Binary_roundtrip_is_deterministic_and_has_no_dense_map_copy()
    {
        var groups = RenderGroupJson.Parse(Groups);
        var b = Block(Cell(0));
        var set = RenderPlacementJson.Parse(Input(b), groups, _ => b);
        var table = RenderPlacementFile.Table(set);
        Assert.Equal(32U, table.Stride);
        Assert.Equal(32, table.Rows.Length);
        byte[] bytes = RenderMetadataFile.Encode(table);
        Assert.Equal(bytes, RenderMetadataFile.Encode(RenderPlacementFile.Table(set)));
        Assert.True(bytes.Length < 512);
        var read = RenderPlacementFile.Read(RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Placements, 1, 32), groups);
        Assert.Equal(set.Records[0], read.Records[0]);
        byte[] groupBytes = RenderMetadataFile.Encode(RenderGroupFile.Table(groups));
        var loaded = RenderGroupFile.Read(RenderMetadataFile.Decode(groupBytes, RenderMetadataFamily.Groups, 1, 12));
        Assert.Equal(groups.Find(7)!.Members.ToArray(), loaded.Find(7)!.Members.ToArray());
    }

    [Theory]
    [InlineData("\"serial\":1,")]
    [InlineData("\"facet\":1,")]
    [InlineData("\"x\":0,")]
    public void Unknown_or_duplicate_fields_are_rejected(string extra)
    {
        var b = Block(Cell(0));
        string text = Input(b).Replace("\"x\":0,", extra + "\"x\":0,");
        Assert.Throws<InvalidDataException>(() => RenderPlacementJson.Parse(text, RenderGroupJson.Parse(Groups), _ => b));
    }

    [Fact]
    public void Template_caps_duplicates_and_bad_members_are_rejected()
    {
        Assert.Throws<InvalidDataException>(() => RenderGroupJson.Parse(Groups.Replace("\"socket\":9", "\"socket\":9,\"serial\":1")));
        Assert.Throws<InvalidDataException>(() => new RenderGroupTemplate(1, Enumerable.Repeat(new RenderGroupMember(1, 0, 0, 0, RenderGroupRole.Component, 0), 1025)));
        var b = Block(Cell(0));
        Assert.Throws<InvalidDataException>(() => RenderPlacementJson.Parse(Input(b, member: 2), RenderGroupJson.Parse(Groups), _ => b));
        Assert.Throws<InvalidDataException>(() => RenderPlacementJson.Parse(Input(b).Replace("\"template\":7", "\"template\":8"), RenderGroupJson.Parse(Groups), _ => b));
    }

    [Fact]
    public void Corrupt_payloads_are_bounded_and_rejected()
    {
        var groups = RenderGroupJson.Parse(Groups);
        var set = RenderPlacementJson.Parse(Input(Block(Cell(0))), groups, _ => Block(Cell(0)));
        byte[] bytes = RenderMetadataFile.Encode(RenderPlacementFile.Table(set));
        for (int i = 0; i < bytes.Length; i++)
        {
            byte[] truncated = bytes[..i];
            Assert.Throws<InvalidDataException>(() => RenderMetadataFile.Decode(truncated, RenderMetadataFamily.Placements, 1, 32));
        }
        bytes[^1] = 1;
        Assert.Throws<InvalidDataException>(() => RenderPlacementFile.Read(RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Placements, 1, 32), groups));
    }

    [Fact]
    public void Template_export_and_sparse_export_roundtrip_without_authoring_order_or_padding_identity()
    {
        var groups = RenderGroupJson.Parse(Groups);
        Assert.Equal(groups.Sha256, RenderGroupJson.Parse(RenderGroupJson.Export(groups)).Sha256);
        var b = Block(Cell(0));
        string hash = RenderPlacementSource.Hash(b);
        b.Land[0].Pad = 99; b.Statics[0].Pad = 88;
        Assert.Equal(hash, RenderPlacementSource.Hash(b));
        var a = RenderPlacementJson.Parse(Input(b), groups, _ => b);
        var c = RenderPlacementJson.Parse(RenderPlacementJson.Export(a), groups, _ => b);
        Assert.Equal(RenderMetadataFile.Encode(RenderPlacementFile.Table(a)), RenderMetadataFile.Encode(RenderPlacementFile.Table(c)));
        b.Land[0].Z = 1;
        Assert.NotEqual(hash, RenderPlacementSource.Hash(b));
    }

    [Fact]
    public void Member_limit_and_group_geometry_are_validated()
    {
        var m = new RenderGroupMember(256, 0, 0, 0, RenderGroupRole.Component, 0);
        Assert.Equal(1024, new RenderGroupTemplate(1, Enumerable.Repeat(m, 1024)).Members.Length);
        var groups = RenderGroupJson.Parse(Groups);
        var b = Block(Cell(0));
        var row = RenderPlacementJson.Parse(Input(b), groups, _ => b).Records[0];
        Assert.Throws<InvalidDataException>(() => new RenderPlacementSet(0, groups, new[] { row, row }));
        Assert.Throws<InvalidDataException>(() => new RenderPlacementSet(1, groups, new[] { row }));
        Assert.Throws<InvalidDataException>(() => new RenderPlacementSet(0, groups, new[] { row, row with { Key = new PlacementKey(0, 2, 0, 0, 256, 0), Member = 1 } }));
        Assert.Equal((ushort)0, default(PlacementKey).Schema);
    }

    [Fact]
    public void Every_group_payload_byte_mutation_is_rejected_or_changes_only_valid_semantics()
    {
        var table = RenderGroupFile.Table(RenderGroupJson.Parse(Groups));
        for (int i = 0; i < table.Rows.Length; i++)
        {
            byte[] rows = table.Rows.ToArray(); rows[i] ^= 0x80;
            Assert.Throws<InvalidDataException>(() => RenderGroupFile.Read(new RenderMetadataTable(RenderMetadataFamily.Groups, 1, 12, table.SourceSetSha256, rows, [], table.Arrays)));
        }
        for (int i = 0; i < table.Arrays.Length; i++)
        {
            byte[] arrays = table.Arrays.ToArray(); arrays[i] ^= 0x80;
            Assert.Throws<InvalidDataException>(() => RenderGroupFile.Read(new RenderMetadataTable(RenderMetadataFamily.Groups, 1, 12, table.SourceSetSha256, table.Rows, [], arrays)));
        }
    }
}
