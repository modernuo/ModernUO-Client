using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Uo.Pack;

public static class RenderPlacementPatchFile
{
    public static string FileName(ushort facet) => $"render/placement_patches_{facet}.bin";
    private static readonly string ZeroHash = new('0', 64);

    public static RenderMetadataTable Table(RenderPlacementPatchSet set)
    {
        bool extended = false;
        foreach (var r in set.Rows) extended |= ((r.Facts.Fields | r.Facts.ClearFields) & ~(StaticVisualFields)8191) != 0;
        ushort schema = (ushort)(extended ? 2 : 1);
        uint stride = extended ? 96U : 68U;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        var guards = new SortedDictionary<uint, string>();
        foreach (var r in set.Rows)
        {
            var k = r.Key;
            w.Write(k.Schema); w.Write(k.Facet); w.Write(k.X); w.Write(k.Y); w.Write(k.OriginalGraphic);
            w.Write(k.Z); w.Write((byte)0); w.Write(k.Occurrence);
            // Embed the existing static row unchanged, including its key/context and strict reserved bytes.
            var payload = RenderStaticFile.Table(new([new(k.OriginalGraphic, r.Context, r.Facts)]), ZeroHash);
            w.Write(payload.Rows);
            if (extended && payload.Schema == 1) w.Write(new byte[28]);
            guards[k.Block.DependencyId] = r.BlockSha256;
        }
        var dependencies = guards.Select(d => new RenderMetadataDependency(RenderDependencyKind.MapRegion, d.Key, d.Value)).ToArray();
        byte[] arrays = [(byte)set.Facet, 0, 1, 0];
        byte[] rows = stream.ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(arrays); hash.AppendData(rows);
        Span<byte> id = stackalloc byte[4];
        foreach (var d in dependencies)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(id, d.Id); hash.AppendData(id); hash.AppendData(Convert.FromHexString(d.Sha256));
        }
        return new(RenderMetadataFamily.PlacementPatches, schema, stride, Convert.ToHexStringLower(hash.GetHashAndReset()), rows, dependencies, arrays);
    }

    public static RenderMetadataTable Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < RenderMetadataFile.HeaderBytes) throw new InvalidDataException("render placement patches: header");
        ushort schema = BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]);
        return RenderMetadataFile.Decode(bytes, RenderMetadataFamily.PlacementPatches, schema,
            schema switch { 1 => 68U, 2 => 96U, _ => throw new InvalidDataException("render placement patches: schema") });
    }

    public static RenderPlacementPatchSet Read(RenderMetadataTable table)
    {
        if (table.Family != RenderMetadataFamily.PlacementPatches ||
            !(table.Schema == 1 && table.Stride == 68 || table.Schema == 2 && table.Stride == 96) ||
            table.Arrays.Length != 4 || table.Arrays[1] != 0 || table.Arrays[2] != 1 || table.Arrays[3] != 0)
            throw new InvalidDataException("render placement patches: layout");
        var guards = new Dictionary<uint, string>();
        foreach (var d in table.Dependencies)
        {
            if (d.Kind != RenderDependencyKind.MapRegion) throw new InvalidDataException("render placement patches: dependency kind");
            guards.Add(d.Id, d.Sha256);
        }
        var rows = new List<RenderPlacementPatch>();
        for (int at = 0; at < table.Rows.Length; at += (int)table.Stride)
        {
            var row = table.Rows.Slice(at, (int)table.Stride);
            if (BinaryPrimitives.ReadUInt16LittleEndian(row) != 1 || row[11] != 0)
                throw new InvalidDataException("render placement patches: key schema/reserved");
            var key = new PlacementKey(BinaryPrimitives.ReadUInt16LittleEndian(row[2..]), BinaryPrimitives.ReadUInt16LittleEndian(row[4..]),
                BinaryPrimitives.ReadUInt16LittleEndian(row[6..]), unchecked((sbyte)row[10]), BinaryPrimitives.ReadUInt16LittleEndian(row[8..]), BinaryPrimitives.ReadUInt32LittleEndian(row[12..]));
            var payload = new RenderMetadataTable(RenderMetadataFamily.Statics, table.Schema, table.Stride - 16, ZeroHash, row[16..], []);
            var fact = RenderStaticFile.Read(payload).Rows[0];
            if (fact.Graphic != key.OriginalGraphic || !guards.TryGetValue(key.Block.DependencyId, out string? guard))
                throw new InvalidDataException("render placement patches: target/guard");
            rows.Add(new(key, fact.Context, fact.Facts, guard));
        }
        var set = new RenderPlacementPatchSet(table.Arrays[0], rows);
        var canonical = Table(set);
        if (canonical.Schema != table.Schema || !canonical.Rows.SequenceEqual(table.Rows) ||
            canonical.SourceSetSha256 != table.SourceSetSha256 || !canonical.Dependencies.SequenceEqual(table.Dependencies))
            throw new InvalidDataException("render placement patches: noncanonical rows/dependencies/hash");
        return set;
    }
}
