using System.Buffers.Binary;

namespace Uo.Pack;

[Flags]
public enum SeasonVisualFields : byte { None = 0, Replacement = 1, Visible = 2, AlternateReplacement = 4, AlternateVisible = 8 }

/// <summary>What one graphic looks like in one season. The alternate fields are for a server that asks for the newer season
/// art (character list flag 0x10000); a field without its bit in <paramref name="Fields"/> says nothing.</summary>
public readonly record struct SeasonVisualFacts(SeasonVisualFields Fields, ushort Replacement, bool Visible,
    ushort AlternateReplacement = 0, bool AlternateVisible = false)
{
    internal const SeasonVisualFields Schema1Fields = SeasonVisualFields.Replacement | SeasonVisualFields.Visible;
    internal const SeasonVisualFields AlternateFields = SeasonVisualFields.AlternateReplacement | SeasonVisualFields.AlternateVisible;

    public bool HasReplacement => (Fields & SeasonVisualFields.Replacement) != 0;
    public bool HasVisible => (Fields & SeasonVisualFields.Visible) != 0;
    public bool HasAlternateReplacement => (Fields & SeasonVisualFields.AlternateReplacement) != 0;
    public bool HasAlternateVisible => (Fields & SeasonVisualFields.AlternateVisible) != 0;
    public bool HasAlternate => (Fields & AlternateFields) != 0;
}

public readonly record struct RenderSeasonRecord(GraphicKind Kind, ushort Graphic, byte Season, SeasonVisualFacts Facts)
{
    internal int Key => ((int)Kind * 5 + Season) * 65536 + Graphic;
}

public sealed class RenderSeasonTable
{
    public static RenderSeasonTable Empty { get; } = new([]);
    private readonly RenderSeasonRecord[] _rows;
    public ReadOnlySpan<RenderSeasonRecord> Rows => _rows;
    /// <summary>A row says something for a server that asks for the alternate season art.</summary>
    public bool HasAlternates { get; }

    public RenderSeasonTable(IEnumerable<RenderSeasonRecord> rows)
    {
        _rows = rows.Take(409601).OrderBy(r => r.Key).ToArray();
        if (_rows.Length > 409600) throw new InvalidDataException("render seasons: row cap");
        for (int i = 0; i < _rows.Length; i++)
        {
            var r = _rows[i];
            var f = r.Facts;
            if (!Enum.IsDefined(r.Kind) || r.Season > 4 || (r.Kind == GraphicKind.Land && (r.Graphic > 0x3FFF || f.Replacement > 0x3FFF || f.AlternateReplacement > 0x3FFF)) ||
                (f.Fields & ~(SeasonVisualFacts.Schema1Fields | SeasonVisualFacts.AlternateFields)) != 0 ||
                (!f.HasReplacement && f.Replacement != 0) || (!f.HasVisible && f.Visible) ||
                (!f.HasAlternateReplacement && f.AlternateReplacement != 0) || (!f.HasAlternateVisible && f.AlternateVisible) ||
                (i > 0 && _rows[i - 1].Key == r.Key))
                throw new InvalidDataException("render seasons: invalid/duplicate key or unused payload");
            HasAlternates |= f.HasAlternate;
        }
    }

    public SeasonVisualFacts Find(GraphicKind kind, ushort graphic, byte season)
    {
        if (kind > GraphicKind.Static || season > 4 || (kind == GraphicKind.Land && graphic > 0x3FFF)) return default;
        int key = ((int)kind * 5 + season) * 65536 + graphic;
        int lo = 0, hi = _rows.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int cmp = _rows[mid].Key.CompareTo(key);
            if (cmp == 0) return _rows[mid].Facts;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return default;
    }
}

public static class RenderSeasonFile
{
    public const string FileName = "render/seasons.bin";
    public const uint Stride = 12;

    public static RenderSeasonTable Load(string path, out string? reason, Func<RenderDependencyKind, uint, string?>? resolve = null) =>
        RenderSemanticLoad.Load(path, RenderMetadataFamily.Seasons, Stride, RenderSeasonTable.Empty, table => Read(table, resolve), out reason, Decode);

    public static RenderMetadataTable Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < RenderMetadataFile.HeaderBytes) throw new InvalidDataException("render seasons: header");
        ushort schema = BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]);
        if (schema is not (1 or 2)) throw new InvalidDataException("render seasons: unsupported schema");
        return RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Seasons, schema, Stride);
    }

    /// <summary>Schema 2 only when a row has an alternate field: a client from before it takes no schema 2 table.</summary>
    public static RenderMetadataTable Table(RenderSeasonTable seasons, string hash, ReadOnlySpan<RenderMetadataDependency> dependencies = default)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        foreach (var r in seasons.Rows)
        {
            w.Write(r.Graphic); w.Write((byte)r.Kind); w.Write(r.Season);
            w.Write((byte)r.Facts.Fields); w.Write(r.Facts.Visible); w.Write(r.Facts.Replacement);
            w.Write(r.Facts.AlternateReplacement); w.Write(r.Facts.AlternateVisible); w.Write((byte)0);
        }
        return new(RenderMetadataFamily.Seasons, (ushort)(seasons.HasAlternates ? 2 : 1), Stride, hash, stream.ToArray(), dependencies);
    }

    public static RenderSeasonTable Read(RenderMetadataTable table, Func<RenderDependencyKind, uint, string?>? resolve = null)
    {
        if (table.Family != RenderMetadataFamily.Seasons || table.Schema is not (1 or 2) || table.Stride != Stride || !table.Arrays.IsEmpty || table.Rows.Length / Stride > 409600)
            throw new InvalidDataException("render seasons: unsupported layout");
        table.ValidateDependencies(resolve);
        using var stream = new MemoryStream(table.Rows.ToArray(), false);
        using var r = new BinaryReader(stream);
        var rows = new RenderSeasonRecord[table.Rows.Length / (int)Stride];
        for (int i = 0; i < rows.Length; i++)
        {
            ushort graphic = r.ReadUInt16(); var kind = (GraphicKind)r.ReadByte(); byte season = r.ReadByte();
            var fields = (SeasonVisualFields)r.ReadByte(); byte visible = r.ReadByte(); ushort replacement = r.ReadUInt16();
            ushort alternate = r.ReadUInt16(); byte alternateVisible = r.ReadByte();
            if (visible > 1 || alternateVisible > 1 || r.ReadByte() != 0 ||
                table.Schema == 1 && ((fields & SeasonVisualFacts.AlternateFields) != 0 || alternate != 0 || alternateVisible != 0))
                throw new InvalidDataException("render seasons: reserved/boolean payload");
            rows[i] = new(kind, graphic, season, new(fields, replacement, visible != 0, alternate, alternateVisible != 0));
            if (i > 0 && rows[i - 1].Key >= rows[i].Key) throw new InvalidDataException("render seasons: unsorted keys");
        }
        return new(rows);
    }
}
