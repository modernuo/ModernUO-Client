using System.Runtime.InteropServices;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uo.Pack;

namespace Uo.Converter;

public static class MapConvert
{
    public sealed record Stats(int Facet, int Width, int Height, int Regions, int Blocks, long Statics, long Bytes, double Seconds);

    private const int MapBlockBytes = 4 + 64 * 3; // header + MapCells[64]
    private const int StaticRecBytes = 7;          // StaticsBlock

    /// <summary>Facets the client actually has: those whose source files <see cref="FacetSources.Resolve"/> finds (a map
    /// file on disk; below 6.0.0.0 Trammel is map0, as ModernUO's <c>maps.enablePre6000Trammel</c>). ClassicUO's
    /// unconditional map1 := map0 fallback is not followed for newer clients.</summary>
    public static IEnumerable<int> AvailableFacets(UOFileManager fm)
    {
        for (int i = 0; i < MapLoader.MAPS_COUNT; i++)
            if (FacetSources.Resolve(fm, i) != null && (ConvertOptions.Facets == null || ConvertOptions.Facets.Contains(i))) yield return i;
    }

    /// <summary>
    /// The base facet of each overlay facet this run writes (facet overlays, pack revision 1.7): --facet-base, else 1=0
    /// when facets 0 and 1 both convert with the same size. Throws when a pair breaks the base rules (the base converts in
    /// this run, has no base itself, differs from the overlay and has its size).
    /// </summary>
    public static Dictionary<int, int> Bases(UOFileManager fm, IReadOnlyCollection<int> facets)
    {
        bool SameSize(int a, int b) => fm.Maps.MapsDefaultSize[a, 0] == fm.Maps.MapsDefaultSize[b, 0] && fm.Maps.MapsDefaultSize[a, 1] == fm.Maps.MapsDefaultSize[b, 1];
        // a partial conversion (--regions n) leaves regions without a file; an overlay would list none of them as inherited
        bool partial = ConvertOptions.MaxRegions != int.MaxValue;
        if (partial && ConvertOptions.FacetBases is { Count: > 0 }) throw new InvalidOperationException("--facet-base cannot be combined with --regions: a partial conversion has regions with no file");
        var bases = ConvertOptions.FacetBases ?? (!partial && facets.Contains(0) && facets.Contains(1) && SameSize(0, 1) ? new() { [1] = 0 } : new());
        foreach (var (overlay, b) in bases)
        {
            string? problem = !facets.Contains(overlay) ? "the overlay facet is not converted in this run"
                : !facets.Contains(b) ? "the base facet is not converted in this run"
                : overlay == b ? "a facet cannot be its own base"
                : bases.ContainsKey(b) ? "the base facet is an overlay itself (no chains)"
                : !SameSize(overlay, b) ? "the facets differ in size"
                : null;
            if (problem != null) throw new InvalidOperationException($"--facet-base {overlay}={b}: {problem}");
        }
        return bases;
    }

    /// <summary>
    /// Refuses a run that rewrites a base facet while an overlay facet already in <paramref name="outDir"/> names it as base
    /// and is not in the run: the overlay would inherit from the new base, with stale inherited markers.
    /// </summary>
    public static void CheckOnDiskOverlays(string outDir, IReadOnlyCollection<int> facets)
    {
        var mapDir = Path.Combine(outDir, "map");
        if (!Directory.Exists(mapDir)) return;
        foreach (var d in Directory.EnumerateDirectories(mapDir))
        {
            if (!int.TryParse(Path.GetFileName(d), out int overlay) || facets.Contains(overlay) || !File.Exists(Path.Combine(d, "facet.json"))) continue;
            var info = FacetFileIo.Read(d);
            if (info.Base is int b && facets.Contains(b))
                throw new InvalidOperationException($"facet {overlay} in {outDir} is an overlay on facet {b}, which this run rewrites; add {overlay} to --facets (or convert both facets) so the overlay is written again");
        }
    }

    /// <summary>Base facets first, so every overlay's base is on disk when the overlay is written.</summary>
    public static IEnumerable<int> InWriteOrder(IEnumerable<int> facets, IReadOnlyDictionary<int, int> bases)
    {
        var list = facets.ToList();
        return list.Where(f => !bases.ContainsKey(f)).Concat(list.Where(bases.ContainsKey));
    }

    /// <summary>True when two blocks are byte-identical (both empty, or equal land cells and statics in the same order).</summary>
    public static bool SameBlock(in BlockData a, in BlockData b)
    {
        if (a.IsEmpty || b.IsEmpty) return a.IsEmpty && b.IsEmpty && !a.IsInherited && !b.IsInherited;
        return MemoryMarshal.AsBytes(a.Land.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.Land.AsSpan())) &&
               MemoryMarshal.AsBytes(a.Statics.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.Statics.AsSpan()));
    }

    public static Stats Facet(UOFileManager fm, int facet, string outDir) => Facet(fm, facet, outDir, baseFacet: null);

    /// <summary>
    /// Converts one facet. With <paramref name="baseFacet"/> (already written to <paramref name="outDir"/>, self-contained,
    /// the same size) the facet is written as an overlay on it (FacetOverlay): a block whose land cells and statics are
    /// byte-identical to the base's same block is written as inherited, and a region with no other block gets no file and
    /// is listed in facet.json's inheritedRegions. Region files of this facet left from an earlier run are removed.
    /// </summary>
    public static Stats Facet(UOFileManager fm, int facet, string outDir, int? baseFacet)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var src = FacetSources.Resolve(fm, facet) ?? throw new InvalidOperationException($"facet {facet} has no map file");
        int bw = fm.Maps.MapsDefaultSize[facet, 0] >> 3, bh = fm.Maps.MapsDefaultSize[facet, 1] >> 3;
        // Base files first, then the diffs on top.
        var table = FacetTable.Build(fm, src, bw, bh, ClientLoad.MapDiffs);
        Console.WriteLine($"  facet {facet}: {Path.GetFileName(src.Map)}{(src.FileIndex != facet ? $" (file index {src.FileIndex})" : "")}, " +
                          $"{(src.StaIdx != null ? $"{Path.GetFileName(src.StaIdx)} + {Path.GetFileName(src.Statics)}" : "no statics")}" +
                          (table.LandPatches + table.StaticPatches > 0 ? $"; diffs applied as ModernUO serves them: {table.LandPatches} land blocks, {table.StaticPatches} static blocks" : "") +
                          (table.BadStaticEntries > 0 ? $"; {table.BadStaticEntries} static index entries out of range (read as empty)" : ""));
        var info = new FacetInfo
        {
            Index = facet, Width = fm.Maps.MapsDefaultSize[facet, 0], Height = fm.Maps.MapsDefaultSize[facet, 1],
            BlocksX = bw, BlocksY = bh, RegionBlocks = PackConst.RegionBlocks,
        };

        var dir = Path.Combine(outDir, "map", facet.ToString());
        Directory.CreateDirectory(dir);
        string? baseDir = null;
        if (baseFacet is int b)
        {
            baseDir = Path.Combine(outDir, "map", b.ToString());
            var bi = FacetFileIo.Read(baseDir);
            info.Base = b;
            var problem = FacetOverlay.Problem(info, [info, bi]);
            if (problem != null) throw new InvalidOperationException($"facet {facet} cannot be an overlay on facet {b}: {problem}");
        }
        // stale region files (an earlier conversion of this folder) must not survive as regions this run inherits
        PackOutputFiles.DeleteFiles(dir, "r_*.bin");

        int rxCount = (bw + PackConst.RegionBlocks - 1) / PackConst.RegionBlocks;
        int ryCount = (bh + PackConst.RegionBlocks - 1) / PackConst.RegionBlocks;
        long statics = 0, bytes = 0;
        int blocksWritten = 0, blocksOwn = 0;
        var inherited = new System.Collections.Concurrent.ConcurrentBag<(int, int)>();

        Parallel.For(0, Math.Min(rxCount * ryCount, ConvertOptions.MaxRegions), ConvertOptions.Par, r =>
        {
            int rx = r % rxCount, ry = r / rxCount;
            int bx0 = rx * PackConst.RegionBlocks, by0 = ry * PackConst.RegionBlocks;
            int w = Math.Min(PackConst.RegionBlocks, bw - bx0), h = Math.Min(PackConst.RegionBlocks, bh - by0);
            var blocks = new BlockData[w * h];
            long st = 0;
            int nb = 0;
            var tmp = new List<StaticCell>(64);
            for (int by = 0; by < h; by++)
                for (int bx = 0; bx < w; bx++)
                {
                    // UO block numbering is column-major: block = x * blocksY + y.
                    int id = (bx0 + bx) * bh + (by0 + by);
                    if (table.LandSrc[id] == FacetTable.None) continue;
                    var cells = table.Sources[table.LandSrc[id]].AsSpan((int)table.LandOff[id] + 4, 64 * 3);
                    var land = new LandCell[PackConst.CellsPerBlock];
                    for (int c = 0; c < 64; c++)
                        land[c] = new LandCell { TileId = (ushort)((cells[c * 3] | (cells[c * 3 + 1] << 8)) & 0x3FFF), Z = (sbyte)cells[c * 3 + 2] };

                    tmp.Clear();
                    if (table.StaSrc[id] != FacetTable.None) // offset 0 is valid; the range was checked when the table was built
                    {
                        var sb = table.Sources[table.StaSrc[id]];
                        int start = table.StaOff[id], end = start + table.StaCount[id] * StaticRecBytes;
                        for (int p = start; p < end; p += StaticRecBytes)
                        {
                            ushort g = (ushort)(sb[p] | (sb[p + 1] << 8));
                            byte x = sb[p + 2], y = sb[p + 3];
                            // Same filter ClassicUO's Chunk.Load applies.
                            if (g == 0 || g == 0xFFFF || x > 7 || y > 7) continue;
                            tmp.Add(new StaticCell { Graphic = g, X = x, Y = y, Z = (sbyte)sb[p + 4], Hue = (ushort)(sb[p + 5] | (sb[p + 6] << 8)) });
                        }
                    }
                    blocks[by * w + bx] = new BlockData(land, tmp.ToArray());
                    st += tmp.Count;
                    nb++;
                }

            Interlocked.Add(ref statics, st);
            Interlocked.Add(ref blocksWritten, nb);
            int own = w * h;
            if (baseDir != null)
            {
                var (baseHeader, baseBlocks) = RegionFile.Read(PackConst.RegionPath(baseDir, rx, ry));
                if (baseHeader.BlocksW != w || baseHeader.BlocksH != h) throw new InvalidOperationException($"facet {facet} region {rx},{ry}: base region size differs");
                own = 0;
                for (int i = 0; i < blocks.Length; i++)
                {
                    if (SameBlock(in blocks[i], in baseBlocks[i])) blocks[i] = BlockData.Inherit;
                    else own++;
                }
                if (own == 0)
                {
                    inherited.Add((rx, ry));
                    return;
                }
            }
            Interlocked.Add(ref blocksOwn, own);

            var header = new RegionHeader { Facet = (ushort)facet, Rx = (ushort)rx, Ry = (ushort)ry, BlocksW = (ushort)w, BlocksH = (ushort)h };
            var path = PackConst.RegionPath(dir, rx, ry);
            RegionFile.Write(path, in header, blocks, ConvertOptions.CompressRegions);
            Interlocked.Add(ref bytes, new FileInfo(path).Length);
        });

        if (baseFacet != null)
        {
            info.InheritedRegions = FacetOverlay.SortedRegions(inherited);
            Console.WriteLine($"  facet {facet}: overlay on facet {baseFacet}: {blocksOwn} own blocks, {inherited.Count} regions wholly inherited (no file)");
        }
        FacetFileIo.Write(dir, info);

        return new Stats(facet, info.Width, info.Height, Math.Min(rxCount * ryCount, ConvertOptions.MaxRegions), blocksWritten, statics, bytes, sw.Elapsed.TotalSeconds);
    }
}
