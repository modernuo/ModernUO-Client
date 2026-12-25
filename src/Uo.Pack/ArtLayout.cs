using System.Runtime.InteropServices;

namespace Uo.Pack;

/// <summary>
/// Lays the art of a pack out again in id order, as a fresh conversion does. A pack that keeps the places of the release
/// before (Uo.Converter --previous) puts new art on its newest pages, and each of those can add a page to a screen. The
/// client builds this layout into its own cache; the pack is only read.
/// </summary>
public static class ArtLayout
{
    /// <summary>Part of the cache folder's name: raise it when a layout built by older code must not be used.</summary>
    public const int Version = 1;
    /// <summary>zstd level of the pages: about 25 ms a page instead of 540, for 18 % more disk.</summary>
    public const int ZstdLevel = 3;
    private const int G = PackConst.Gutter;

    /// <summary>One sprite rect (several ids may share it).</summary>
    public readonly record struct Cell(SpriteEntry From, int Page, int X, int Y);

    public sealed class Plan
    {
        public SpriteEntry[] Entries { get; internal init; } = [];
        /// <summary>By new page: the rects on it.</summary>
        public List<Cell>[] Pages { get; internal init; } = [];
    }

    /// <summary>Distinct rects with the lowest and highest id that name them, by lowest id.</summary>
    private static List<(SpriteEntry E, int Low, int High)> Rects(ReadOnlySpan<SpriteEntry> table)
    {
        var at = new Dictionary<(int, int, int), int>();
        var res = new List<(SpriteEntry, int, int)>();
        for (int i = 0; i < table.Length; i++)
        {
            ref readonly var e = ref table[i];
            if (!e.Present) continue;
            if (at.TryAdd((e.Page, e.X, e.Y), res.Count)) { res.Add((e, i, i)); continue; }
            ref var first = ref CollectionsMarshal.AsSpan(res)[at[(e.Page, e.X, e.Y)]];
            if (first.Item1.W != e.W || first.Item1.H != e.H) throw new InvalidDataException($"sprites {first.Item2} and {i} share a place with different sizes");
            first.Item3 = i;
        }
        return res;
    }

    /// <summary>
    /// Sprites that lie more than one page above a sprite with a later id. A fresh conversion has none: it fills pages in
    /// id order and keeps only the page before open.
    /// </summary>
    public static int Strays(ReadOnlySpan<SpriteEntry> table)
    {
        var rects = Rects(table);
        var lowestAfter = new int[rects.Count + 1]; // the lowest page of rect i and all rects with later lowest ids
        lowestAfter[^1] = int.MaxValue;
        for (int i = rects.Count - 1; i >= 0; i--) lowestAfter[i] = Math.Min(lowestAfter[i + 1], rects[i].E.Page);
        int strays = 0;
        foreach (var r in rects)
        {
            // the first rect all of whose ids come after all of r's: which id of a shared rect was packed is not known
            int lo = 0, hi = rects.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (rects[mid].Low > r.High) hi = mid;
                else lo = mid + 1;
            }
            if (lowestAfter[lo] < r.E.Page - 1) strays++;
        }
        return strays;
    }

    /// <summary>The new places: the converter's packing rules (AtlasBuilder.Build), sprites by their lowest id.</summary>
    public static Plan Create(ReadOnlySpan<SpriteEntry> table, int side)
    {
        var packers = new List<SkylinePacker>();
        var pages = new List<List<Cell>>();
        var places = new Dictionary<(int, int, int), (int Page, int X, int Y)>();
        int Open() { packers.Add(new SkylinePacker(side, side)); pages.Add([]); return packers.Count - 1; }
        int cur = Open(), prev = -1;
        foreach (var (e, low, _) in Rects(table))
        {
            if (e.W == 0 || e.H == 0 || e.X < G || e.Y < G || e.X + e.W + G > side || e.Y + e.H + G > side)
                throw new InvalidDataException($"sprite {low} lies outside its page");
            int w = e.W + 2 * G, h = e.H + 2 * G, page, x, y;
            if (packers[cur].TryInsert(w, h, out x, out y)) page = cur;
            else if (prev >= 0 && packers[prev].TryInsert(w, h, out x, out y)) page = prev;
            else
            {
                prev = cur;
                page = cur = Open();
                packers[cur].TryInsert(w, h, out x, out y); // fits: checked above
            }
            pages[page].Add(new Cell(e, page, x + G, y + G));
            places[(e.Page, e.X, e.Y)] = (page, x + G, y + G);
        }
        var entries = table.ToArray();
        foreach (ref var e in entries.AsSpan())
            if (e.Present) (e.Page, e.X, e.Y) = places[(e.Page, e.X, e.Y)] is var (p, x, y) ? ((ushort)p, (ushort)x, (ushort)y) : default;
        return new Plan { Entries = entries, Pages = [.. pages] };
    }

    /// <summary>
    /// Writes the pages of <paramref name="plan"/> and then sprites.bin into <paramref name="outDir"/>, one page at a time
    /// on the calling thread. Every page is read back and compared with the pack's texels.
    /// </summary>
    /// <param name="artDir">The pack's art folder (B5G5R5A1 pages of <paramref name="side"/> with <paramref name="mips"/> levels).</param>
    public static unsafe void Build(string artDir, Plan plan, string outDir, int side, int mips, int chunkBytes, CancellationToken cancel)
    {
        int texels = side * side, chain = AtlasPage.ChainBytes(side, mips), chain16 = AtlasPage.ChainBytes(side, mips, PixelFormat.B5G5R5A1);
        // Native memory: tens of megabytes on the large object heap would bring full collections into a running game.
        const int Kept = 3;
        nuint total = (nuint)chain + (nuint)chain16 * 2 + (nuint)texels * 2 * Kept;
        byte* memory = (byte*)NativeMemory.Alloc(total);
        try
        {
            var rgba = new Span<byte>(memory, chain);
            var page = new Span<byte>(memory + chain, chain16);
            var check = new Span<byte>(memory + chain + chain16, chain16);
            byte* sources = memory + chain + (nint)chain16 * 2;
            var held = new int[Kept];
            var used = new long[Kept];
            Array.Fill(held, -1);
            long clock = 0;

            for (int p = 0; p < plan.Pages.Length; p++)
            {
                var mip0 = MemoryMarshal.Cast<byte, ushort>(page)[..texels];
                mip0.Clear();
                // by old page, so that few pages are decoded more than once
                foreach (var group in plan.Pages[p].GroupBy(c => (int)c.From.Page).OrderBy(g => g.Key))
                {
                    cancel.ThrowIfCancellationRequested();
                    var src = Source(group.Key);
                    foreach (var c in group) Copy(src, c.From.X, c.From.Y, mip0, c.X, c.Y, c.From.W, c.From.H, side);
                }
                PagePixels.DecodeB5G5R5A1(mip0, MemoryMarshal.Cast<byte, uint>(rgba)[..texels]);
                PagePixels.BuildMips(rgba, side, mips);
                PagePixels.EncodeB5G5R5A1(rgba, page);
                cancel.ThrowIfCancellationRequested();
                var path = PackConst.PagePath(outDir, p);
                AtlasPage.Write(path, side, mips, PixelFormat.B5G5R5A1, page, FileKind.ChunkedZstd, chunkBytes, level: ZstdLevel);
                cancel.ThrowIfCancellationRequested();
                AtlasPage.Read(path, check);
                if (!check.SequenceEqual(page)) throw new InvalidDataException($"{path} does not read back as written");
                var stored = MemoryMarshal.Cast<byte, ushort>(check)[..texels];
                foreach (var group in plan.Pages[p].GroupBy(c => (int)c.From.Page).OrderBy(g => g.Key))
                {
                    cancel.ThrowIfCancellationRequested();
                    var src = Source(group.Key);
                    foreach (var c in group)
                        if (!Same(src, c.From.X, c.From.Y, stored, c.X, c.Y, c.From.W, c.From.H, side))
                            throw new InvalidDataException($"{path}: a sprite at {c.X},{c.Y} differs from the pack");
                }
            }
            cancel.ThrowIfCancellationRequested();
            SpriteTable.Write(Path.Combine(outDir, "sprites.bin"), plan.Entries);

            ReadOnlySpan<ushort> Source(int old)
            {
                int slot = Array.IndexOf(held, old);
                if (slot < 0)
                {
                    slot = 0;
                    for (int i = 1; i < Kept; i++) if (used[i] < used[slot]) slot = i;
                    held[slot] = -1;
                    var into = new Span<byte>(sources + (nint)slot * texels * 2, texels * 2);
                    var path = PackConst.PagePath(artDir, old);
                    using var s = AtlasPage.OpenChain(path, out var h);
                    if (h.Format != PixelFormat.B5G5R5A1 || h.Width != side || h.Height != side) throw new InvalidDataException($"{path}: another page format or size than page 0");
                    s.ReadExactly(into);
                    held[slot] = old;
                }
                used[slot] = ++clock;
                return new ReadOnlySpan<ushort>(sources + (nint)slot * texels * 2, texels);
            }
        }
        finally { NativeMemory.Free(memory); }
    }

    // a cell with its gutters, which hold copies of the sprite's edge
    private static void Copy(ReadOnlySpan<ushort> src, int sx, int sy, Span<ushort> dst, int dx, int dy, int w, int h, int side)
    {
        for (int y = -G; y < h + G; y++)
            src.Slice((sy + y) * side + sx - G, w + 2 * G).CopyTo(dst[((dy + y) * side + dx - G)..]);
    }

    private static bool Same(ReadOnlySpan<ushort> src, int sx, int sy, ReadOnlySpan<ushort> dst, int dx, int dy, int w, int h, int side)
    {
        for (int y = -G; y < h + G; y++)
            if (!src.Slice((sy + y) * side + sx - G, w + 2 * G).SequenceEqual(dst.Slice((dy + y) * side + dx - G, w + 2 * G))) return false;
        return true;
    }
}
