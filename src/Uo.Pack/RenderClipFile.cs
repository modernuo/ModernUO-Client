namespace Uo.Pack;

public static class RenderClipFile
{
    public const string FileName = "render/clips.bin";
    public const uint Stride = 48;

    public static RenderMetadataTable Table(RenderClips clips, string hash, RenderMetadataTable? profiles = null)
    {
        bool referenced = clips.Records.ToArray().Any(r => r.Facts.Has(ClipVisualFields.Profile));
        if (referenced && profiles == null) throw new InvalidDataException("render clips: profile binding required");
        RenderMetadataDependency[] deps = referenced ? [new(RenderDependencyKind.Profiles, 0, RenderPoseFile.ProfileHash(profiles!))] : [];
        using var rows = new MemoryStream(); using var arrays = new MemoryStream();
        using var w = new BinaryWriter(rows); using var a = new BinaryWriter(arrays);
        foreach (var r in clips.Records)
        {
            var f = r.Facts;
            w.Write(r.Graphic); w.Write((byte)r.Context); w.Write((byte)0);
            w.Write((uint)f.Fields); w.Write((uint)f.ClearFields); w.Write(f.Profile);
            w.Write(f.Origin.X); w.Write(f.Origin.Y); w.Write(f.Cover.MinZ); w.Write(f.Cover.MaxZ);
            w.Write((uint)arrays.Position); w.Write((uint)(f.Faces?.Segments.Length ?? 0)); w.Write(0UL);
            if (f.Faces != null)
                foreach (var face in f.Faces.Segments)
                { a.Write(face.Start.X); a.Write(face.Start.Y); a.Write(face.End.X); a.Write(face.End.Y); }
        }
        var result = new RenderMetadataTable(RenderMetadataFamily.Clips, 1, Stride, hash, rows.ToArray(), deps, arrays.ToArray());
        Read(result, profiles);
        return result;
    }

    public static RenderClips Read(RenderMetadataTable table, RenderMetadataTable? profiles = null)
    {
        if (table.Family != RenderMetadataFamily.Clips || table.Schema != 1 || table.Stride != Stride || table.Rows.Length / Stride > 131072)
            throw new InvalidDataException("render clips: unsupported layout");
        var profileValues = profiles == null ? RenderProfiles.Empty : RenderPoseFile.ReadProfiles(profiles);
        using var stream = new MemoryStream(table.Rows.ToArray()); using var r = new BinaryReader(stream);
        using var arrays = new MemoryStream(table.Arrays.ToArray()); using var a = new BinaryReader(arrays);
        var rows = new RenderClipRecord[table.Rows.Length / (int)Stride];
        bool referenced = false;
        for (int i = 0; i < rows.Length; i++)
        {
            ushort graphic = r.ReadUInt16(); var context = (RenderContext)r.ReadByte();
            if (r.ReadByte() != 0) throw new InvalidDataException("render clips: reserved byte");
            var fields = (ClipVisualFields)r.ReadUInt32(); var clear = (ClipVisualFields)r.ReadUInt32();
            uint profile = r.ReadUInt32(); var origin = new RenderPoint(r.ReadInt32(), r.ReadInt32());
            var cover = new RenderClipExtent(r.ReadInt32(), r.ReadInt32());
            uint offset = r.ReadUInt32(), count = r.ReadUInt32();
            if (r.ReadUInt64() != 0 || offset != arrays.Position || count > 32 || (ulong)offset + count * 16UL > (ulong)arrays.Length ||
                (fields & ClipVisualFields.Faces) == 0 && count != 0)
                throw new InvalidDataException("render clips: reserved/face directory");
            RenderClipFaces? faces = null;
            if ((fields & ClipVisualFields.Faces) != 0)
            {
                var segments = new RenderWallFace[count];
                for (int j = 0; j < segments.Length; j++) segments[j] = new(new(a.ReadInt32(), a.ReadInt32()), new(a.ReadInt32(), a.ReadInt32()));
                faces = new(segments);
            }
            rows[i] = new(graphic, context, new() { Fields = fields, ClearFields = clear, Profile = profile, Origin = origin, Cover = cover, Faces = faces });
            referenced |= (fields & ClipVisualFields.Profile) != 0;
            if (i > 0 && rows[i - 1].Key >= rows[i].Key) throw new InvalidDataException("render clips: unsorted keys");
        }
        if (arrays.Position != arrays.Length) throw new InvalidDataException("render clips: trailing arrays");
        var expected = referenced && profiles != null
            ? new RenderMetadataDependency[] { new(RenderDependencyKind.Profiles, 0, RenderPoseFile.ProfileHash(profiles)) } : [];
        if (referenced && profiles == null || !table.Dependencies.SequenceEqual(expected))
            throw new InvalidDataException("render clips: incomplete/mismatched profile binding");
        return new(rows, profileValues);
    }

    public static RenderClips Load(string path, out string? reason, RenderMetadataTable? profiles = null) =>
        RenderSemanticLoad.Load(path, RenderMetadataFamily.Clips, Stride, RenderClips.Empty, t => Read(t, profiles), out reason);
}
