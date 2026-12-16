using System.Runtime.InteropServices;

namespace Uo.Pack;

/// <summary>
/// Facet overlays (pack revision 1.7): a facet with a <see cref="FacetInfo.Base"/> stores only the blocks that differ
/// from its base facet. In its region files a block offset of <see cref="InheritOffset"/> takes the base's same block, 0
/// is an empty block (it may blank a base block) and anything else is the overlay's own record. Regions in
/// <see cref="FacetInfo.InheritedRegions"/> have no file; every other region of an overlay must have one. The base has
/// the same size and no base of its own. See docs/dev/pack-format.md.
/// </summary>
public static class FacetOverlay
{
    /// <summary>Block offset of an overlay block that is the base facet's same block.</summary>
    public const uint InheritOffset = 0xFFFFFFFF;

    public static int RegionsX(FacetInfo f) => (f.BlocksX + f.RegionBlocks - 1) / f.RegionBlocks;
    public static int RegionsY(FacetInfo f) => (f.BlocksY + f.RegionBlocks - 1) / f.RegionBlocks;

    /// <summary>Throws (a "convert again" error) when a facet breaks the base rules.</summary>
    public static void Validate(IReadOnlyList<FacetInfo> facets)
    {
        foreach (var f in facets)
        {
            var problem = Problem(f, facets);
            if (problem != null) throw new InvalidDataException($"map facet {f.Index}: {problem}; convert the pack again");
        }
    }

    /// <summary>Why <paramref name="f"/> breaks the base rules, or null when it is valid (a self-contained facet, or an
    /// overlay whose base is in <paramref name="facets"/>, has its size and no base itself, with a sorted, in-range
    /// inheritedRegions list).</summary>
    public static string? Problem(FacetInfo f, IReadOnlyList<FacetInfo> facets)
    {
        if (f.Base is not int b) return f.InheritedRegions is { Count: > 0 } ? "inheritedRegions without a base" : null;
        if (b == f.Index) return "is its own base";
        FacetInfo? bf = null;
        foreach (var x in facets)
            if (x.Index == b) { bf = x; break; }
        if (bf == null) return $"base facet {b} is not in the pack";
        if (bf.Base != null) return $"base facet {b} has a base itself (overlay chains are not supported)";
        if (bf.Width != f.Width || bf.Height != f.Height || bf.BlocksX != f.BlocksX || bf.BlocksY != f.BlocksY || bf.RegionBlocks != f.RegionBlocks)
            return $"{f.Width}x{f.Height} ({f.BlocksX}x{f.BlocksY} blocks, {f.RegionBlocks}-block regions) differs from base facet {b} " +
                   $"{bf.Width}x{bf.Height} ({bf.BlocksX}x{bf.BlocksY} blocks, {bf.RegionBlocks}-block regions)";
        if (f.RegionBlocks <= 0) return "regionBlocks must be positive";
        int rxc = RegionsX(f), ryc = RegionsY(f);
        int[]? prev = null;
        foreach (var p in f.InheritedRegions ?? [])
        {
            if (p is not { Length: 2 } || (uint)p[0] >= (uint)rxc || (uint)p[1] >= (uint)ryc) return "inheritedRegions holds an entry outside the facet";
            if (prev != null && Compare(prev, p) >= 0) return "inheritedRegions is not sorted by rx, then ry, without repeats";
            prev = p;
        }
        return null;
    }

    static int Compare(int[] a, int[] b) => a[0] != b[0] ? a[0].CompareTo(b[0]) : a[1].CompareTo(b[1]);

    /// <summary>True when region (rx, ry) of overlay <paramref name="f"/> has no file and is wholly the base's.</summary>
    public static bool IsInherited(FacetInfo f, int rx, int ry)
    {
        var list = f.InheritedRegions;
        if (f.Base == null || list == null) return false;
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var p = list[mid];
            int c = p[0] != rx ? p[0].CompareTo(rx) : p[1].CompareTo(ry);
            if (c == 0) return true;
            if (c < 0) lo = mid + 1;
            else hi = mid - 1;
        }
        return false;
    }

    /// <summary>Per region (index ry * RegionsX + rx): wholly inherited. Null for a self-contained facet.</summary>
    public static bool[]? InheritedMask(FacetInfo f)
    {
        if (f.Base == null) return null;
        int rxc = RegionsX(f);
        var mask = new bool[rxc * RegionsY(f)];
        foreach (var p in f.InheritedRegions ?? []) mask[p[1] * rxc + p[0]] = true;
        return mask;
    }

    /// <summary>The <c>inheritedRegions</c> list for a set of (rx, ry) pairs, in the sorted order the readers check.</summary>
    public static List<int[]> SortedRegions(IEnumerable<(int Rx, int Ry)> regions)
        => regions.Distinct().OrderBy(r => r.Rx).ThenBy(r => r.Ry).Select(r => new[] { r.Rx, r.Ry }).ToList();

    /// <summary>The files region (rx, ry) of <paramref name="f"/> is read from (<paramref name="baseDir"/> null for a
    /// self-contained facet): <paramref name="path"/> alone for a self-contained facet or a wholly inherited region (then
    /// the base's file); for an overlay region its own file, to compose over <paramref name="basePath"/>.</summary>
    public static void RegionSource(FacetInfo f, string facetDir, string? baseDir, int rx, int ry, out string path, out string? basePath)
    {
        basePath = null;
        if (baseDir == null || f.Base == null) { path = PackConst.RegionPath(facetDir, rx, ry); return; }
        if (IsInherited(f, rx, ry)) { path = PackConst.RegionPath(baseDir, rx, ry); return; }
        path = PackConst.RegionPath(facetDir, rx, ry);
        basePath = PackConst.RegionPath(baseDir, rx, ry);
    }

    /// <summary>Directory of facet <paramref name="index"/> in a pack.</summary>
    public static string FacetDir(string packDir, int index) => Path.Combine(packDir, "map", index.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Composes an overlay region into a self-contained logical region (Kind-0 layout): the overlay's headers, then each
    /// block from the overlay or, for <see cref="InheritOffset"/>, from <paramref name="baseLogical"/>. Both inputs are
    /// logical region bytes (<see cref="RegionFile.DecompressInto"/>). <paramref name="dest"/> is reused or replaced as in
    /// DecompressInto (pooled: BufferPool.RentShared, LargeUse.Region); it must not be either input. Returns the length.
    /// </summary>
    public static int ComposeInto(ReadOnlySpan<byte> overlay, ReadOnlySpan<byte> baseLogical, ref byte[] dest, bool pooled = false)
    {
        int hs = StructIo.SizeOf<FileHeader>(), table = hs + StructIo.SizeOf<RegionHeader>();
        var oh = ReadHeader(overlay, "overlay");
        var bh = ReadHeader(baseLogical, "base");
        if (oh.BlocksW != bh.BlocksW || oh.BlocksH != bh.BlocksH || oh.Rx != bh.Rx || oh.Ry != bh.Ry)
            throw new InvalidDataException($"overlay region {oh.Rx},{oh.Ry} ({oh.BlocksW}x{oh.BlocksH}) does not match its base region {bh.Rx},{bh.Ry} ({bh.BlocksW}x{bh.BlocksH}); convert the pack again");
        int n = oh.BlocksW * oh.BlocksH;
        var oOff = MemoryMarshal.Cast<byte, uint>(Checked(overlay, table, n * 4));
        var bOff = MemoryMarshal.Cast<byte, uint>(Checked(baseLogical, table, n * 4));

        int total = table + n * 4;
        for (int i = 0; i < n; i++)
        {
            uint o = oOff[i];
            if (o == InheritOffset) total += RecordLength(baseLogical, bOff[i]);
            else total += RecordLength(overlay, o);
        }

        RegionFile.EnsureBuffer(ref dest, total, pooled);
        var d = dest.AsSpan(0, total);
        overlay.Slice(0, table).CopyTo(d);
        var dOff = MemoryMarshal.Cast<byte, uint>(d.Slice(table, n * 4));
        int pos = table + n * 4;
        for (int i = 0; i < n; i++)
        {
            uint o = oOff[i];
            ReadOnlySpan<byte> src = overlay;
            if (o == InheritOffset) { src = baseLogical; o = bOff[i]; }
            int len = RecordLength(src, o);
            if (len == 0) { dOff[i] = 0; continue; }
            src.Slice((int)o, len).CopyTo(d.Slice(pos));
            dOff[i] = (uint)pos;
            pos += len;
        }
        return total;
    }

    static RegionHeader ReadHeader(ReadOnlySpan<byte> logical, string what)
    {
        int hs = StructIo.SizeOf<FileHeader>();
        var fh = MemoryMarshal.Read<FileHeader>(Checked(logical, 0, hs + StructIo.SizeOf<RegionHeader>()));
        if (fh.Magic != PackConst.MagicRegion || fh.Kind != FileKind.Raw) throw new InvalidDataException($"{what} region: not a logical region file");
        return MemoryMarshal.Read<RegionHeader>(logical.Slice(hs));
    }

    // a block record: 64 land cells, u16 static count, u16 pad, the statics. 0 = no record.
    static int RecordLength(ReadOnlySpan<byte> logical, uint offset)
    {
        if (offset == 0) return 0;
        if (offset == InheritOffset) throw new InvalidDataException("base region holds an inherit marker; convert the pack again");
        const int head = PackConst.CellsPerBlock * 4 + 4;
        int count = MemoryMarshal.Read<ushort>(Checked(logical, (int)Math.Min(offset, int.MaxValue), head).Slice(head - 4));
        int len = head + count * 8;
        Checked(logical, (int)offset, len);
        return len;
    }

    static ReadOnlySpan<byte> Checked(ReadOnlySpan<byte> s, int start, int length)
    {
        if (start < 0 || length < 0 || (long)start + length > s.Length) throw new InvalidDataException("region record outside the file; convert the pack again");
        return s.Slice(start, length);
    }
}

/// <summary>
/// Composed region reads for tools and tests (the converter's verify and placements, unit tests): an overlay facet's
/// regions come back self-contained, with inherited blocks taken from the base facet. The client's MapLoader and the GPU
/// renderer compose the same way on their pooled paths (<see cref="FacetOverlay.ComposeInto"/>).
/// </summary>
public sealed class FacetRegions
{
    readonly string _packDir;
    readonly Dictionary<int, FacetInfo> _facets = new();

    /// <summary>Checks the base rules (<see cref="FacetOverlay.Validate"/>).</summary>
    public FacetRegions(string packDir, IReadOnlyList<FacetInfo> facets)
    {
        FacetOverlay.Validate(facets);
        _packDir = packDir;
        foreach (var f in facets) _facets[f.Index] = f;
    }

    /// <summary>From the pack's manifest.json.</summary>
    public static FacetRegions Open(string packDir) => new(packDir, ManifestFileIo.Read(Path.Combine(packDir, "manifest.json")).Facets);

    public FacetInfo Facet(int index) => _facets.TryGetValue(index, out var f) ? f : throw new InvalidDataException($"map facet {index} is not in the pack");

    /// <summary>The file region (rx, ry) of <paramref name="facet"/> is read from: its own, or the base's for an inherited region.</summary>
    public string SourcePath(int facet, int rx, int ry)
    {
        var f = Facet(facet);
        int owner = FacetOverlay.IsInherited(f, rx, ry) ? f.Base!.Value : facet;
        return PackConst.RegionPath(FacetOverlay.FacetDir(_packDir, owner), rx, ry);
    }

    /// <summary>Region (rx, ry) of <paramref name="facet"/>, composed: no block is <see cref="BlockData.IsInherited"/>, and
    /// the header names <paramref name="facet"/>. A missing file that the facet does not list as inherited throws.</summary>
    public (RegionHeader Header, BlockData[] Blocks) Read(int facet, int rx, int ry)
    {
        var f = Facet(facet);
        if (f.Base is not int b) return ReadFile(facet, rx, ry);
        if (FacetOverlay.IsInherited(f, rx, ry))
        {
            var (bh, bb) = ReadFile(b, rx, ry);
            bh.Facet = (ushort)facet;
            return (bh, bb);
        }
        var (h, blocks) = ReadFile(facet, rx, ry);
        var (baseHeader, baseBlocks) = ReadFile(b, rx, ry);
        if (baseHeader.BlocksW != h.BlocksW || baseHeader.BlocksH != h.BlocksH)
            throw new InvalidDataException($"map/{facet}/r_{rx}_{ry}.bin: {h.BlocksW}x{h.BlocksH} blocks, its base region {baseHeader.BlocksW}x{baseHeader.BlocksH}; convert the pack again");
        for (int i = 0; i < blocks.Length; i++)
            if (blocks[i].IsInherited) blocks[i] = baseBlocks[i];
        return (h, blocks);
    }

    (RegionHeader, BlockData[]) ReadFile(int facet, int rx, int ry)
    {
        var path = PackConst.RegionPath(FacetOverlay.FacetDir(_packDir, facet), rx, ry);
        if (!File.Exists(path))
            throw new InvalidDataException($"map/{facet}/r_{rx}_{ry}.bin is missing{(Facet(facet).Base != null ? " and not listed in inheritedRegions" : "")}; convert the pack again");
        var (h, blocks) = RegionFile.Read(path);
        if (Facet(facet).Base == null)
            foreach (var blk in blocks)
                if (blk.IsInherited) throw new InvalidDataException($"map/{facet}/r_{rx}_{ry}.bin: inherit marker in a facet without a base; convert the pack again");
        return (h, blocks);
    }
}
