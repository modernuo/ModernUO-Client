using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Uo.Pack;

public readonly record struct RenderPoseFrameInfo(int Width, int Height);

/// <summary>Canonical resolved content, supplied at conversion/session admission. Implementations never hash atlas addresses.</summary>
public interface IRenderPoseSource
{
    string? BodyHash(ushort body);
    IEnumerable<PoseKey> Keys { get; }
    RenderPoseFrameInfo Frame(in PoseKey key);
    bool CanMirror(in PoseKey canonical, byte targetDirection);
}

public readonly record struct RenderPoseBundle(RenderMetadataTable Poses, RenderMetadataTable Profiles);

public static class RenderPoseFile
{
    public const string PosesPath = "render/poses.bin", ProfilesPath = "render/profiles.bin";
    public const uint PoseStride = 96, ProfileStride = 16, PoseSchema2Stride = 104;
    private const PoseVisualFields Schema1Fields = (PoseVisualFields)2047;

    public static RenderMetadataTable ProfilesTable(RenderProfiles profiles, string sourceHash)
    {
        using var rows = new MemoryStream(); using var arrays = new MemoryStream();
        using var w = new BinaryWriter(rows); using var a = new BinaryWriter(arrays);
        bool schema3 = profiles.Entries.ToArray().Any(p => p.Enclosure != null);
        bool schema2 = schema3 || profiles.Entries.ToArray().Any(p => p.WeaponClass.HasValue);
        foreach (var p in profiles.Entries)
        {
            int start = checked((int)arrays.Position);
            a.Write((uint)p.Slices.Length); a.Write((uint)p.Footprint.Length); a.Write((uint)p.Landmarks.Length);
            var name = Encoding.ASCII.GetBytes(p.Name); a.Write((uint)name.Length); a.Write(name);
            if (schema2) a.Write(p.WeaponClass.HasValue ? 0x100U | (byte)p.WeaponClass.Value : 0U);
            if (schema3)
            {
                a.Write(p.Enclosure != null ? 1U : 0U);
                if (p.Enclosure is { } enclosure)
                {
                    a.Write(enclosure.Template); a.Write(enclosure.ContentSocket); a.Write(enclosure.FrontSocket); a.Write(enclosure.RearSocket);
                    WriteRegion(a, enclosure.Content); WriteRegion(a, enclosure.Front); WriteRegion(a, enclosure.Rear);
                }
            }
            foreach (var s in p.Slices) { a.Write(s.Left); a.Write(s.Top); a.Write(s.Right); a.Write(s.Bottom); a.Write(s.DepthOffset100); a.Write(s.HeightZ); }
            foreach (var point in p.Footprint) { a.Write(point.X); a.Write(point.Y); }
            foreach (var point in p.Landmarks) { a.Write(point.X); a.Write(point.Y); }
            w.Write(p.Id); w.Write((uint)start); w.Write(checked((uint)(arrays.Position - start))); w.Write(0U);
            if (arrays.Length + rows.Length + RenderMetadataFile.HeaderBytes > RenderMetadataFile.MaxBytes)
                throw new InvalidDataException("render profiles: length cap");
        }
        return new(RenderMetadataFamily.Profiles, (ushort)(schema3 ? 3 : schema2 ? 2 : 1), ProfileStride, sourceHash, rows.ToArray(), [], arrays.ToArray());
    }

    public static RenderProfiles ReadProfiles(RenderMetadataTable table)
    {
        if (table.Family != RenderMetadataFamily.Profiles || table.Schema is not (1 or 2 or 3) || table.Stride != ProfileStride || !table.Dependencies.IsEmpty)
            throw new InvalidDataException("render profiles: layout/dependencies");
        var profiles = new List<RenderProfile>();
        using var stream = new MemoryStream(table.Rows.ToArray()); using var r = new BinaryReader(stream);
        using var arrays = new MemoryStream(table.Arrays.ToArray()); using var a = new BinaryReader(arrays);
        uint previous = 0;
        while (stream.Position < stream.Length)
        {
            uint id = r.ReadUInt32(), offset = r.ReadUInt32(), size = r.ReadUInt32(), reserved = r.ReadUInt32();
            if (id <= previous || reserved != 0 || offset != arrays.Position || size < 16 || (ulong)offset + size > (ulong)arrays.Length)
                throw new InvalidDataException("render profiles: directory/ranges");
            previous = id;
            uint slices = a.ReadUInt32(), footprint = a.ReadUInt32(), landmarks = a.ReadUInt32();
            uint nameBytes = a.ReadUInt32();
            if (slices > 512 || footprint > 32 || landmarks > 32 || nameBytes is 0 or > 128 || size < (table.Schema >= 2 ? 20UL : 16UL) + nameBytes + slices * 24UL + (footprint + landmarks) * 8UL)
                throw new InvalidDataException("render profiles: counts/stride");
            var nameData = a.ReadBytes((int)nameBytes);
            if (nameData.Any(b => b > 127)) throw new InvalidDataException("render profiles: non-ASCII name");
            string name = Encoding.ASCII.GetString(nameData);
            WeaponActionClass? weaponClass = null;
            if (table.Schema >= 2)
            {
                uint value = a.ReadUInt32();
                if (value != 0 && (value & ~3U) != 0x100U) throw new InvalidDataException("render profiles: weapon class/reserved");
                if (value != 0) weaponClass = (WeaponActionClass)(value & 3);
            }
            RenderEnclosureProfile? enclosure = null;
            if (table.Schema == 3)
            {
                uint flags = a.ReadUInt32();
                if (flags > 1) throw new InvalidDataException("render enclosure: reserved flags");
                if (flags == 1) enclosure = new(a.ReadUInt32(), a.ReadUInt32(), a.ReadUInt32(), a.ReadUInt32(), ReadRegion(a), ReadRegion(a), ReadRegion(a));
            }
            if (size != (table.Schema == 3 ? 24UL : table.Schema == 2 ? 20UL : 16UL) + nameBytes +
                slices * 24UL + (footprint + landmarks) * 8UL + (enclosure != null ? 88UL : 0UL))
                throw new InvalidDataException("render profiles: exact payload length");
            if (enclosure != null && (slices != 0 || footprint != 0 || landmarks != 0 || weaponClass != null))
                throw new InvalidDataException("render enclosure: profile kinds cannot mix");
            var s = new RenderSlice[slices]; var f = new RenderPoint[footprint]; var l = new RenderPoint[landmarks];
            for (int i = 0; i < s.Length; i++) s[i] = new(a.ReadInt32(), a.ReadInt32(), a.ReadInt32(), a.ReadInt32(), a.ReadInt32(), a.ReadInt32());
            for (int i = 0; i < f.Length; i++) f[i] = new(a.ReadInt32(), a.ReadInt32());
            for (int i = 0; i < l.Length; i++) l[i] = new(a.ReadInt32(), a.ReadInt32());
            profiles.Add(enclosure != null ? RenderProfile.CreateEnclosure(id, enclosure, name) : new(id, s, f, l, name, weaponClass));
        }
        if (arrays.Position != arrays.Length) throw new InvalidDataException("render profiles: trailing arrays");
        return new(profiles);
    }

    private static void WriteRegion(BinaryWriter w, RenderEnclosureRegion r)
    {
        w.Write(r.Left); w.Write(r.Top); w.Write(r.Right); w.Write(r.Bottom); w.Write(r.MinZ); w.Write(r.MaxZ);
    }
    private static RenderEnclosureRegion ReadRegion(BinaryReader r)
        => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    public static RenderMetadataTable PosesTable(RenderPoses poses, string sourceHash, ReadOnlySpan<RenderMetadataDependency> dependencies)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        bool schema2 = poses.Records.ToArray().Any(r => ((r.Facts.Fields | r.Facts.Clear) & ~Schema1Fields) != 0);
        foreach (var r in poses.Records)
        {
            byte flags = (byte)((r.Action.HasValue ? 1 : 0) | (r.Direction.HasValue ? 2 : 0) | (r.FirstFrame.HasValue ? 4 : 0) | (r.MirrorDirection.HasValue ? 8 : 0));
            w.Write(r.Body); w.Write(r.Action ?? 0); w.Write(r.Direction ?? 0); w.Write((byte)r.Pose); w.Write(flags); w.Write(r.MirrorDirection ?? 0);
            w.Write(r.FirstFrame ?? 0); w.Write((ushort)0); w.Write(r.EndFrame);
            var f = r.Facts; w.Write((uint)f.Fields); w.Write((uint)f.Clear);
            for (int i = 0; i < 7; i++) { var p = f.Anchor((PoseVisualFields)(1U << i)); w.Write(p.X); w.Write(p.Y); }
            w.Write(f.SliceProfile); w.Write(f.FootprintProfile); w.Write(f.LandmarkProfile); w.Write(f.Invisible ? 1U : 0U);
            if (schema2) { w.Write((byte)f.VisualBodyKind); w.Write((byte)0); w.Write(f.GhostTarget); w.Write(f.ActionProfile); }
        }
        return new(RenderMetadataFamily.Poses, (ushort)(schema2 ? 2 : 1), schema2 ? PoseSchema2Stride : PoseStride, sourceHash, stream.ToArray(), dependencies);
    }

    public static RenderMetadataTable DecodePoses(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < RenderMetadataFile.HeaderBytes) throw new InvalidDataException("render poses: header");
        ushort schema = BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]);
        uint stride = schema switch { 1 => PoseStride, 2 => PoseSchema2Stride, _ => throw new InvalidDataException("render poses: schema") };
        return RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Poses, schema, stride);
    }
    public static RenderMetadataTable DecodeProfiles(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < RenderMetadataFile.HeaderBytes) throw new InvalidDataException("render profiles: header");
        ushort schema = BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]);
        if (schema is not (1 or 2 or 3)) throw new InvalidDataException("render profiles: schema");
        return RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Profiles, schema, ProfileStride);
    }
    public static string ProfileHash(RenderMetadataTable profiles) => Convert.ToHexStringLower(SHA256.HashData(RenderMetadataFile.Encode(profiles)));

    public static RenderPoses Read(RenderMetadataTable poses, RenderMetadataTable profiles, IRenderPoseSource source)
    {
        if (poses.Family != RenderMetadataFamily.Poses || !(poses.Schema == 1 && poses.Stride == PoseStride || poses.Schema == 2 && poses.Stride == PoseSchema2Stride) || !poses.Arrays.IsEmpty)
            throw new InvalidDataException("render poses: layout");
        string profileHash = ProfileHash(profiles);
        poses.ValidateDependencies((kind, id) => kind == RenderDependencyKind.Profiles && id == 0 ? profileHash :
            kind == RenderDependencyKind.BodyContent && id < AnimConst.NoBody ? source.BodyHash((ushort)id) : null);
        using var stream = new MemoryStream(poses.Rows.ToArray()); using var r = new BinaryReader(stream);
        var rows = new List<RenderPoseRecord>();
        while (stream.Position < stream.Length)
        {
            ushort body = r.ReadUInt16(), action = r.ReadUInt16(); byte direction = r.ReadByte(); var pose = (PoseKind)r.ReadByte();
            byte flags = r.ReadByte(), mirror = r.ReadByte(); ushort first = r.ReadUInt16(), reserved = r.ReadUInt16(); uint end = r.ReadUInt32();
            if ((flags & ~15) != 0 || reserved != 0 || (flags & 1) == 0 && action != 0 || (flags & 2) == 0 && direction != 0 ||
                (flags & 4) == 0 && first != 0 || (flags & 8) == 0 && mirror != 0) throw new InvalidDataException("render poses: flags/unused selectors");
            var fields = (PoseVisualFields)r.ReadUInt32(); var clear = (PoseVisualFields)r.ReadUInt32(); var f = new PoseVisualFacts(fields, clear);
            if (poses.Schema == 1 && ((fields | clear) & ~Schema1Fields) != 0) throw new InvalidDataException("render poses: schema-1 fields");
            for (int i = 0; i < 7; i++) f = f.Set((PoseVisualFields)(1U << i), new(r.ReadInt32(), r.ReadInt32()));
            f = f with { SliceProfile = r.ReadUInt32(), FootprintProfile = r.ReadUInt32(), LandmarkProfile = r.ReadUInt32() };
            uint invisible = r.ReadUInt32(); if (invisible > 1) throw new InvalidDataException("render poses: invisible enum");
            f = f with { Invisible = invisible == 1 };
            if (poses.Schema == 2)
            {
                var kind = (VisualBodyKind)r.ReadByte();
                if (r.ReadByte() != 0) throw new InvalidDataException("render poses: reserved visual byte");
                f = f with { VisualBodyKind = kind, GhostTarget = r.ReadUInt16(), ActionProfile = r.ReadUInt32() };
            }
            rows.Add(new(body, pose, (flags & 1) != 0 ? action : null, (flags & 2) != 0 ? direction : null,
                (flags & 4) != 0 ? first : null, end, (flags & 8) != 0 ? mirror : null, f));
        }
        var result = new RenderPoses(rows, ReadProfiles(profiles));
        if (!rows.SequenceEqual(result.Records.ToArray())) throw new InvalidDataException("render poses: noncanonical row order");
        var expected = ReferencedBodies(rows).Distinct().Order().Select(b => new RenderMetadataDependency(RenderDependencyKind.BodyContent, b, source.BodyHash(b)?.ToLowerInvariant() ?? ""))
            .Append(new(RenderDependencyKind.Profiles, 0, profileHash)).ToArray();
        if (!expected.SequenceEqual(poses.Dependencies.ToArray())) throw new InvalidDataException("render poses: incomplete content dependency set");
        ValidateContent(result, source);
        return result;
    }

    public static IEnumerable<ushort> ReferencedBodies(IEnumerable<RenderPoseRecord> rows) => rows.Select(r => r.Body)
        .Concat(rows.Where(r => (r.Facts.Fields & PoseVisualFields.GhostTarget) != 0).Select(r => r.Facts.GhostTarget));

    public static void ValidateContent(RenderPoses poses, IRenderPoseSource source)
    {
        var keys = source.Keys.ToArray();
        foreach (var row in poses.Records)
        {
            if ((row.Facts.Fields & PoseVisualFields.GhostTarget) != 0 && source.BodyHash(row.Facts.GhostTarget) == null)
                throw new InvalidDataException("render poses: missing ghost target body");
            var selected = keys.Where(k => k.Body == row.Body && (!row.Action.HasValue || k.Action == row.Action) &&
                (!row.Direction.HasValue || k.Direction == row.Direction) && (!row.FirstFrame.HasValue || k.Frame >= row.FirstFrame && k.Frame < row.EndFrame)).ToArray();
            if (selected.Length == 0) throw new InvalidDataException("render poses: no resolved target (aliases must be resolved first)");
            if (row.FirstFrame.HasValue && selected.Length != row.EndFrame - row.FirstFrame)
                throw new InvalidDataException("render poses: frame ordinal outside resolved action");
            if (row.MirrorDirection.HasValue)
                foreach (var k in selected)
                    if (!source.CanMirror(k, row.MirrorDirection.Value)) throw new InvalidDataException("render poses: mirrored reuse requires matching canonical art and actual mirror flags");
        }
        foreach (var key in keys)
            foreach (PoseKind pose in Enum.GetValues<PoseKind>())
            {
                var k = key with { Pose = pose }; var f = poses.Resolve(k); var frame = source.Frame(k);
                if ((f.Fields & PoseVisualFields.SliceProfile) != 0)
                    poses.Profiles.Find(f.SliceProfile)!.ValidateCoverage(frame.Width, frame.Height, f.Invisible);
                if ((f.Fields & PoseVisualFields.FootprintProfile) != 0 && poses.Profiles.Find(f.FootprintProfile)!.Footprint.IsEmpty)
                    throw new InvalidDataException("render poses: empty footprint reference");
                if ((f.Fields & PoseVisualFields.LandmarkProfile) != 0 && poses.Profiles.Find(f.LandmarkProfile)!.Landmarks.IsEmpty)
                    throw new InvalidDataException("render poses: empty landmark reference");
            }
    }

    public static RenderPoses Load(string pack, IRenderPoseSource source, out string? reason)
    {
        reason = null;
        try
        {
            byte[] ReadBounded(string path)
            {
                using var s = File.OpenRead(Path.Combine(pack, path));
                if (s.Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render poses: length cap");
                var bytes = new byte[(int)s.Length]; s.ReadExactly(bytes); return bytes;
            }
            if (!File.Exists(Path.Combine(pack, PosesPath))) return RenderPoses.Empty;
            return Read(DecodePoses(ReadBounded(PosesPath)), DecodeProfiles(ReadBounded(ProfilesPath)), source);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        { reason = e.Message; return RenderPoses.Empty; }
    }
}
