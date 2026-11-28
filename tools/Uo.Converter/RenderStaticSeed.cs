using Uo.Pack;

namespace Uo.Converter;

// Compatibility class/tree membership stays in the drawn canonical runtime fallback.
// Only reviewed class/tree overrides belong in the authored layer.
public static class RenderStaticSeed
{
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
        for (int g = 0; g <= ushort.MaxValue; g++)
        {
            var f = new StaticVisualFacts();
            var field = g >= 0x398C && g <= 0x399F ? FieldVisualClass.Fire : g >= 0x3967 && g <= 0x397A ? FieldVisualClass.Paralyze : g >= 0x3946 && g <= 0x3964 ? FieldVisualClass.Energy : g >= 0x3914 && g <= 0x3929 ? FieldVisualClass.Poison : g == 0x82 ? FieldVisualClass.Stone : FieldVisualClass.None;
            if (field != 0) f = f with { Fields = f.Fields | StaticVisualFields.Field, Field = field };
            if (chairs.TryGetValue((ushort)g,out var chair)) f = f with { Fields = f.Fields | StaticVisualFields.Chair, Chair = chair };
            if (Color(g) is {} color) f = f with {Fields = f.Fields | StaticVisualFields.LightColor, LightColor = new(color,false)};
            if (g >= 0x3E02 && g <= 0x3E0B || g >= 0x3914 && g <= 0x3929 || g == 0xB1D) f = f with {Fields = f.Fields | StaticVisualFields.LightShape, LightShape = 2};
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
