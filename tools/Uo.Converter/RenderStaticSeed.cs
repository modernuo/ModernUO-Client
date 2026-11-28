using Uo.Pack;

namespace Uo.Converter;

// Compatibility authoring defaults. Canonical tiledata still decides whether a tree is impassable.
public static class RenderStaticSeed
{
    private static readonly ushort[] Trees = [0x0C95,0x0C96,0x0C99,0x0C9B,0x0C9C,0x0C9D,0x0C9E,0x0CA6,0x0CA8,0x0CAA,0x0CAB,0x0CC9,0x0CCA,0x0CCB,0x0CCC,0x0CCD,0x0CD0,0x0CD3,0x0CD6,0x0CD8,0x0CDA,0x0CDD,0x0CE0,0x0CE3,0x0CE6,0x0CF8,0x0CFB,0x0CFE,0x0D01,0x0D37,0x0D38,0x0D41,0x0D42,0x0D43,0x0D44,0x0D57,0x0D58,0x0D59,0x0D5A,0x0D5B,0x0D6E,0x0D6F,0x0D70,0x0D71,0x0D72,0x0D84,0x0D85,0x0D86,0x0D94,0x0D98,0x0D9C,0x0DA0,0x0DA4,0x0DA8,0x12B6,0x12B7,0x12B8,0x12B9,0x12BA,0x12BB,0x12BC,0x12BD];
    private static readonly ushort[] Vegetation = [0x0D45,0x0D46,0x0D47,0x0D48,0x0D49,0x0D4A,0x0D4B,0x0D4C,0x0D4D,0x0D4E,0x0D4F,0x0D50,0x0D51,0x0D52,0x0D53,0x0D54,0x0D5C,0x0D5D,0x0D5E,0x0D5F,0x0D60,0x0D61,0x0D62,0x0D63,0x0D64,0x0D65,0x0D66,0x0D67,0x0D68,0x0D69,0x0D6D,0x0D73,0x0D74,0x0D75,0x0D76,0x0D77,0x0D78,0x0D79,0x0D7A,0x0D7B,0x0D7C,0x0D7D,0x0D7E,0x0D7F,0x0D80,0x0D83,0x0D87,0x0D88,0x0D89,0x0D8A,0x0D8B,0x0D8C,0x0D8D,0x0D8E,0x0D8F,0x0D90,0x0D91,0x0D93,0x12B6,0x12B7,0x12BC,0x12BD,0x12BE,0x12BF,0x12C0,0x12C1,0x12C2,0x12C3,0x12C4,0x12C5,0x12C6,0x12C7,0x0CB9,0x0CBC,0x0CBD,0x0CBE,0x0CBF,0x0CC0,0x0CC1,0x0CC3,0x0CC5,0x0CC6,0x0CC7,0x0CF3,0x0CF4,0x0CF5,0x0CF6,0x0CF7,0x0D04,0x0D06,0x0D07,0x0D08,0x0D09,0x0D0A,0x0D0B,0x0D0C,0x0D0D,0x0D0E,0x0D0F,0x0D10,0x0D11,0x0D12,0x0D13,0x0D14,0x0D15,0x0D16,0x0D17,0x0D18,0x0D19,0x0D28,0x0D29,0x0D2A,0x0D2B,0x0D2D,0x0D34,0x0D36,0x0DAE,0x0DAF,0x0DBA,0x0DBB,0x0DBC,0x0DBD,0x0DBE,0x0DC1,0x0DC2,0x0DC3,0x0C83,0x0C84,0x0C85,0x0C86,0x0C87,0x0C88,0x0C89,0x0C8A,0x0C8B,0x0C8C,0x0C8D,0x0C8E,0x0C93,0x0C94,0x0C98,0x0C9F,0x0CA0,0x0CA1,0x0CA2,0x0CA3,0x0CA4,0x0CA7,0x0CAC,0x0CAD,0x0CAE,0x0CAF,0x0CB0,0x0CB1,0x0CB2,0x0CB3,0x0CB4,0x0CB5,0x0CB6,0x0C45,0x0C46,0x0C49,0x0C47,0x0C48,0x0C4A,0x0C4B,0x0C4C,0x0C4D,0x0C4E,0x0C37,0x0C38,0x0CBA,0x0D2F,0x0D32,0x0D33,0x0D3F,0x0D40,0x0CE9];
    private static readonly ushort[] Plain = [0xC9E,0xCA8,0xCAA,0xCAB,0xCC9,0xCF8,0xCFB,0xCFE,0xD01,0x12B6,0x12B7,0x12B8,0x12B9,0x12BA,0x12BB];
    private const string Chairs = """
0x0459,0,-1,4,-1,2,2,false
0x045A,-1,2,-1,6,2,2,false
0x045B,0,-1,4,-1,2,2,false
0x045C,-1,2,-1,6,2,2,false
0x0A2A,0,2,4,6,-4,-4,false
0x0A2B,0,2,4,6,-8,-8,false
0x0B2C,-1,2,-1,6,2,2,false
0x0B2D,0,-1,4,-1,2,2,false
0x0B2E,4,4,4,4,0,0,false
0x0B2F,2,2,2,2,6,6,false
0x0B30,6,6,6,6,-8,8,true
0x0B31,0,0,0,0,0,4,true
0x0B32,4,4,4,4,0,0,false
0x0B33,2,2,2,2,0,0,false
0x0B4E,2,2,2,2,0,0,false
0x0B4F,4,4,4,4,0,0,false
0x0B50,0,0,0,0,0,0,true
0x0B51,6,6,6,6,0,0,true
0x0B52,2,2,2,2,0,0,false
0x0B53,4,4,4,4,0,0,false
0x0B54,0,0,0,0,0,0,true
0x0B55,6,6,6,6,0,0,true
0x0B56,2,2,2,2,4,4,false
0x0B57,4,4,4,4,4,4,false
0x0B58,6,6,6,6,0,8,true
0x0B59,0,0,0,0,0,8,true
0x0B5A,2,2,2,2,8,8,false
0x0B5B,4,4,4,4,8,8,false
0x0B5C,0,0,0,0,0,8,true
0x0B5D,6,6,6,6,0,8,true
0x0B5E,0,2,4,6,-8,-8,false
0x0B5F,-1,2,-1,6,3,14,false
0x0B60,-1,2,-1,6,3,14,false
0x0B61,-1,2,-1,6,3,14,false
0x0B62,-1,2,-1,6,3,10,false
0x0B63,-1,2,-1,6,3,10,false
0x0B64,-1,2,-1,6,3,10,false
0x0B65,0,-1,4,-1,3,10,false
0x0B66,0,-1,4,-1,3,10,false
0x0B67,0,-1,4,-1,3,10,false
0x0B68,0,-1,4,-1,3,10,false
0x0B69,0,-1,4,-1,3,10,false
0x0B6A,0,-1,4,-1,3,10,false
0x0B91,4,4,4,4,6,6,false
0x0B92,4,4,4,4,6,6,false
0x0B93,2,2,2,2,6,6,false
0x0B94,2,2,2,2,6,6,false
0x0CF3,-1,2,-1,6,2,8,false
0x0CF4,-1,2,-1,6,2,8,false
0x0CF6,0,-1,4,-1,2,8,false
0x0CF7,0,-1,4,-1,2,8,false
0x0E50,4,4,4,4,4,4,false
0x0E51,4,4,4,4,4,4,false
0x0E52,2,2,2,2,0,0,false
0x0E53,2,2,2,2,0,0,false
0x1049,-1,2,-1,6,2,2,false
0x104A,0,-1,4,-1,2,2,false
0x11FC,0,2,4,6,2,7,false
0x1207,0,-1,4,-1,3,10,false
0x1208,0,-1,4,-1,3,10,false
0x1209,0,-1,4,-1,3,10,false
0x120A,0,-1,4,-1,3,10,false
0x120B,0,-1,4,-1,3,10,false
0x120C,0,-1,4,-1,3,10,false
0x1218,4,4,4,4,4,4,false
0x1219,2,2,2,2,4,4,false
0x121A,0,0,0,0,0,8,true
0x121B,6,6,6,6,0,8,true
0x1527,2,2,2,2,0,0,false
0x1771,0,2,4,6,0,0,false
0x1776,0,2,4,6,0,0,false
0x1779,0,2,4,6,0,0,false
0x1DC7,-1,2,-1,6,3,10,false
0x1DC8,-1,2,-1,6,3,10,false
0x1DC9,-1,2,-1,6,3,10,false
0x1DCA,0,-1,4,-1,3,10,false
0x1DCB,0,-1,4,-1,3,10,false
0x1DCC,0,-1,4,-1,3,10,false
0x1DCD,-1,2,-1,6,3,10,false
0x1DCE,-1,2,-1,6,3,10,false
0x1DCF,-1,2,-1,6,3,10,false
0x1DD0,0,-1,4,-1,3,10,false
0x1DD1,0,-1,4,-1,3,10,false
0x1DD2,-1,2,-1,6,3,10,false
0x2A58,4,4,4,4,0,0,false
0x2A59,2,2,2,2,0,0,false
0x2A5A,0,2,4,6,0,0,false
0x2A5B,0,2,4,6,10,10,false
0x2A7F,0,2,4,6,0,0,false
0x2A80,0,2,4,6,0,0,false
0x2DDF,0,2,4,6,2,2,false
0x2DE0,0,2,4,6,2,2,false
0x2DE3,2,2,2,2,4,4,false
0x2DE4,4,4,4,4,4,4,false
0x2DE5,6,6,6,6,4,4,false
0x2DE6,0,0,0,0,4,4,false
0x2DEB,0,0,0,0,4,4,false
0x2DEC,4,4,4,4,4,4,false
0x2DED,2,2,2,2,4,4,false
0x2DEE,6,6,6,6,4,4,false
0x2DF5,0,2,4,6,4,4,false
0x2DF6,0,2,4,6,4,4,false
0x3088,0,2,4,6,4,4,false
0x3089,0,2,4,6,4,4,false
0x308A,0,2,4,6,4,4,false
0x308B,0,2,4,6,4,4,false
0x319A,-1,2,-1,6,2,2,false
0x319B,0,-1,4,-1,2,2,false
0x35ED,0,2,4,6,0,0,false
0x35EE,0,2,4,6,0,0,false
0x3DFF,0,-1,4,-1,2,2,false
0x3E00,-1,2,-1,6,2,2,false
0x4023,4,4,4,4,4,4,false
0x4024,2,2,2,2,0,0,false
0x4027,4,4,4,4,4,4,false
0x4028,4,4,4,4,4,4,false
0x4029,2,2,2,2,0,0,false
0x402A,2,2,2,2,0,0,false
0x4BDC,4,4,4,4,4,4,false
0x4C1B,4,4,4,4,4,4,false
0x4C1E,2,2,2,2,6,6,false
0x4C80,4,4,4,4,4,4,false
0x4C81,2,2,2,2,0,0,false
0x4C82,4,4,4,4,4,4,false
0x4C83,4,4,4,4,4,4,false
0x4C84,2,2,2,2,0,0,false
0x4C85,2,2,2,2,0,0,false
0x4C86,4,4,4,4,4,4,false
0x4C87,4,4,4,4,4,4,false
0x4C88,2,2,2,2,0,0,false
0x4C89,2,2,2,2,0,0,false
0x4C8A,2,2,2,2,0,0,false
0x4C8B,2,2,2,2,0,0,false
0x4C8C,2,2,2,2,0,0,false
0x4C8D,4,4,4,4,4,4,false
0x4C8E,4,4,4,4,4,4,false
0x4C8F,4,4,4,4,4,4,false
0x4DE0,2,2,2,2,0,0,false
0x63BC,0,-1,4,-1,3,10,false
0x63BD,0,-1,4,-1,3,10,false
0x63C3,-1,2,-1,6,3,14,false
0x63C4,-1,2,-1,6,3,14,false
0x996C,4,4,4,4,4,4,false
0x9977,2,2,2,2,0,0,false
0x9C57,6,6,6,6,6,4,false
0x9C58,6,6,6,6,6,4,false
0x9C59,0,0,0,0,4,4,false
0x9C5A,0,0,0,0,4,4,false
0x9C5D,6,6,6,6,6,4,false
0x9C5E,6,6,6,6,6,4,false
0x9C5F,6,6,6,6,6,4,false
0x9C60,0,0,0,0,4,4,false
0x9C61,0,0,0,0,4,4,false
0x9C62,0,0,0,0,4,4,false
0x9E8E,0,0,0,0,4,4,false
0x9E8F,6,6,6,6,6,4,false
0x9E90,2,2,2,2,0,0,false
0x9E91,4,4,4,4,4,4,false
0x9E9F,0,0,0,0,4,4,false
0x9EA0,6,6,6,6,6,4,false
0x9EA1,4,4,4,4,4,4,false
0x9EA2,2,2,2,2,0,0,false
0xA05C,6,6,6,6,6,4,false
0xA05D,4,4,4,4,4,4,false
0xA05E,0,0,0,0,4,4,false
0xA05F,2,2,2,2,0,0,false
0xA211,0,2,4,6,-4,-4,false
0xA4EA,4,4,4,4,4,4,false
0xA4EB,2,2,2,2,0,0,false
0xA586,4,4,4,4,4,4,false
0xA587,2,2,2,2,0,0,false
""";
    public static RenderStaticTable Statics()
    {
        var chairs = new Dictionary<ushort, ChairVisual>();
        foreach (string line in Chairs.Split('\n'))
        {
            var c = line.Trim().Split(',');
            chairs.Add(Convert.ToUInt16(c[0][2..],16),new(sbyte.Parse(c[1]),sbyte.Parse(c[2]),sbyte.Parse(c[3]),sbyte.Parse(c[4]),sbyte.Parse(c[5]),sbyte.Parse(c[6]),bool.Parse(c[7])));
        }
        var rows = new List<RenderStaticRecord>();
        var replacementTargets = RenderSeasonSeed.Seasons().Rows.ToArray()
            .Where(r => r.Kind == GraphicKind.Static && r.Facts.HasReplacement)
            .Select(r => r.Facts.Replacement).ToHashSet();
        for (int g = 0; g <= ushort.MaxValue; g++)
        {
            var f = new StaticVisualFacts();
            StaticClassification classification = 0;
            if (g >= 0x53B && g <= 0x553 && g != 0x550) classification |= StaticClassification.Cave;
            if (Vegetation.Contains((ushort)g)) classification |= StaticClassification.PassableVegetation;
            if (g is 4945 or 4948 or 4950 or 4953 or 4955 or 4958 or 4959 or 4960 or 4962 || g >= 6001 && g <= 6012) classification |= StaticClassification.Rock;
            if (classification != 0) f = f with { Fields = f.Fields | StaticVisualFields.Classification, Classification = classification };
            if (Trees.Contains((ushort)g)) f = f with {Fields = f.Fields | StaticVisualFields.Tree, Tree = Plain.Contains((ushort)g) ? TreePresentation.ImpassablePlain : TreePresentation.ImpassableHatched};
            var field = g >= 0x398C && g <= 0x399F ? FieldVisualClass.Fire : g >= 0x3967 && g <= 0x397A ? FieldVisualClass.Paralyze : g >= 0x3946 && g <= 0x3964 ? FieldVisualClass.Energy : g >= 0x3914 && g <= 0x3929 ? FieldVisualClass.Poison : g == 0x82 ? FieldVisualClass.Stone : FieldVisualClass.None;
            if (field != 0) f = f with { Fields = f.Fields | StaticVisualFields.Field, Field = field };
            if (chairs.TryGetValue((ushort)g,out var chair)) f = f with { Fields = f.Fields | StaticVisualFields.Chair, Chair = chair };
            if (Color(g) is {} color) f = f with {Fields = f.Fields | StaticVisualFields.LightColor, LightColor = new(color,false)};
            if (g >= 0x3E02 && g <= 0x3E0B || g >= 0x3914 && g <= 0x3929 || g == 0xB1D) f = f with {Fields = f.Fields | StaticVisualFields.LightShape, LightShape = 2};
            // The old lists classified the replacement alone. Explicit None fields prevent
            // original seed membership from inheriting without changing authored overlay rules.
            if (replacementTargets.Contains((ushort)g)) f = f with
                { Fields = f.Fields | StaticVisualFields.Classification | StaticVisualFields.Tree };
            if (f.Fields != 0) rows.Add(new((ushort)g,RenderContext.World,f));
        }
        return new(rows);
    }

    private static ushort? Color(int g)
    {
        ushort? color = g switch {0x88C=>31,0xFAC=>30,0xFB1=>60,0x1647=>61,0x19BB or 0x1F2B=>40,0x9F66=>0,_=>null};
        foreach (var r in Colors) if (g >= r.From && g <= r.To) color = r.Color;
        return color;
    }
    private static readonly (int From,int To,ushort Color)[] Colors =
    [
        (0x09FB,0x0A14,30),(0x0A15,0x0A29,0),(0x0B1A,0x0B1F,0),(0x0B20,0x0B25,0),(0x0B26,0x0B28,0),
        (0x0DE1,0x0DEA,31),(0x1849,0x1850,61),(0x1853,0x185A,61),(0x197A,0x19A9,60),(0x19AB,0x19B6,60),(0x1ECD,0x1ED2,1),
        (0x1FD4,0x1FD4,2),(0x0F6C,0x0F6C,2),
        (0x0E2D,0x0E30,62),(0x0E31,0x0E33,40),(0x0E5C,0x0E6A,6),(0x12EE,0x134D,31),(0x306A,0x329B,31),
        (0x343B,0x346C,31),(0x3547,0x354C,31),(0x3914,0x3929,1),(0x3946,0x3964,6),(0x3967,0x397A,6),
        (0x398C,0x399F,31),(0x3E02,0x3E0B,1),(0x3E27,0x3E3A,31),
        (0x40FE,0x40FE,40),(0x40FF,0x40FF,10),(0x4100,0x4100,20),(0x4101,0x4101,32),(0x983B,0x983D,30),(0x983F,0x9841,30)
    ];
}
