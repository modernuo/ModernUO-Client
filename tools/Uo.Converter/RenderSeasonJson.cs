using Uo.Pack;
using static Uo.Converter.RenderSemanticJson;

namespace Uo.Converter;

public static class RenderSeasonJson
{
    public static RenderMetadataTable Parse(string text, RenderSeasonTable? baseline = null)
    {
        using var doc = Document(text);
        var (_, records, deps) = Root(doc, "seasons");
        var rows = (baseline ?? RenderSeasonTable.Empty).Rows.ToArray().ToDictionary(r => (r.Kind, r.Graphic, r.Season), r => r.Facts);
        var seen = new HashSet<(GraphicKind, ushort, byte)>();
        foreach (var record in records)
        {
            var r = Object(record, "kind", "graphic", "season", "replacement", "visible",
                "alternateReplacement", "alternateVisible", "clear");
            var kind = EnumValue<GraphicKind>(Required(r, "kind"));
            ushort graphic = (ushort)Integer(Required(r, "graphic"), 0, kind == GraphicKind.Land ? 0x3FFF : 0xFFFF);
            byte season = (byte)Integer(Required(r, "season"), 0, 4);
            var key = (kind, graphic, season);
            if (!seen.Add(key)) throw new InvalidDataException("render seasons: duplicate key");
            rows.TryGetValue(key, out var f);
            if (r.TryGetValue("clear", out var clear))
            {
                var names = new HashSet<string>();
                foreach (var e in Array(clear, 4))
                {
                    string name = String(e);
                    if (!names.Add(name) || r.ContainsKey(name)) throw new InvalidDataException("render seasons: overlapping clear");
                    f = name switch
                    {
                        "replacement" => f with { Fields = f.Fields & ~SeasonVisualFields.Replacement, Replacement = 0 },
                        "visible" => f with { Fields = f.Fields & ~SeasonVisualFields.Visible, Visible = false },
                        "alternateReplacement" => f with { Fields = f.Fields & ~SeasonVisualFields.AlternateReplacement, AlternateReplacement = 0 },
                        "alternateVisible" => f with { Fields = f.Fields & ~SeasonVisualFields.AlternateVisible, AlternateVisible = false },
                        _ => throw new InvalidDataException("render seasons: unknown clear field")
                    };
                }
            }
            if (r.TryGetValue("replacement", out var replacement)) f = f with
            {
                Fields = f.Fields | SeasonVisualFields.Replacement,
                Replacement = (ushort)Integer(replacement, 0, kind == GraphicKind.Land ? 0x3FFF : 0xFFFF)
            };
            if (r.TryGetValue("visible", out var visible)) f = f with { Fields = f.Fields | SeasonVisualFields.Visible, Visible = Boolean(visible) };
            if (r.TryGetValue("alternateReplacement", out var alternate)) f = f with
            {
                Fields = f.Fields | SeasonVisualFields.AlternateReplacement,
                AlternateReplacement = (ushort)Integer(alternate, 0, kind == GraphicKind.Land ? 0x3FFF : 0xFFFF)
            };
            if (r.TryGetValue("alternateVisible", out var alternateVisible))
                f = f with { Fields = f.Fields | SeasonVisualFields.AlternateVisible, AlternateVisible = Boolean(alternateVisible) };
            if (f.Fields == 0) rows.Remove(key); else rows[key] = f;
        }
        var result = new RenderSeasonTable(rows.Select(r => new RenderSeasonRecord(r.Key.Item1, r.Key.Item2, r.Key.Item3, r.Value)));
        return RenderSeasonFile.Table(result, Hash(Export(result, deps)), deps);
    }

    public static string Export(RenderSeasonTable table, ReadOnlySpan<RenderMetadataDependency> dependencies = default) =>
        RenderSemanticJson.Export("seasons", dependencies, w =>
        {
            foreach (var r in table.Rows)
            {
                w.WriteStartObject(); w.WriteString("kind", Name(r.Kind)); w.WriteString("graphic", $"0x{r.Graphic:X4}"); w.WriteNumber("season", r.Season);
                if (r.Facts.HasReplacement) w.WriteString("replacement", $"0x{r.Facts.Replacement:X4}");
                if (r.Facts.HasVisible) w.WriteBoolean("visible", r.Facts.Visible);
                if (r.Facts.HasAlternateReplacement) w.WriteString("alternateReplacement", $"0x{r.Facts.AlternateReplacement:X4}");
                if (r.Facts.HasAlternateVisible) w.WriteBoolean("alternateVisible", r.Facts.AlternateVisible);
                w.WriteEndObject();
            }
        });
}
