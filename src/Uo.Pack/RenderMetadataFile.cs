using System.Buffers.Binary;

namespace Uo.Pack;

public enum RenderDependencyKind : ushort { BodyContent = 1, ArtContent, Profiles, MapRegion }

/// <summary>SHA-256 of canonical semantic content, never an atlas page/layout or local path. Family owners define Id.</summary>
public readonly record struct RenderMetadataDependency(RenderDependencyKind Kind, uint Id, string Sha256);

/// <summary>Shared framing. Family owners validate their rows and optional array payload after this bounded decode.</summary>
public sealed class RenderMetadataTable
{
    private readonly byte[] _rows, _arrays;
    private readonly RenderMetadataDependency[] _dependencies;
    public RenderMetadataFamily Family { get; }
    public ushort Schema { get; }
    public uint Stride { get; }
    public string SourceSetSha256 { get; }
    public ReadOnlySpan<byte> Rows => _rows;
    public ReadOnlySpan<byte> Arrays => _arrays;
    public ReadOnlySpan<RenderMetadataDependency> Dependencies => _dependencies;

    public RenderMetadataTable(RenderMetadataFamily family, ushort schema, uint stride, string sourceSetSha256,
        ReadOnlySpan<byte> rows, ReadOnlySpan<RenderMetadataDependency> dependencies, ReadOnlySpan<byte> arrays = default)
    {
        if (!Enum.IsDefined(family) || schema == 0 || stride == 0 || rows.Length % stride != 0 ||
            rows.Length / stride > RenderMetadataFile.MaxRows || dependencies.Length > RenderMetadataFile.MaxRows ||
            (long)RenderMetadataFile.HeaderBytes + rows.Length + dependencies.Length * 40L + arrays.Length > RenderMetadataFile.MaxBytes)
            throw new InvalidDataException("render metadata: invalid table dimensions");
        RenderMetadataFile.ValidateHash(sourceSetSha256);
        Family = family; Schema = schema; Stride = stride; SourceSetSha256 = sourceSetSha256.ToLowerInvariant();
        _rows = rows.ToArray(); _arrays = arrays.ToArray(); _dependencies = dependencies.ToArray();
        for (int i = 0; i < _dependencies.Length; i++)
        {
            var d = _dependencies[i];
            RenderMetadataFile.ValidateHash(d.Sha256);
            _dependencies[i] = d with { Sha256 = d.Sha256.ToLowerInvariant() };
            if (!Enum.IsDefined(d.Kind) || (i > 0 && Compare(_dependencies[i - 1], d) >= 0))
                throw new InvalidDataException("render metadata: invalid/duplicate/unsorted dependency");
        }
    }

    private static int Compare(RenderMetadataDependency a, RenderMetadataDependency b) =>
        a.Kind == b.Kind ? a.Id.CompareTo(b.Id) : a.Kind.CompareTo(b.Kind);

    public void ValidateDependencies(Func<RenderDependencyKind, uint, string?>? resolve)
    {
        foreach (var d in _dependencies)
            if (!string.Equals(resolve?.Invoke(d.Kind, d.Id), d.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"render metadata: missing/mismatched dependency {d.Kind}/{d.Id}");
    }
}

public static class RenderMetadataFile
{
    public const string ItemsFileName = "render/items.bin";
    public const uint Magic = 0x54444D52; // RMDT
    public const int HeaderBytes = 96, MaxBytes = 64 * 1024 * 1024, MaxRows = 1_048_576;
    public const uint PolicyVersion = 1;

    // Eager ownership avoids an external-method compiler cache in the replay static-state tripwire.
    private static readonly Func<char, bool> _isHexDigit = Uri.IsHexDigit;

    public static void ValidateHash(string hash)
    {
        if (hash == null || hash.Length != 64 || !hash.All(_isHexDigit))
            throw new InvalidDataException("render metadata: expected SHA-256");
    }

    public static byte[] Encode(RenderMetadataTable table)
    {
        int depsBytes = table.Dependencies.Length * 40;
        var bytes = new byte[HeaderBytes + depsBytes + table.Rows.Length + table.Arrays.Length];
        using var stream = new MemoryStream(bytes);
        using var w = new BinaryWriter(stream);
        w.Write(Magic); w.Write((ushort)1); w.Write((ushort)FileKind.Raw); w.Write(0UL);
        w.Write(table.Schema); w.Write((ushort)table.Family); w.Write(table.Stride);
        w.Write((uint)(table.Rows.Length / table.Stride)); w.Write((uint)(HeaderBytes + depsBytes));
        w.Write((uint)table.Rows.Length); w.Write((uint)table.Dependencies.Length);
        w.Write((uint)HeaderBytes); w.Write(40U);
        w.Write((uint)(HeaderBytes + depsBytes + table.Rows.Length)); w.Write((uint)table.Arrays.Length);
        w.Write(PolicyVersion); w.Write(0U); w.Write(Convert.FromHexString(table.SourceSetSha256));
        foreach (var d in table.Dependencies)
        {
            w.Write((ushort)d.Kind); w.Write((ushort)0); w.Write(d.Id); w.Write(Convert.FromHexString(d.Sha256));
        }
        w.Write(table.Rows); w.Write(table.Arrays);
        return bytes;
    }

    public static RenderMetadataTable Decode(ReadOnlySpan<byte> bytes, RenderMetadataFamily family, ushort schema, uint stride)
    {
        if (bytes.Length < HeaderBytes || bytes.Length > MaxBytes) throw new InvalidDataException("render metadata: length cap/header");
        // Do not use StructIo's historical v0/v1 equivalence for this new extension.
        using var stream = new MemoryStream(bytes.ToArray(), false);
        using var r = new BinaryReader(stream);
        if (r.ReadUInt32() != Magic || r.ReadUInt16() != 1 || r.ReadUInt16() != FileKind.Raw || r.ReadUInt64() != 0 ||
            r.ReadUInt16() != schema || r.ReadUInt16() != (ushort)family || r.ReadUInt32() != stride || stride == 0)
            throw new InvalidDataException("render metadata: magic/version/schema/family/stride");
        uint count = r.ReadUInt32(), rowsAt = r.ReadUInt32(), rowsBytes = r.ReadUInt32(), deps = r.ReadUInt32();
        uint depsAt = r.ReadUInt32(), depStride = r.ReadUInt32(), arraysAt = r.ReadUInt32(), arraysBytes = r.ReadUInt32();
        if (count > MaxRows || deps > MaxRows || rowsBytes != (ulong)count * stride || depsAt != HeaderBytes || depStride != 40 ||
            rowsAt != HeaderBytes + (ulong)deps * 40 || arraysAt != (ulong)rowsAt + rowsBytes ||
            (ulong)arraysAt + arraysBytes != (ulong)bytes.Length || r.ReadUInt32() != PolicyVersion || r.ReadUInt32() != 0)
            throw new InvalidDataException("render metadata: counts/offsets/EOF/policy");
        string hash = Convert.ToHexStringLower(r.ReadBytes(32));
        var dependencies = new RenderMetadataDependency[(int)deps];
        for (int i = 0; i < dependencies.Length; i++)
        {
            var kind = (RenderDependencyKind)r.ReadUInt16();
            if (r.ReadUInt16() != 0) throw new InvalidDataException("render metadata: dependency reserved bits");
            dependencies[i] = new(kind, r.ReadUInt32(), Convert.ToHexStringLower(r.ReadBytes(32)));
        }
        return new(family, schema, stride, hash, bytes.Slice((int)rowsAt, (int)rowsBytes), dependencies, bytes.Slice((int)arraysAt, (int)arraysBytes));
    }

    public static RenderMetadataTable ItemsTable(RenderMetadata metadata, string sourceSetSha256, ReadOnlySpan<RenderMetadataDependency> dependencies = default)
    {
        bool extended = false;
        int variants = 0;
        foreach (var item in metadata.Items)
        {
            extended |= item.Facts.HasAmountVariants || item.Facts.HasStackOffset || item.Facts.HasField || item.Facts.HasFieldReplacement;
            variants = checked(variants + (item.Facts.AmountVariants?.Entries.Length ?? 0));
        }
        if (variants > MaxRows) throw new InvalidDataException("render items: variant file cap");
        int stride = extended ? 28 : 8, at = 0;
        var rows = new byte[metadata.Items.Length * stride];
        var arrays = new byte[variants * 4];
        for (int i = 0; i < metadata.Items.Length; i++)
        {
            var item = metadata.Items[i];
            var row = rows.AsSpan(i * stride, stride);
            BinaryPrimitives.WriteUInt16LittleEndian(row, item.Graphic);
            BinaryPrimitives.WriteUInt16LittleEndian(row[2..], (ushort)item.Facts.Fields);
            row[4] = (byte)item.Facts.MountMode; row[5] = unchecked((byte)item.Facts.RiderOffsetY);
            BinaryPrimitives.WriteUInt16LittleEndian(row[6..], item.Facts.Body);
            if (extended)
            {
                row[20] = (byte)item.Facts.Field;
                BinaryPrimitives.WriteUInt16LittleEndian(row[22..], item.Facts.FieldReplacement.Graphic);
                BinaryPrimitives.WriteUInt16LittleEndian(row[24..], item.Facts.FieldReplacement.Hue);
                BinaryPrimitives.WriteInt16LittleEndian(row[8..], item.Facts.StackOffset.X);
                BinaryPrimitives.WriteInt16LittleEndian(row[10..], item.Facts.StackOffset.Y);
                BinaryPrimitives.WriteUInt32LittleEndian(row[12..], (uint)at);
                int count = item.Facts.AmountVariants?.Entries.Length ?? 0;
                BinaryPrimitives.WriteUInt32LittleEndian(row[16..], (uint)count);
                if (item.Facts.AmountVariants != null)
                    foreach (var variant in item.Facts.AmountVariants.Entries)
                    {
                        BinaryPrimitives.WriteUInt16LittleEndian(arrays.AsSpan(at * 4), variant.Minimum);
                        BinaryPrimitives.WriteUInt16LittleEndian(arrays.AsSpan(at * 4 + 2), variant.Graphic);
                        at++;
                    }
            }
        }
        return new(RenderMetadataFamily.Items, (ushort)(extended ? 2 : 1), (uint)stride, sourceSetSha256, rows, dependencies, arrays);
    }

    public static RenderMetadata ReadItems(RenderMetadataTable table, Func<RenderDependencyKind, uint, string?>? resolve = null)
    {
        if (table.Family != RenderMetadataFamily.Items || (table.Schema is not (1 or 2)) || table.Stride != (table.Schema == 1 ? 8 : 28) ||
            (table.Schema == 1 && !table.Arrays.IsEmpty) || table.Arrays.Length % 4 != 0 || table.Arrays.Length / 4 > MaxRows)
            throw new InvalidDataException("render items: unsupported layout");
        table.ValidateDependencies(resolve);
        var rows = new RenderItemRecord[table.Rows.Length / (int)table.Stride];
        int at = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            var row = table.Rows.Slice(i * (int)table.Stride, (int)table.Stride);
            ushort graphic = BinaryPrimitives.ReadUInt16LittleEndian(row);
            if (i > 0 && rows[i - 1].Graphic >= graphic) throw new InvalidDataException("render items: unsorted/duplicate graphic");
            var facts = new ItemVisualFacts((ItemVisualFields)BinaryPrimitives.ReadUInt16LittleEndian(row[2..]),
                (MountBodyMode)row[4], BinaryPrimitives.ReadUInt16LittleEndian(row[6..]), unchecked((sbyte)row[5]));
            if (table.Schema == 1 && (facts.Fields & ~(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY)) != 0)
                throw new InvalidDataException("render items: schema 1 fields");
            if (table.Schema == 2)
            {
                if (row[21] != 0 || BinaryPrimitives.ReadUInt16LittleEndian(row[26..]) != 0)
                    throw new InvalidDataException("render items: reserved field payload");
                facts = facts with { Field = (FieldVisualClass)row[20],
                    FieldReplacement = new(BinaryPrimitives.ReadUInt16LittleEndian(row[22..]), BinaryPrimitives.ReadUInt16LittleEndian(row[24..])) };
                uint start = BinaryPrimitives.ReadUInt32LittleEndian(row[12..]), count = BinaryPrimitives.ReadUInt32LittleEndian(row[16..]);
                if (start != at || count > 65536 || count > (ulong)table.Arrays.Length / 4 - (uint)at || (!facts.HasAmountVariants && count != 0))
                    throw new InvalidDataException("render items: variant range/unused payload");
                var entries = new ItemAmountVariant[(int)count];
                for (int j = 0; j < entries.Length; j++)
                {
                    var entry = table.Arrays.Slice(at++ * 4, 4);
                    entries[j] = new(BinaryPrimitives.ReadUInt16LittleEndian(entry), BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]));
                }
                facts = facts with { StackOffset = new(BinaryPrimitives.ReadInt16LittleEndian(row[8..]), BinaryPrimitives.ReadInt16LittleEndian(row[10..])),
                    AmountVariants = facts.HasAmountVariants ? new ItemAmountVariants(entries) : null };
            }
            rows[i] = new(graphic, facts);
        }
        if (at * 4 != table.Arrays.Length) throw new InvalidDataException("render items: unused variant array");
        return new(rows);
    }

    public static RenderMetadataTable DecodeItems(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderBytes) throw new InvalidDataException("render items: header");
        ushort schema = BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]);
        if (schema is not (1 or 2)) throw new InvalidDataException("render items: unsupported schema");
        return Decode(bytes, RenderMetadataFamily.Items, schema, schema == 1 ? 8U : 28U);
    }

    public static RenderMetadata LoadItems(string path, out string? reason, Func<RenderDependencyKind, uint, string?>? resolve = null)
    {
        reason = null;
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > MaxBytes) throw new InvalidDataException("render metadata: length cap");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            return ReadItems(DecodeItems(bytes), resolve);
        }
        catch (FileNotFoundException) { return RenderMetadata.Empty; }
        catch (DirectoryNotFoundException) { return RenderMetadata.Empty; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            reason = e.Message;
            return RenderMetadata.Empty;
        }
    }
}
