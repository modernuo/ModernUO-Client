using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

public sealed class PreviousPackException(string message) : Exception(message);

/// <summary>Content identity of a sprite: MD5 of its trimmed RGBA texels, size, trim and original size. Animation frames
/// pass 0 for the original size: frames that differ only in it share one rect.</summary>
public readonly record struct CellKey(UInt128 Hash)
{
    public static CellKey Of(ReadOnlySpan<uint> pixels, int w, int h, int trimX, int trimY, int origW, int origH)
    {
        Span<byte> hash = stackalloc byte[16];
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        md5.AppendData(MemoryMarshal.AsBytes(pixels));
        md5.AppendData(MemoryMarshal.AsBytes(stackalloc int[] { w, h, trimX, trimY, origW, origH }));
        md5.GetHashAndReset(hash);
        return new CellKey(MemoryMarshal.Read<UInt128>(hash));
    }
}

/// <summary>
/// The pack of the release before (--previous). A sprite or frame whose content it already holds keeps its page and
/// position, so players do not download old art again. The pack is only read, and its files are checked against its
/// manifest first, because its pages are copied into the new pack.
/// </summary>
public sealed class PreviousPack
{
    public PreviousAtlas? Art { get; private init; }
    public PreviousAtlas? Tex { get; private init; }
    public PreviousAnims? Anims { get; private init; }

    /// <param name="stages">The stages this run converts; only "art", "tex" and "anims" matter.</param>
    public static PreviousPack Open(string dir, string outDir, IReadOnlySet<string> stages)
    {
        CheckOptions(stages.Contains("anims"));
        try
        {
            string root = PublishedPacks.Canonical(dir), target = PublishedPacks.Canonical(outDir);
            if (PublishedPacks.IsSameOrUnder(target, root) || PublishedPacks.IsSameOrUnder(root, target))
                throw new PreviousPackException($"--out {outDir} and the previous pack {dir} must be separate folders");
            var manifestPath = Path.Combine(root, PackOutputFiles.ManifestFile);
            if (!File.Exists(manifestPath)) throw new PreviousPackException($"{dir} has no {PackOutputFiles.ManifestFile}, so it is not a pack");
            var listed = new Dictionary<string, ManifestFile>(StringComparer.OrdinalIgnoreCase);
            var manifest = ManifestFileIo.Read(manifestPath);
            foreach (var f in manifest.Files ?? [])
                if (f?.Path != null && !listed.TryAdd(f.Path, f)) throw new PreviousPackException($"{manifestPath} is damaged: it lists {f.Path} twice");
            RenderMetadataConvert.ValidateManifest(manifest); // the same rule as for a pack that is signed or verified
            PreviousAtlas? Atlas(string stage, string table) => stages.Contains(stage)
                ? PreviousAtlas.Load(Path.Combine(root, stage), table, CheckFolder(root, stage, [table], listed))
                : null;
            return new PreviousPack
            {
                Art = Atlas("art", "sprites.bin"),
                Tex = Atlas("tex", "texmaps.bin"),
                Anims = stages.Contains("anims")
                    ? PreviousAnims.Load(Path.Combine(root, "anim"), CheckFolder(root, "anim", [AnimTableFile.FileName, AnimPaletteFile.FileName], listed))
                    : null,
            };
        }
        catch (AggregateException e) when (e.InnerException is { } inner && Unreadable(inner)) // from the parallel loops
        {
            throw new PreviousPackException(Describe(dir, inner));
        }
        catch (Exception e) when (Unreadable(e))
        {
            throw new PreviousPackException(Describe(dir, e));
        }
    }

    private static bool Unreadable(Exception e) =>
        e is PreviousPackException or IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or System.Text.Json.JsonException;

    private static string Describe(string dir, Exception e) => e is PreviousPackException ? e.Message : $"{dir}: {e.Message}";

    private static void CheckOptions(bool anims)
    {
        if (ConvertOptions.PartialPages) throw new PreviousPackException("--pages cannot be used with --previous");
        if (!ConvertOptions.ChunkedPages) throw new PreviousPackException("--raw-pages cannot be used with --previous");
        if (ConvertOptions.Format != PixelFormat.B5G5R5A1) throw new PreviousPackException($"--previous needs the page format b5g5r5a1, not {ConvertOptions.Format}");
        if (anims && (!ConvertOptions.AnimIndexed || ConvertOptions.IndexedMips)) throw new PreviousPackException("--previous needs indexed8 animation pages without mips");
    }

    /// <summary>Checks the folder's tables and pages against the manifest and returns the number of pages.</summary>
    private static int CheckFolder(string root, string folder, string[] tables, Dictionary<string, ManifestFile> listed)
    {
        var dir = Path.Combine(root, folder);
        foreach (var t in tables)
            if (!File.Exists(Path.Combine(dir, t))) throw new PreviousPackException($"{Path.Combine(dir, t)} is missing");
        int pages = Directory.GetFiles(dir, "page_*.bin").Length;
        var files = tables.Concat(Enumerable.Range(0, pages).Select(p => Path.GetFileName(PackConst.PagePath(dir, p)))).ToArray();
        Parallel.ForEach(files, ConvertOptions.Par, name =>
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path)) throw new PreviousPackException($"{path} is missing, but there are later pages");
            if (!listed.TryGetValue($"{folder}/{name}", out var entry)) throw new PreviousPackException($"{path} is not in the pack's manifest");
            using var fs = File.OpenRead(path);
            if (Convert.ToHexStringLower(SHA256.HashData(fs)) != entry.Sha256)
                throw new PreviousPackException($"{folder}/{name} in {root} is not the file its manifest describes: the pack is damaged or was changed by hand");
        });
        return pages;
    }

    /// <summary>mip0 of a page as stored, after checking that the page has the layout this run writes.</summary>
    internal static byte[] ReadMip0(string path, int side, int mips, PixelFormat format)
    {
        using var s = AtlasPage.OpenChain(path, out var h);
        if (h.Format != format) throw new PreviousPackException($"{path}: page format {h.Format}, this run writes {format}");
        if (h.Width != side || h.Height != side || h.MipCount != mips)
            throw new PreviousPackException($"{path}: page size {h.Width} with {h.MipCount} mips, this run writes {side} with {mips}");
        if (s is not ChunkedStream c || c.Header.ChunkBytes != ConvertOptions.ChunkBytes)
            throw new PreviousPackException($"{path}: other chunk size than the {ConvertOptions.ChunkBytes} bytes this run writes");
        var data = new byte[AtlasPage.MipBytes(side, 0, format)];
        s.ReadExactly(data);
        return data;
    }

    /// <summary>Distinct rects of a table, by page.</summary>
    internal static List<(SpriteEntry E, int Index)>[] CellsByPage(string table, int pages, int side, int count, Func<int, SpriteEntry> entry)
    {
        const int G = PackConst.Gutter;
        var byPage = new List<(SpriteEntry, int)>[pages];
        for (int p = 0; p < pages; p++) byPage[p] = new();
        var seen = new HashSet<(int, int, int)>();
        for (int i = 0; i < count; i++)
        {
            var e = entry(i);
            if (!e.Present) continue;
            if (e.Page >= pages || e.W == 0 || e.H == 0 || e.X < G || e.Y < G || e.X + e.W + G > side || e.Y + e.H + G > side)
                throw new PreviousPackException($"{table}: entry {i} lies outside its page");
            if (seen.Add((e.Page, e.Y, e.X))) byPage[e.Page].Add((e, i));
        }
        foreach (var l in byPage) l.Sort((a, b) => (a.Item1.Y, a.Item1.X).CompareTo((b.Item1.Y, b.Item1.X)));
        return byPage;
    }
}

/// <summary>Art or texmaps of the previous pack: where each sprite content lies.</summary>
public sealed class PreviousAtlas
{
    public string Dir { get; private init; } = "";
    /// <summary>Page files, which may be more than the table names: a page whose art was all removed stays.</summary>
    public int PageCount { get; private init; }
    private readonly Dictionary<CellKey, SpriteEntry> _places = new();

    public bool TryFind(CellKey key, out SpriteEntry place) => _places.TryGetValue(key, out place);

    internal static PreviousAtlas Load(string dir, string table, int pages)
    {
        int side = ConvertOptions.PageSize;
        var entries = SpriteTable.Read(Path.Combine(dir, table));
        var cells = PreviousPack.CellsByPage(Path.Combine(dir, table), pages, side, entries.Length, i => entries[i]);
        var keys = new CellKey[pages][];
        Parallel.For(0, pages, ConvertOptions.Par, p =>
        {
            var px = PageCodec.DecodeB5G5R5A1(PreviousPack.ReadMip0(PackConst.PagePath(dir, p), side, ConvertOptions.MipsFor(side), PixelFormat.B5G5R5A1));
            keys[p] = cells[p].Select(c =>
            {
                var e = c.E;
                var cut = new uint[e.W * e.H];
                for (int y = 0; y < e.H; y++) px.AsSpan((e.Y + y) * side + e.X, e.W).CopyTo(cut.AsSpan(y * e.W));
                return CellKey.Of(cut, e.W, e.H, e.TrimX, e.TrimY, e.OrigW, e.OrigH);
            }).ToArray();
        });
        var res = new PreviousAtlas { Dir = dir, PageCount = pages };
        for (int p = 0; p < pages; p++)
            for (int i = 0; i < keys[p].Length; i++) res._places.TryAdd(keys[p][i], cells[p][i].E);
        return res;
    }
}

/// <summary>Animations of the previous pack: its tables, and where each frame content lies with which palette.</summary>
public sealed class PreviousAnims
{
    public string Dir { get; private init; } = "";
    public int PageCount { get; private init; }
    public AnimBodyEntry[] Bodies { get; private init; } = [];
    public AnimDirEntry[] Dirs { get; private init; } = [];
    public AnimFrameEntry[] Frames { get; private init; } = [];
    public uint[] FramePalette { get; private init; } = [];
    public ushort[] Palettes { get; private init; } = [];
    private readonly Dictionary<CellKey, (SpriteEntry Place, uint Palette)> _places = new();

    // B5G5R5A1 -> RGBA8 as the client expands it; 0 (transparent) stays 0.
    private static readonly uint[] Rgba = PageCodec.DecodeB5G5R5A1(MemoryMarshal.AsBytes(Enumerable.Range(0, 0x10000).Select(i => (ushort)i).ToArray().AsSpan()));

    public bool TryFind(CellKey key, out SpriteEntry place, out uint palette)
    {
        bool found = _places.TryGetValue(key, out var hit);
        (place, palette) = hit;
        return found;
    }

    /// <summary>Tables without pages, for tests of <see cref="AnimTables"/>: no frame content is known.</summary>
    public static PreviousAnims FromTables(AnimBodyEntry[] bodies, AnimDirEntry[] dirs, AnimFrameEntry[] frames, uint[] framePalette, ushort[] palettes) =>
        new() { Bodies = bodies, Dirs = dirs, Frames = frames, FramePalette = framePalette, Palettes = palettes };

    internal static PreviousAnims Load(string dir, int pages)
    {
        int side = ConvertOptions.AnimPageSize;
        var table = Path.Combine(dir, AnimTableFile.FileName);
        var (bodies, dirs, frames) = AnimTableFile.Read(table);
        var (framePalette, palettes) = AnimPaletteFile.Read(Path.Combine(dir, AnimPaletteFile.FileName));
        if (framePalette.Length != frames.Length)
            throw new PreviousPackException($"{table}: {frames.Length} frames, but {AnimPaletteFile.FileName} has {framePalette.Length}");
        foreach (var d in dirs)
            if ((long)d.FirstFrame + d.FrameCount > frames.Length) throw new PreviousPackException($"{table}: a direction names frames outside the table");
        var cells = PreviousPack.CellsByPage(table, pages, side, frames.Length, i => frames[i].Sprite);
        var keys = new CellKey[pages][];
        Parallel.For(0, pages, ConvertOptions.Par, p =>
        {
            var idx = PreviousPack.ReadMip0(PackConst.PagePath(dir, p), side, 1, PixelFormat.Indexed8);
            keys[p] = cells[p].Select(c =>
            {
                var e = c.E;
                if (framePalette[c.Index] == uint.MaxValue) throw new PreviousPackException($"{table}: frame {c.Index} has no palette");
                var pal = palettes.AsSpan((int)framePalette[c.Index] * AnimPaletteFile.Entries, AnimPaletteFile.Entries);
                var cut = new uint[e.W * e.H];
                for (int y = 0; y < e.H; y++)
                    for (int x = 0; x < e.W; x++) cut[y * e.W + x] = Rgba[pal[idx[(e.Y + y) * side + e.X + x]]];
                return CellKey.Of(cut, e.W, e.H, e.TrimX, e.TrimY, 0, 0);
            }).ToArray();
        });
        var res = new PreviousAnims
        {
            Dir = dir, PageCount = pages, Bodies = bodies, Dirs = dirs, Frames = frames, FramePalette = framePalette, Palettes = palettes,
        };
        for (int p = 0; p < pages; p++)
            for (int i = 0; i < keys[p].Length; i++) res._places.TryAdd(keys[p][i], (cells[p][i].E, framePalette[cells[p][i].Index]));
        return res;
    }
}
