using System;
using System.Collections.Generic;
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
    public void Seed_Emits_No_Class_Tree_Closure_Derivable_From_T03_Rows_And_Seasons()
    {
        const StaticVisualFields membership = StaticVisualFields.Classification | StaticVisualFields.Tree;
        var t03 = FrozenT03Rows().ToDictionary(r => r.Graphic);
        var reconstructed = new Dictionary<ushort, RenderStaticRecord>(t03);
        foreach (string row in FrozenStaticLists.Seasons.Split('\n'))
        {
            string[] columns = row.Trim().Split(',');
            if (columns[1] != "static") continue;
            ushort target = columns[3].StartsWith("0x")
                ? Convert.ToUInt16(columns[3][2..], 16) : ushort.Parse(columns[3]);
            var prior = reconstructed.GetValueOrDefault(target, new(target, RenderContext.World, default));
            reconstructed[target] = prior with { Facts = prior.Facts with { Fields = prior.Facts.Fields | membership } };
        }
        // The rejected closure is entirely reconstructible, including its None-only rows.
        Assert.Equal(31, reconstructed.Keys.Except(t03.Keys).Count());
        Assert.Equal(52, reconstructed.Count(r => !t03.TryGetValue(r.Key, out var prior) || prior != r.Value));
        var expected = new RenderStaticTable(reconstructed.Values.Select(r => r with
        {
            Facts = r.Facts with { Fields = r.Facts.Fields & ~membership, Classification = 0, Tree = 0 }
        }).Where(r => r.Facts.Fields != 0));
        var actual = RenderStaticFile.Read(RenderStaticJson.Parse(RenderStaticJson.Export(RenderStaticSeed.Statics())));
        Assert.Equal(expected.Rows.ToArray(), actual.Rows.ToArray());
        Assert.All(actual.Rows.ToArray(), r =>
        {
            Assert.Equal(StaticVisualFields.None, (r.Facts.Fields | r.Facts.ClearFields) & membership);
            Assert.NotEqual(StaticVisualFields.None, r.Facts.Fields);
        });
    }

    // Rebuild the pre-fix T03 rows from the independent pre-migration fixtures.
    private static RenderStaticRecord[] FrozenT03Rows()
    {
        var chairs = new Dictionary<ushort, ChairVisual>();
        foreach (string row in FrozenStaticLists.Chairs.Split('\n'))
        {
            string[] c = row.Trim().Split(',');
            chairs.Add(Convert.ToUInt16(c[0][2..],16), new(sbyte.Parse(c[1]),sbyte.Parse(c[2]),sbyte.Parse(c[3]),sbyte.Parse(c[4]),sbyte.Parse(c[5]),sbyte.Parse(c[6]),bool.Parse(c[7])));
        }
        var rows = new List<RenderStaticRecord>();
        for (int g = 0; g <= ushort.MaxValue; g++)
        {
            StaticClassification classification = 0;
            if (g >= 0x053B && g <= 0x0553 && g != 0x0550) classification |= StaticClassification.Cave;
            if (FrozenStaticLists.Vegetation.Contains((ushort)g)) classification |= StaticClassification.PassableVegetation;
            if (new[] {4945,4948,4950,4953,4955,4958,4959,4960,4962}.Contains(g) || g >= 6001 && g <= 6012) classification |= StaticClassification.Rock;
            var expected = new StaticVisualFacts();
            if (classification != 0) expected = expected with { Fields = StaticVisualFields.Classification, Classification = classification };
            if (FrozenStaticLists.Trees.Contains((ushort)g))
            {
                bool plain = new[] {0xC9E,0xCA8,0xCAA,0xCAB,0xCC9,0xCF8,0xCFB,0xCFE,0xD01,0x12B6,0x12B7,0x12B8,0x12B9,0x12BA,0x12BB}.Contains(g);
                expected = expected with { Fields = expected.Fields | StaticVisualFields.Tree, Tree = plain ? TreePresentation.ImpassablePlain : TreePresentation.ImpassableHatched };
            }
            var field = g >= 0x398C && g <= 0x399F ? FieldVisualClass.Fire : g >= 0x3967 && g <= 0x397A ? FieldVisualClass.Paralyze : g >= 0x3946 && g <= 0x3964 ? FieldVisualClass.Energy : g >= 0x3914 && g <= 0x3929 ? FieldVisualClass.Poison : g == 0x82 ? FieldVisualClass.Stone : FieldVisualClass.None;
            if (field != 0) expected = expected with { Fields = expected.Fields | StaticVisualFields.Field, Field = field };
            if (chairs.TryGetValue((ushort)g, out var chair)) expected = expected with { Fields = expected.Fields | StaticVisualFields.Chair, Chair = chair };
            bool color = FrozenEmitterColors.GetHue((ushort)g, out ushort value, out bool hue);
            if (color) expected = expected with { Fields = expected.Fields | StaticVisualFields.LightColor, LightColor = new(value, hue) };
            bool forced = g >= 0x3E02 && g <= 0x3E0B || g >= 0x3914 && g <= 0x3929 || g == 0x0B1D;
            if (forced) expected = expected with { Fields = expected.Fields | StaticVisualFields.LightShape, LightShape = 2 };
            if (expected.Fields != 0) rows.Add(new((ushort)g, RenderContext.World, expected));
        }
        return rows.ToArray();
    }

    [Theory]
    [InlineData(0x0C83, false, true, false)]
    [InlineData(0x0C83, true, false, false)]
    [InlineData(0x12B6, false, true, false)]
    [InlineData(0x12B6, true, false, true)]
    public void Authored_candidate_policies_preserve_legacy_passability_routing(int graphic, bool impassable, bool legacyVegetation, bool legacyTree)
    {
        string tree = graphic == 0x12B6 ? "impassablePlain" : "none";
        var table = RenderStaticFile.Read(RenderStaticJson.Parse($$"""{"renderMetadata":1,"kind":"statics","records":[{"graphic":{{graphic}},"classification":"passableVegetation","tree":"{{tree}}"}]}""", RenderStaticSeed.Statics()));
        var facts = table.Find((ushort)graphic, RenderContext.World);
        Assert.Equal(legacyVegetation, IsVegetation(facts, impassable));
        Assert.Equal(legacyTree, impassable && facts.Tree is TreePresentation.ImpassablePlain or TreePresentation.ImpassableHatched);
    }

    // Actual shard policies remain authored fields and retain conditional passability on the wire.
    private static bool IsVegetation(StaticVisualFacts facts, bool impassable) =>
        (facts.Classification & StaticClassification.Vegetation) != 0 ||
        !impassable && ((facts.Classification & StaticClassification.PassableVegetation) != 0 ||
            facts.Tree is TreePresentation.ImpassablePlain or TreePresentation.ImpassableHatched);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_vegetation_override_is_unconditional(bool impassable)
    {
        var table = RenderStaticFile.Read(RenderStaticJson.Parse("""{"renderMetadata":1,"kind":"statics","records":[{"graphic":"0x0C83","classification":"vegetation"}]}""", RenderStaticSeed.Statics()));
        Assert.True(IsVegetation(table.Find(0x0C83, RenderContext.World), impassable));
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
