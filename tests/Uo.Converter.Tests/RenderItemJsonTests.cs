using FluentAssertions;
using System.Security.Cryptography;
using System.Text;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderItemJsonTests
{
    [Fact]
    public void Semantic_source_hash_has_a_platform_independent_canonical_encoding()
    {
        var table = RenderMetadataJson.Parse("""{"renderMetadata":1,"kind":"items","records":[{"graphic":1,"riderOffsetY":0}]}""");
        string canonical = string.Join("\n", new[]
        {
            "{", "  \"renderMetadata\": 1,", "  \"kind\": \"items\",", "  \"dependencies\": [],", "  \"records\": [",
            "    {", "      \"graphic\": \"0x0001\",", "      \"riderOffsetY\": 0", "    }", "  ]", "}", "",
        });
        table.SourceSetSha256.Should().Be(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))));
    }

    [Fact]
    public void Default_export_import_retains_every_semantic_row()
    {
        var seed = RenderMetadataConvert.DefaultItems();
        var compiled = RenderMetadataJson.Parse(RenderMetadataJson.Export(seed));
        RenderMetadataFile.ReadItems(compiled).Items.ToArray().Should().Equal(seed.Items.ToArray());
        RenderMetadataJson.Export(RenderMetadataFile.ReadItems(compiled)).Should().Be(RenderMetadataJson.Export(seed));
    }

    [Fact]
    public void Merge_changes_only_present_fields_and_clear_reveals_fallback()
    {
        var table = RenderMetadataJson.Parse("""
            {"renderMetadata":1,"kind":"items","records":[
              {"graphic":"0x3EB4","riderOffsetY":0},
              {"graphic":"0x3E9B","mount":{"mode":"none"},"clear":["riderOffsetY"]},
              {"graphic":42,"mount":{"mode":"explicit","body":0}}
            ]}
            """, RenderMetadataConvert.DefaultItems());
        var rows = RenderMetadataFile.ReadItems(table);
        rows.ResolveItem(0x3EB4).Should().Be(new ItemVisualFacts(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY, MountBodyMode.TileAnimId, 0x7A, 0));
        rows.ResolveItem(0x3E9B).HasMountBody.Should().BeTrue();
        rows.ResolveItem(0x3E9B).MountMode.Should().Be(MountBodyMode.None);
        rows.ResolveItem(0x3E9B).HasRiderOffsetY.Should().BeFalse();
        rows.ResolveItem(42).HasMountBody.Should().BeTrue();
        rows.ResolveItem(42).Body.Should().Be(0);
        rows.ResolveItem(43).HasMountBody.Should().BeFalse();
    }

    [Theory]
    [InlineData("{\"renderMetadata\":1,\"renderMetadata\":1,\"kind\":\"items\",\"records\":[]}")]
    [InlineData("{\"renderMetadata\":2,\"kind\":\"items\",\"records\":[]}")]
    [InlineData("{\"renderMetadata\":1,\"kind\":\"items\",\"unknown\":false,\"records\":[]}")]
    [InlineData("{\"renderMetadata\":1,\"kind\":\"poses\",\"records\":[]}")]
    [InlineData("{\"renderMetadata\":1,\"kind\":\"items\",\"records\":null}")]
    public void Bad_document_is_refused(string json) => Assert.Throws<InvalidDataException>(() => RenderMetadataJson.Parse(json));

    [Theory]
    [InlineData("{\"graphic\":1,\"graphic\":1}")]
    [InlineData("{\"graphic\":65536}")]
    [InlineData("{\"graphic\":1,\"riderOffsetY\":128}")]
    [InlineData("{\"graphic\":1,\"riderOffsetY\":false}")]
    [InlineData("{\"graphic\":1,\"riderOffsetY\":null}")]
    [InlineData("{\"graphic\":1,\"bogus\":true}")]
    [InlineData("{\"graphic\":1,\"mount\":{\"mode\":\"wrong\",\"body\":1}}")]
    [InlineData("{\"graphic\":1,\"mount\":{\"mode\":\"explicit\",\"body\":65536}}")]
    [InlineData("{\"graphic\":1,\"mount\":{\"mode\":\"explicit\"}}")]
    [InlineData("{\"graphic\":1,\"mount\":{\"mode\":\"none\",\"body\":0}}")]
    [InlineData("{\"graphic\":1,\"clear\":[\"unknown\"]}")]
    [InlineData("{\"graphic\":1,\"clear\":[\"mount\"],\"mount\":{\"mode\":\"none\"}}")]
    [InlineData("{\"graphic\":1},{\"graphic\":1}")]
    public void Bad_rows_are_refused(string rows) => Assert.Throws<InvalidDataException>(() => RenderMetadataJson.Parse("{\"renderMetadata\":1,\"kind\":\"items\",\"records\":[" + rows + "]}"));

    [Fact]
    public void Ordering_hex_comments_and_trailing_commas_do_not_change_compiled_identity()
    {
        var a = RenderMetadataJson.Parse("""{"renderMetadata":1,"kind":"items","records":[{"graphic":2,"riderOffsetY":-1},{"graphic":1,"mount":{"mode":"none"}}]}""");
        var b = RenderMetadataJson.Parse("""{/*reviewed*/"kind":"items","records":[{"mount":{"mode":"none"},"graphic":"0x1"},{"riderOffsetY":-1,"graphic":2,},],"renderMetadata":1}""");
        RenderMetadataFile.Encode(a).Should().Equal(RenderMetadataFile.Encode(b));
    }
}
