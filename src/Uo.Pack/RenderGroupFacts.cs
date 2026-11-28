using System.Security.Cryptography;

namespace Uo.Pack;

public enum RenderGroupRole : ushort { Component, Roof, Foliage, Continuity, Enclosure, AnimationSync }
public readonly record struct RenderGroupMember(ushort Graphic, short X, short Y, short Z, RenderGroupRole Role, uint Socket);

public sealed class RenderGroupTemplate
{
    public uint Id { get; }
    private readonly RenderGroupMember[] _members;
    public ReadOnlySpan<RenderGroupMember> Members => _members;

    public RenderGroupTemplate(uint id, IEnumerable<RenderGroupMember> members)
    {
        Id = id;
        _members = members.Take(1025).ToArray();
        if (id == 0 || _members.Length is 0 or > 1024 ||
            _members.Any(m => m.Graphic is 0 or 65535 || !Enum.IsDefined(m.Role)))
            throw new InvalidDataException("render groups: invalid id/member/count");
    }
}

/// <summary>Compatibility templates only. Proximity never instantiates a group.</summary>
public sealed class RenderGroupCatalog
{
    public static RenderGroupCatalog Empty { get; } = new([]);
    private readonly RenderGroupTemplate[] _templates;
    public ReadOnlySpan<RenderGroupTemplate> Templates => _templates;
    public string Sha256 { get; }

    public RenderGroupCatalog(IEnumerable<RenderGroupTemplate> templates)
    {
        _templates = templates.Take(RenderMetadataFile.MaxRows + 1).OrderBy(t => t.Id).ToArray();
        long members = 0;
        for (int i = 0; i < _templates.Length; i++)
        {
            if (_templates[i] == null || (i > 0 && _templates[i - 1].Id == _templates[i].Id))
                throw new InvalidDataException("render groups: duplicate/null template");
            members += _templates[i].Members.Length;
        }
        if (_templates.Length > RenderMetadataFile.MaxRows || 96L + _templates.Length * 12L + members * 16L > RenderMetadataFile.MaxBytes)
            throw new InvalidDataException("render groups: decoded cap");
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(RenderGroupFile.Payload(this)));
    }

    public RenderGroupTemplate? Find(uint id)
    {
        int lo = 0, hi = _templates.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint key = _templates[mid].Id;
            if (key == id) return _templates[mid];
            if (key < id) lo = mid + 1; else hi = mid - 1;
        }
        return null;
    }
}

public static class RenderGroupFile
{
    public const string FileName = "render/groups.bin";

    internal static byte[] Payload(RenderGroupCatalog catalog)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        foreach (var t in catalog.Templates)
        {
            w.Write(t.Id); w.Write((ushort)t.Members.Length);
            foreach (var m in t.Members) WriteMember(w, m);
        }
        return stream.ToArray();
    }

    private static void WriteMember(BinaryWriter w, RenderGroupMember m)
    {
        w.Write(m.Graphic); w.Write(m.X); w.Write(m.Y); w.Write(m.Z);
        w.Write((ushort)m.Role); w.Write((ushort)0); w.Write(m.Socket);
    }

    public static RenderMetadataTable Table(RenderGroupCatalog catalog)
    {
        using var rows = new MemoryStream(); using var arrays = new MemoryStream();
        using var r = new BinaryWriter(rows); using var a = new BinaryWriter(arrays);
        foreach (var t in catalog.Templates)
        {
            r.Write(t.Id); r.Write((uint)arrays.Length); r.Write((ushort)t.Members.Length); r.Write((ushort)0);
            foreach (var m in t.Members) WriteMember(a, m);
        }
        return new(RenderMetadataFamily.Groups, 1, 12, catalog.Sha256, rows.ToArray(), [], arrays.ToArray());
    }

    public static RenderGroupCatalog Read(RenderMetadataTable table)
    {
        if (table.Family != RenderMetadataFamily.Groups || table.Schema != 1 || table.Stride != 12 || !table.Dependencies.IsEmpty)
            throw new InvalidDataException("render groups: layout/dependencies");
        using var rows = new BinaryReader(new MemoryStream(table.Rows.ToArray()));
        using var arrays = new BinaryReader(new MemoryStream(table.Arrays.ToArray()));
        var templates = new List<RenderGroupTemplate>();
        uint previous = 0;
        while (rows.BaseStream.Position < rows.BaseStream.Length)
        {
            uint id = rows.ReadUInt32(), offset = rows.ReadUInt32();
            int count = rows.ReadUInt16();
            if (id <= previous || count is 0 or > 1024 || rows.ReadUInt16() != 0 ||
                offset != arrays.BaseStream.Position || (long)offset + count * 16L > arrays.BaseStream.Length)
                throw new InvalidDataException("render groups: id/count/offset/reserved");
            previous = id;
            var members = new RenderGroupMember[count];
            for (int i = 0; i < count; i++)
            {
                ushort graphic = arrays.ReadUInt16(); short x = arrays.ReadInt16(), y = arrays.ReadInt16(), z = arrays.ReadInt16();
                var role = (RenderGroupRole)arrays.ReadUInt16();
                if (arrays.ReadUInt16() != 0) throw new InvalidDataException("render groups: member reserved");
                members[i] = new(graphic, x, y, z, role, arrays.ReadUInt32());
            }
            templates.Add(new(id, members));
        }
        var result = new RenderGroupCatalog(templates);
        if (arrays.BaseStream.Position != arrays.BaseStream.Length || result.Sha256 != table.SourceSetSha256)
            throw new InvalidDataException("render groups: unused arrays/source hash");
        return result;
    }
}
