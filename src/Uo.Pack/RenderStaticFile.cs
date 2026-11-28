using System.Buffers.Binary;

namespace Uo.Pack;

public static class RenderStaticFile
{
    public const string FileName = "render/statics.bin";
    public const uint Stride = 52;
    public const uint Schema2Stride = 80;
    private const StaticVisualFields Schema1Fields = (StaticVisualFields)8191;

    public static RenderStaticTable Load(string path, out string? reason, Func<RenderDependencyKind, uint, string?>? resolve = null) =>
        RenderSemanticLoad.Load(path, RenderMetadataFamily.Statics, Stride, RenderStaticTable.Empty, table => Read(table, resolve), out reason, Decode);

    public static RenderMetadataTable Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < RenderMetadataFile.HeaderBytes) throw new InvalidDataException("render statics: header");
        ushort schema = BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]);
        uint stride = schema switch { 1 => Stride, 2 => Schema2Stride, _ => throw new InvalidDataException("render statics: unsupported schema") };
        return RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Statics, schema, stride);
    }

    public static RenderMetadataTable Table(RenderStaticTable statics, string hash, ReadOnlySpan<RenderMetadataDependency> dependencies = default)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        bool schema2 = false;
        foreach (var row in statics.Rows)
            schema2 |= ((row.Facts.Fields | row.Facts.ClearFields) & ~Schema1Fields) != 0;
        foreach (var r in statics.Rows)
        {
            var f = r.Facts;
            w.Write(r.Graphic); w.Write((byte)r.Context); w.Write((byte)0);
            w.Write((uint)f.Fields); w.Write((uint)f.ClearFields);
            w.Write((byte)f.Classification); w.Write((byte)f.Tree); w.Write((byte)f.Field); w.Write((byte)f.Facing);
            w.Write((byte)f.Cot); w.Write(f.LightEnabled); w.Write(f.LightShape); w.Write((byte)f.LightClass);
            w.Write(f.LightColor.Value); w.Write(f.LightColor.IsHue); w.Write((byte)0);
            w.Write(f.LightPoint.X); w.Write(f.LightPoint.Y); w.Write(f.LightExtent.MinZ); w.Write(f.LightExtent.MaxZ);
            w.Write(f.Chair.Direction1); w.Write(f.Chair.Direction2); w.Write(f.Chair.Direction3); w.Write(f.Chair.Direction4);
            w.Write(f.Chair.OffsetY); w.Write(f.Chair.MirrorOffsetY); w.Write(f.Chair.DrawBack); w.Write((byte)0);
            w.Write(f.FieldReplacement.Graphic); w.Write(f.FieldReplacement.Hue); w.Write(0UL);
            if (schema2)
            {
                w.Write(f.EffectOrigin.X); w.Write(f.EffectOrigin.Y);
                w.Write(f.EffectPivot.X); w.Write(f.EffectPivot.Y);
                w.Write(f.ContactAlignment.X); w.Write(f.ContactAlignment.Y);
                w.Write(f.CotExtent.MinZ); w.Write(f.CotExtent.MaxZ);
                w.Write((byte)f.RoofRole); w.Write((byte)f.ShadowCaster); w.Write(f.PhaseEligible); w.Write((byte)0);
                w.Write(f.ShadowOrigin.X); w.Write(f.ShadowOrigin.Y); w.Write(0U);
            }
        }
        return new(RenderMetadataFamily.Statics, (ushort)(schema2 ? 2 : 1), schema2 ? Schema2Stride : Stride, hash, stream.ToArray(), dependencies);
    }

    public static RenderStaticTable Read(RenderMetadataTable table, Func<RenderDependencyKind, uint, string?>? resolve = null)
    {
        if (table.Family != RenderMetadataFamily.Statics ||
            !(table.Schema == 1 && table.Stride == Stride || table.Schema == 2 && table.Stride == Schema2Stride) ||
            !table.Arrays.IsEmpty || table.Rows.Length / table.Stride > 131072)
            throw new InvalidDataException("render statics: unsupported layout");
        table.ValidateDependencies(resolve);
        using var stream = new MemoryStream(table.Rows.ToArray(), false);
        using var r = new BinaryReader(stream);
        var rows = new RenderStaticRecord[table.Rows.Length / (int)table.Stride];
        bool Boolean()
        {
            byte b = r.ReadByte();
            return b <= 1 ? b != 0 : throw new InvalidDataException("render statics: invalid boolean");
        }
        void ReservedByte() { if (r.ReadByte() != 0) throw new InvalidDataException("render statics: reserved byte"); }
        for (int i = 0; i < rows.Length; i++)
        {
            ushort graphic = r.ReadUInt16(); var context = (RenderContext)r.ReadByte(); ReservedByte();
            var fields = (StaticVisualFields)r.ReadUInt32(); var clear = (StaticVisualFields)r.ReadUInt32();
            if (table.Schema == 1 && ((fields | clear) & ~Schema1Fields) != 0)
                throw new InvalidDataException("render statics: schema-1 fields");
            var classification = (StaticClassification)r.ReadByte(); var tree = (TreePresentation)r.ReadByte();
            var field = (FieldVisualClass)r.ReadByte(); var facing = (StaticFacing)r.ReadByte(); var cot = (CotOverride)r.ReadByte();
            bool enabled = Boolean(); byte shape = r.ReadByte(); var lightClass = (LightClass)r.ReadByte();
            var color = new EmitterColor(r.ReadUInt16(), Boolean()); ReservedByte();
            var point = new StaticPixelPoint(r.ReadInt16(), r.ReadInt16()); var extent = new StaticLightExtent(r.ReadInt16(), r.ReadInt16());
            var chair = new ChairVisual(r.ReadSByte(), r.ReadSByte(), r.ReadSByte(), r.ReadSByte(), r.ReadSByte(), r.ReadSByte(), Boolean()); ReservedByte();
            var replacement = new FieldReplacement(r.ReadUInt16(), r.ReadUInt16());
            if (r.ReadUInt64() != 0) throw new InvalidDataException("render statics: reserved payload");
            var facts = new StaticVisualFacts { Fields = fields, ClearFields = clear, Classification = classification, Tree = tree,
                Field = field, Facing = facing, Cot = cot, LightEnabled = enabled, LightShape = shape, LightClass = lightClass,
                LightColor = color, LightPoint = point, LightExtent = extent, Chair = chair, FieldReplacement = replacement };
            if (table.Schema == 2)
            {
                facts = facts with
                {
                    EffectOrigin = new(r.ReadInt16(), r.ReadInt16()), EffectPivot = new(r.ReadInt16(), r.ReadInt16()),
                    ContactAlignment = new(r.ReadInt16(), r.ReadInt16()), CotExtent = new(r.ReadInt16(), r.ReadInt16()),
                    RoofRole = (StaticRoofRole)r.ReadByte(), ShadowCaster = (StaticShadowCaster)r.ReadByte(), PhaseEligible = Boolean()
                };
                ReservedByte();
                facts = facts with { ShadowOrigin = new(r.ReadInt16(), r.ReadInt16()) };
                if (r.ReadUInt32() != 0) throw new InvalidDataException("render statics: reserved schema-2 payload");
            }
            rows[i] = new(graphic, context, facts);
            if (i > 0 && rows[i - 1].Key >= rows[i].Key) throw new InvalidDataException("render statics: unsorted keys");
        }
        return new(rows);
    }
}
