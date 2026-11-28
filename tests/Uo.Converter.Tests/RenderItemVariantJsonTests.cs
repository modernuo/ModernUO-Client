using System.IO;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderItemVariantJsonTests
{
    [Fact]
    public void Noncontiguous_variants_and_explicit_zero_offset_round_trip()
    {
        var table = RenderMetadataJson.Parse("""
            {"renderMetadata":2,"kind":"items","records":[{"graphic":42,
            "amountVariants":[{"minimum":2,"graphic":900},{"minimum":6,"graphic":77}],
            "stackOffset":{"x":0,"y":0}}]}
            """);
        Assert.Equal(2, table.Schema);
        var facts = RenderMetadataFile.ReadItems(table);
        Assert.Equal(RenderMetadataJson.Export(facts),
            RenderMetadataJson.Export(RenderMetadataFile.ReadItems(RenderMetadataJson.Parse(RenderMetadataJson.Export(facts)))));
    }
}

public class RenderItemVariantDefaultsTests
{
    [Fact]
    public void Defaults_have_independent_exact_coin_thresholds()
    {
        var defaults = RenderMetadataConvert.DefaultItems();
        foreach (ushort g in new ushort[] { 0x0EEA, 0x0EED, 0x0EF0 })
        {
            var facts = defaults.ResolveItem(g);
            Assert.True(facts.HasAmountVariants);
            Assert.Equal(new ItemAmountVariant[] { new(2, (ushort)(g + 1)), new(6, (ushort)(g + 2)) }, facts.AmountVariants!.Entries.ToArray());
        }
    }
}

public class RenderItemVariantValidationTests
{
    [Theory]
    [InlineData("\"amountVariants\":null")]
    [InlineData("\"amountVariants\":[{\"minimum\":2,\"graphic\":7},{\"minimum\":2,\"graphic\":9}]")]
    [InlineData("\"amountVariants\":[{\"minimum\":6,\"graphic\":7},{\"minimum\":2,\"graphic\":9}]")]
    [InlineData("\"amountVariants\":[{\"minimum\":65536,\"graphic\":7}]")]
    [InlineData("\"amountVariants\":[{\"minimum\":2,\"graphic\":65536}]")]
    [InlineData("\"stackOffset\":{\"x\":32768,\"y\":0}")]
    [InlineData("\"stackOffset\":{\"x\":0}")]
    [InlineData("\"stackOffset\":{\"x\":0,\"y\":0},\"clear\":[\"stackOffset\"]")]
    [InlineData("\"field\":\"unknown\"")]
    [InlineData("\"fieldReplacement\":{\"graphic\":0}")]
    [InlineData("\"fieldReplacement\":{\"graphic\":65536,\"hue\":0}")]
    public void Malformed_variants_or_offsets_refuse_whole_input(string field)
        => Assert.Throws<InvalidDataException>(() => RenderMetadataJson.Parse("{\"renderMetadata\":2,\"kind\":\"items\",\"records\":[{\"graphic\":42," + field + "}]}"));

    [Fact]
    public void Clear_removes_whole_list_and_offset_and_writer_downgrades()
    {
        var baseline = RenderMetadataFile.ReadItems(RenderMetadataJson.Parse("""
            {"renderMetadata":2,"kind":"items","records":[{"graphic":42,
            "riderOffsetY":0,"amountVariants":[],"stackOffset":{"x":0,"y":0},"field":"none","fieldReplacement":{"graphic":0,"hue":0}}]}
            """));
        var table = RenderMetadataJson.Parse("""
            {"renderMetadata":2,"kind":"items","records":[{"graphic":42,"clear":["amountVariants","stackOffset","field","fieldReplacement"]}]}
            """, baseline);
        Assert.Equal(1, table.Schema);
        Assert.True(RenderMetadataFile.ReadItems(table).ResolveItem(42).HasRiderOffsetY);
    }

    [Fact]
    public void Binary_rows_and_arrays_have_independent_layout_and_bounded_ranges()
    {
        var table = RenderMetadataJson.Parse("""
            {"renderMetadata":2,"kind":"items","records":[{"graphic":42,
            "amountVariants":[{"minimum":2,"graphic":900},{"minimum":6,"graphic":77}],
            "stackOffset":{"x":0,"y":0}}]}
            """);
        Assert.Equal(new byte[] {42,0,12,0,0,0,0,0,0,0,0,0,0,0,0,0,2,0,0,0,0,0,0,0,0,0,0,0}, table.Rows.ToArray());
        Assert.Equal(new byte[] {2,0,132,3,6,0,77,0}, table.Arrays.ToArray());
        var bytes = RenderMetadataFile.Encode(table);
        for (int i = 0; i < bytes.Length; i++)
        {
            int length = i;
            Assert.Throws<InvalidDataException>(() => RenderMetadataFile.ReadItems(RenderMetadataFile.DecodeItems(bytes.AsSpan(0, length))));
        }
        foreach (int offset in new[] {108,112,116,117,122,124,128})
        {
            var bad = (byte[])bytes.Clone(); bad[offset] = offset == 128 ? (byte)0 : (byte)255;
            Assert.Throws<InvalidDataException>(() => RenderMetadataFile.ReadItems(RenderMetadataFile.DecodeItems(bad)));
        }
    }
}

public class RenderItemFieldJsonTests
{
    [Fact]
    public void Item_context_field_class_and_zero_replacement_round_trip_independently()
    {
        var table=RenderMetadataJson.Parse("""
            {"renderMetadata":2,"kind":"items","records":[
              {"graphic":42,"field":"fire","fieldReplacement":{"graphic":0,"hue":0}},
              {"graphic":43,"field":"none"}]}
            """);
        Assert.Equal(2,table.Schema);
        var metadata=RenderMetadataFile.ReadItems(table);
        Assert.Contains("\"field\": \"fire\"",RenderMetadataJson.Export(metadata));
        Assert.Contains("\"fieldReplacement\"",RenderMetadataJson.Export(metadata));
    }
}
