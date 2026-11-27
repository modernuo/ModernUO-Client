using System.Security.Cryptography;

namespace Uo.Pack;

/// <summary>Schema 1: original pre-season identity, occurrence in canonical imported static order. Default is unbound.</summary>
public readonly record struct PlacementKey
{
    public ushort Schema { get; }
    public ushort Facet { get; }
    public ushort X { get; }
    public ushort Y { get; }
    public sbyte Z { get; }
    public ushort OriginalGraphic { get; }
    public uint Occurrence { get; }
    public RenderMapBlockKey Block => new(Facet, (ushort)(X >> 3), (ushort)(Y >> 3));

    public PlacementKey(ushort facet, ushort x, ushort y, sbyte z, ushort originalGraphic, uint occurrence)
    {
        if (facet > 63 || originalGraphic is 0 or 65535 || occurrence >= 65535)
            throw new InvalidDataException("render placements: invalid identity");
        Schema = 1; Facet = facet; X = x; Y = y; Z = z; OriginalGraphic = originalGraphic; Occurrence = occurrence;
    }
}

public readonly record struct RenderMapBlockKey(ushort Facet, ushort X, ushort Y)
{
    // MapRegion dependency namespace: 6 facet bits, 13 block-X bits, 13 block-Y bits.
    public uint DependencyId => Facet <= 63 && X <= 8191 && Y <= 8191
        ? ((uint)Facet << 26) | ((uint)X << 13) | Y : throw new InvalidDataException("render placements: block range");
    public static RenderMapBlockKey FromDependencyId(uint id) => new((ushort)(id >> 26), (ushort)((id >> 13) & 8191), (ushort)(id & 8191));
}

public readonly record struct RenderPlacementRecord(PlacementKey Key, uint Group, uint Template, ushort Member, string BlockSha256);

/// <summary>Only edited placements. Complete explicit membership lives independently of chunk residency.</summary>
public sealed class RenderPlacementSet
{
    private readonly RenderPlacementRecord[] _records;
    public ushort Facet { get; }
    public ReadOnlySpan<RenderPlacementRecord> Records => _records;
    public string GroupsSha256 { get; }

    public RenderPlacementSet(ushort facet, RenderGroupCatalog groups, IEnumerable<RenderPlacementRecord> records)
    {
        if (facet > 63) throw new InvalidDataException("render placements: facet range");
        Facet = facet; GroupsSha256 = groups.Sha256;
        _records = records.Take(RenderMetadataFile.MaxRows + 1).OrderBy(r => r.Key.Block.DependencyId)
            .ThenBy(r => r.Key.X).ThenBy(r => r.Key.Y).ThenBy(r => r.Key.Z)
            .ThenBy(r => r.Key.OriginalGraphic).ThenBy(r => r.Key.Occurrence).ToArray();
        var keys = new HashSet<PlacementKey>();
        var members = new HashSet<(uint, ushort)>();
        var origins = new Dictionary<uint, (uint Template, int X, int Y, int Z)>();
        var hashes = new Dictionary<RenderMapBlockKey, string>();
        foreach (var r in _records)
        {
            RenderMetadataFile.ValidateHash(r.BlockSha256);
            var t = groups.Find(r.Template);
            if (r.Key.Schema != 1 || r.Key.Facet != facet || r.Group == 0 || t == null || r.Member >= t.Members.Length ||
                !keys.Add(r.Key) || !members.Add((r.Group, r.Member)))
                throw new InvalidDataException("render placements: identity/template/member/duplicate");
            var m = t.Members[r.Member];
            if (r.Key.OriginalGraphic != m.Graphic) throw new InvalidDataException("render placements: member graphic");
            var origin = (r.Template, r.Key.X - m.X, r.Key.Y - m.Y, r.Key.Z - m.Z);
            if (origins.TryGetValue(r.Group, out var oldOrigin) && oldOrigin != origin)
                throw new InvalidDataException("render placements: inconsistent group origin/template");
            origins[r.Group] = origin;
            string hash = r.BlockSha256.ToLowerInvariant();
            if (hashes.TryGetValue(r.Key.Block, out var oldHash) && oldHash != hash)
                throw new InvalidDataException("render placements: inconsistent block guard");
            hashes[r.Key.Block] = hash;
        }
        if (_records.Length > RenderMetadataFile.MaxRows || 132L + _records.Length * 32L + hashes.Count * 40L > RenderMetadataFile.MaxBytes)
            throw new InvalidDataException("render placements: decoded cap");
        for (int i = 0; i < _records.Length; i++) _records[i] = _records[i] with { BlockSha256 = _records[i].BlockSha256.ToLowerInvariant() };
    }

    public bool ValidateSource(Func<RenderMapBlockKey, string?> resolve)
    {
        RenderMapBlockKey previous = default;
        bool first = true;
        foreach (var r in _records)
        {
            if ((first || previous != r.Key.Block) && !string.Equals(resolve(r.Key.Block), r.BlockSha256, StringComparison.OrdinalIgnoreCase)) return false;
            first = false; previous = r.Key.Block;
        }
        return true;
    }
}

public static class RenderPlacementSource
{
    [ThreadStatic] private static IncrementalHash? _hasher;

    /// <summary>Canonical LE land and static fields; ignores padding/compression/atlas layout, retains hue and source order.</summary>
    public static string Hash(in BlockData block)
        => block.Statics == null ? throw new InvalidDataException("render placements: missing source statics") : Hash(block.Land, block.Statics);

    public static string Hash(ReadOnlySpan<LandCell> land, ReadOnlySpan<StaticCell> statics)
    {
        Span<byte> digest = stackalloc byte[32];
        WriteHash(land, statics, digest);
        return Convert.ToHexStringLower(digest);
    }

    /// <summary>Thread-owned reusable SHA state keeps warm chunk validation allocation-free.</summary>
    public static void WriteHash(ReadOnlySpan<LandCell> land, ReadOnlySpan<StaticCell> statics, Span<byte> destination)
    {
        if (land.Length != 64 || statics.Length > 65535 || destination.Length < 32)
            throw new InvalidDataException("render placements: missing/malformed source block");
        var hash = _hasher ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> bytes = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes, 1);
        hash.AppendData(bytes[..4]);
        foreach (var c in land)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes, c.TileId); bytes[2] = unchecked((byte)c.Z);
            hash.AppendData(bytes[..3]);
        }
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)statics.Length); hash.AppendData(bytes[..4]);
        foreach (var c in statics)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes, c.Graphic);
            bytes[2] = c.X; bytes[3] = c.Y; bytes[4] = unchecked((byte)c.Z);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes[5..], c.Hue); hash.AppendData(bytes[..7]);
        }
        hash.GetHashAndReset(destination);
    }

    public static bool Contains(in BlockData block, in PlacementKey key)
        => !block.IsEmpty && Contains(block.Statics, key);

    public static bool Contains(ReadOnlySpan<StaticCell> statics, in PlacementKey key)
    {
        if (key.Schema != 1) return false;
        uint occurrence = 0;
        foreach (var c in statics)
            if (c.X == (key.X & 7) && c.Y == (key.Y & 7) && c.Z == key.Z && c.Graphic == key.OriginalGraphic)
            {
                if (occurrence == key.Occurrence) return true;
                occurrence++;
            }
        return false;
    }
}

public static class RenderPlacementFile
{
    public static string FileName(ushort facet) => $"render/placements_{facet}.bin";

    private static byte[] Rows(RenderPlacementSet set)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        foreach (var r in set.Records)
        {
            var k = r.Key;
            w.Write(k.Schema); w.Write(k.Facet); w.Write(k.X); w.Write(k.Y); w.Write(k.OriginalGraphic);
            w.Write(k.Z); w.Write((byte)0); w.Write(k.Occurrence);
            w.Write(r.Group); w.Write(r.Template); w.Write(r.Member); w.Write((ushort)0);
            w.Write(0U);
        }
        return stream.ToArray();
    }

    public static RenderMetadataTable Table(RenderPlacementSet set)
    {
        byte[] rows = Rows(set);
        var deps = new List<RenderMetadataDependency>();
        foreach (var group in set.Records.ToArray().GroupBy(r => r.Key.Block).OrderBy(g => g.Key.DependencyId))
            deps.Add(new(RenderDependencyKind.MapRegion, group.Key.DependencyId, group.First().BlockSha256));
        byte[] arrays = new byte[36];
        arrays[0] = (byte)set.Facet; arrays[2] = 1;
        Convert.FromHexString(set.GroupsSha256).CopyTo(arrays, 4);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(arrays); hash.AppendData(rows);
        Span<byte> id = stackalloc byte[4];
        foreach (var d in deps)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(id, d.Id);
            hash.AppendData(id); hash.AppendData(Convert.FromHexString(d.Sha256));
        }
        string source = Convert.ToHexStringLower(hash.GetHashAndReset());
        return new(RenderMetadataFamily.Placements, 1, 32, source, rows, deps.ToArray(), arrays);
    }

    public static RenderPlacementSet Read(RenderMetadataTable table, RenderGroupCatalog groups)
    {
        if (table.Family != RenderMetadataFamily.Placements || table.Schema != 1 || table.Stride != 32 ||
            table.Arrays.Length != 36 || table.Arrays[1] != 0 || table.Arrays[2] != 1 || table.Arrays[3] != 0 ||
            Convert.ToHexStringLower(table.Arrays[4..]) != groups.Sha256)
            throw new InvalidDataException("render placements: unsupported layout/key schema");
        var records = new List<RenderPlacementRecord>();
        var guards = new Dictionary<uint, string>();
        foreach (var d in table.Dependencies)
        {
            if (d.Kind != RenderDependencyKind.MapRegion) throw new InvalidDataException("render placements: unexpected dependency");
            guards.Add(d.Id, d.Sha256);
        }
        using var r = new BinaryReader(new MemoryStream(table.Rows.ToArray()));
        while (r.BaseStream.Position < r.BaseStream.Length)
        {
            ushort schema = r.ReadUInt16(), facet = r.ReadUInt16(), x = r.ReadUInt16(), y = r.ReadUInt16(), graphic = r.ReadUInt16();
            sbyte z = r.ReadSByte();
            if (schema != 1 || r.ReadByte() != 0) throw new InvalidDataException("render placements: key schema/reserved");
            uint occurrence = r.ReadUInt32(), group = r.ReadUInt32(), template = r.ReadUInt32();
            ushort member = r.ReadUInt16();
            if (r.ReadUInt16() != 0) throw new InvalidDataException("render placements: reserved");
            var key = new PlacementKey(facet, x, y, z, graphic, occurrence);
            if (!guards.TryGetValue(key.Block.DependencyId, out string? guard)) throw new InvalidDataException("render placements: missing block dependency");
            if (r.ReadUInt32() != 0) throw new InvalidDataException("render placements: reserved");
            records.Add(new(key, group, template, member, guard));
        }
        var set = new RenderPlacementSet(table.Arrays[0], groups, records);
        var canonical = Table(set);
        if (!canonical.Rows.SequenceEqual(table.Rows) || canonical.SourceSetSha256 != table.SourceSetSha256 ||
            !canonical.Dependencies.SequenceEqual(table.Dependencies))
            throw new InvalidDataException("render placements: noncanonical rows/dependencies/source hash");
        return set;
    }
}
