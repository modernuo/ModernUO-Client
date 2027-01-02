using Uo.Pack;

namespace Uo.Converter;

public static class RenderSeasonSeed
{
    internal static readonly string[] Names = ["spring", "summer", "fall", "winter", "desolation"];

    public static RenderSeasonTable Seasons()
    {
        var rows = new Dictionary<(GraphicKind, ushort, byte), SeasonVisualFacts>();
        foreach (string line in SeasonDefaults.Mappings.Split('\n'))
        {
            var s = line.Trim().Split(',');
            byte season = (byte)Array.IndexOf(Names, s[0]);
            ushort Id(string x) => x.StartsWith("0x") ? Convert.ToUInt16(x[2..],16) : ushort.Parse(x);
            var kind = s[1] == "static" ? GraphicKind.Static : GraphicKind.Land;
            ushort graphic = Id(s[2]), replacement = Id(s[3]);
            // Legacy zero entries selected the original graphic, so do not seed an explicit replacement of zero.
            if (replacement != 0) rows[(kind, graphic, season)] = new(SeasonVisualFields.Replacement, replacement, false);
        }
        RenderSeasonAlternates.AddTo(rows);
        return new(rows.Select(r => new RenderSeasonRecord(r.Key.Item1, r.Key.Item2, r.Key.Item3, r.Value)));
    }
}
