using System;
using System.IO;
using System.Linq;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderStaticJsonTests
{
    [Fact]
    public void Json_length_and_duplicate_record_caps_are_enforced()
    {
        Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse("""{"renderMetadata":1,"kind":"statics","records":[]}""" + new string(' ', RenderMetadataFile.MaxBytes)));
        Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse("""{"renderMetadata":1,"kind":"statics","records":[{"graphic":0},{"graphic":0}]}"""));
        Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse("""{"renderMetadata":1,"kind":"statics","records":[],"records":[]}"""));
    }

    [Fact]
    public void All_graphics_match_frozen_classification_fields_colors_and_tree_rules()
    {
        var table = RenderStaticFile.Read(RenderStaticJson.Parse(RenderStaticJson.Export(RenderStaticSeed.Statics())));
        for (int g = 0; g <= ushort.MaxValue; g++)
        {
            var f = table.Find((ushort)g, RenderContext.World);
            Assert.Equal(g >= 0x053B && g <= 0x0553 && g != 0x0550, (f.Classification & StaticClassification.Cave) != 0);
            Assert.Equal(FrozenStaticLists.Vegetation.Contains((ushort)g), (f.Classification & StaticClassification.Vegetation) != 0);
            Assert.Equal(new[] {4945,4948,4950,4953,4955,4958,4959,4960,4962}.Contains(g) || g >= 6001 && g <= 6012, (f.Classification & StaticClassification.Rock) != 0);
            Assert.Equal(FrozenStaticLists.Trees.Contains((ushort)g), f.Has(StaticVisualFields.Tree));
            if (f.Has(StaticVisualFields.Tree))
            {
                bool plain = new[] {0xC9E,0xCA8,0xCAA,0xCAB,0xCC9,0xCF8,0xCFB,0xCFE,0xD01,0x12B6,0x12B7,0x12B8,0x12B9,0x12BA,0x12BB}.Contains(g);
                Assert.Equal(plain ? TreePresentation.ImpassablePlain : TreePresentation.ImpassableHatched, f.Tree);
            }
            var field = g >= 0x398C && g <= 0x399F ? FieldVisualClass.Fire : g >= 0x3967 && g <= 0x397A ? FieldVisualClass.Paralyze : g >= 0x3946 && g <= 0x3964 ? FieldVisualClass.Energy : g >= 0x3914 && g <= 0x3929 ? FieldVisualClass.Poison : g == 0x82 ? FieldVisualClass.Stone : FieldVisualClass.None;
            Assert.Equal(field, f.Field);
            bool color = FrozenEmitterColors.GetHue((ushort)g, out ushort value, out bool hue);
            Assert.Equal(color, f.Has(StaticVisualFields.LightColor));
            if (color) Assert.Equal(new EmitterColor(value, hue), f.LightColor);
            bool forced = g >= 0x3E02 && g <= 0x3E0B || g >= 0x3914 && g <= 0x3929 || g == 0x0B1D;
            Assert.Equal(forced, f.Has(StaticVisualFields.LightShape));
            if (forced) Assert.Equal(2, f.LightShape);
            Assert.False(f.Has(StaticVisualFields.Cot));
            Assert.False(f.Has(StaticVisualFields.LightClass));
            Assert.False(f.Has(StaticVisualFields.LightPoint));
        }
        foreach (string row in FrozenStaticLists.Chairs.Split('\n'))
        {
            string[] c = row.Trim().Split(',');
            ushort g = Convert.ToUInt16(c[0][2..],16);
            var f = table.Find(g, RenderContext.World);
            Assert.True(f.Has(StaticVisualFields.Chair));
            Assert.Equal(new ChairVisual(sbyte.Parse(c[1]),sbyte.Parse(c[2]),sbyte.Parse(c[3]),sbyte.Parse(c[4]),sbyte.Parse(c[5]),sbyte.Parse(c[6]),bool.Parse(c[7])), f.Chair);
        }
    }

    [Fact]
    public void Sparse_overrides_clear_zero_false_and_effect_context_round_trip()
    {
        var seed = RenderStaticSeed.Statics();
        var table = RenderStaticJson.Parse("""{"renderMetadata":1,"kind":"statics","records":[{"graphic":42,"context":"world","classification":"none","field":"none","lightEnabled":false,"lightShape":0,"lightClass":"surface","lightPoint":[-3,0],"lightExtent":[-2,8],"clear":["cot"]},{"graphic":42,"context":"effect","lightShape":7}]}""", seed);
        var rows = RenderStaticFile.Read(table);
        var f = rows.Find(42,RenderContext.World);
        Assert.True(f.Has(StaticVisualFields.LightShape));
        Assert.Equal(0,f.LightShape);
        Assert.True(f.Has(StaticVisualFields.LightEnabled));
        Assert.False(f.LightEnabled);
        Assert.Equal(new StaticPixelPoint(-3,0), f.LightPoint);
        Assert.Equal(LightClass.Surface, f.LightClass);
        Assert.Equal(StaticVisualFields.Cot, f.ClearFields);
        Assert.Equal(7,rows.Find(42,RenderContext.Effect).LightShape);
        Assert.Equal(RenderMetadataFile.Encode(table),RenderMetadataFile.Encode(RenderStaticJson.Parse(RenderStaticJson.Export(rows))));
        var cleared = RenderStaticFile.Read(RenderStaticJson.Parse("""{"renderMetadata":1,"kind":"statics","records":[{"graphic":42,"clear":["lightPoint"]}]}""",rows));
        Assert.Equal(default,cleared.Find(42,RenderContext.World).LightPoint);
        Assert.False(cleared.Find(42,RenderContext.World).Has(StaticVisualFields.LightPoint));
    }

    [Theory]
    [InlineData("{\"graphic\":42,\"classification\":\"wrong\"}")]
    [InlineData("{\"graphic\":42,\"lightClass\":\"wrong\"}")]
    [InlineData("{\"graphic\":42,\"lightShape\":256}")]
    [InlineData("{\"graphic\":42,\"lightPoint\":[32768,0]}")]
    [InlineData("{\"graphic\":42,\"lightExtent\":[8,2]}")]
    [InlineData("{\"graphic\":42,\"lightEnabled\":null}")]
    [InlineData("{\"graphic\":42,\"clear\":[\"cot\",\"cot\"]}")]
    [InlineData("{\"graphic\":42,\"lightShape\":0,\"clear\":[\"lightShape\"]}")]
    [InlineData("{\"graphic\":42,\"graphic\":43}")]
    [InlineData("{\"graphic\":42,\"noCot\":true}")]
    [InlineData("{\"graphic\":42,\"chair\":[8,0,0,0,0,0,false]}")]
    public void Invalid_static_fields_are_rejected(string row) => Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse("{\"renderMetadata\":1,\"kind\":\"statics\",\"records\":["+row+"]}"));
}
