using Uo.Pack;

namespace Uo.Converter;

/// <summary>Which alternate season graphics an install can show; the rest is left out of its pack.</summary>
public static class RenderSeasonAdmit
{
    /// <summary>
    /// Keeps the alternate replacements that this install can show honestly: its art must exist, and must block or not as the
    /// map's graphic does, since walking follows the map. One that equals the map's graphic or the stock replacement needs no
    /// test. Where art is missing and the stock replacement would change whether the tile blocks (the o'hii tree drawn as
    /// brambles in fall), the map's graphic stays.
    /// </summary>
    public static RenderSeasonTable Admit(RenderSeasonTable table, Func<GraphicKind, ushort, bool> hasArt,
        Func<GraphicKind, ushort, bool> blocks, out AlternateCounts counts)
    {
        int kept = 0, noArt = 0, changesBlocking = 0;
        var rows = new List<RenderSeasonRecord>(table.Rows.Length);
        foreach (var row in table.Rows)
        {
            var f = row.Facts;
            if (f.HasAlternateReplacement && f.AlternateReplacement != row.Graphic &&
                !(f.HasReplacement && f.AlternateReplacement == f.Replacement))
            {
                bool art = hasArt(row.Kind, f.AlternateReplacement), mapBlocks = blocks(row.Kind, row.Graphic);
                if (!art || blocks(row.Kind, f.AlternateReplacement) != mapBlocks)
                {
                    bool keepMap = !art && f.HasReplacement && blocks(row.Kind, f.Replacement) != mapBlocks;
                    f = keepMap ? f with { AlternateReplacement = row.Graphic }
                        : f with { Fields = f.Fields & ~SeasonVisualFields.AlternateReplacement, AlternateReplacement = 0 };
                    if (art) changesBlocking++; else noArt++;
                }
                else kept++;
            }
            else if (f.HasAlternateReplacement) kept++;
            if (f.Fields != 0) rows.Add(row with { Facts = f });
        }
        counts = new(kept, noArt, changesBlocking);
        return new(rows);
    }

    /// <summary><see cref="Admit"/> against the art and the tile data of the pack in <paramref name="pack"/>. A pack without
    /// them gets no alternate rows. The source hash stays that of the input, which still has them.</summary>
    public static RenderMetadataTable AdmitForPack(RenderMetadataTable table, string pack, out string report)
    {
        var seasons = RenderSeasonFile.Read(table);
        report = "no alternate season art";
        if (!seasons.HasAlternates) return table;
        string sprites = Path.Combine(pack, "art", "sprites.bin"), tiles = Path.Combine(pack, TableConst.TileDataFile);
        if (!File.Exists(sprites) || !File.Exists(tiles))
        {
            report += ": the pack has no art or no tile data yet, convert them first";
            return RenderSeasonFile.Table(new(seasons.Rows.ToArray().Select(r => r with { Facts = WithoutAlternates(r.Facts) })
                .Where(r => r.Facts.Fields != 0)), table.SourceSetSha256, table.Dependencies);
        }
        var art = SpriteTable.Read(sprites);
        var (land, statics) = TileDataFile.ReadCompact(tiles);
        seasons = Admit(seasons,
            (kind, g) => (kind == GraphicKind.Land ? g : PackConst.StaticSpriteBase + g) is var i && i < art.Length && art[i].Present,
            (kind, g) => ((kind == GraphicKind.Land ? land[g].Flags : statics[g].Flags) & Impassable) != 0, out var counts);
        report = $"{counts.Kept} alternate season graphics; left out: {counts.NoArt} without art in this install, " +
            $"{counts.ChangesBlocking} that block where the map's graphic does not, or the reverse";
        return RenderSeasonFile.Table(seasons, table.SourceSetSha256, table.Dependencies);
    }

    private static SeasonVisualFacts WithoutAlternates(SeasonVisualFacts f) => new(
        f.Fields & (SeasonVisualFields.Replacement | SeasonVisualFields.Visible), f.Replacement, f.Visible);

    private const ulong Impassable = 0x40;
}

public readonly record struct AlternateCounts(int Kept, int NoArt, int ChangesBlocking);
