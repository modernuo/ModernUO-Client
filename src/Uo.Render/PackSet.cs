using Uo.Pack;

namespace Uo.Render;

/// <summary>Tables a host already loaded from the same pack (ClassicUO's loaders), shared instead of read again. Null
/// members are read from the pack.</summary>
public sealed class PackTables
{
    public RenderMetadata RenderMetadata;
    public SpriteEntry[] Sprites, Texmaps;
    /// <summary>The folder with the art pages <see cref="Sprites"/> names; null = the pack's art folder.</summary>
    public string ArtDir;
    public int HueCount;
    public uint[] Hues;
    public AnimBodyEntry[] AnimBodies;
    public AnimDirEntry[] AnimDirs;
    public AnimFrameEntry[] AnimFrames;
    /// <summary>anim/palettes.bin's frame → palette table (Indexed8 anims), or null.</summary>
    public uint[] FramePalette;
    /// <summary>Per static graphic: the host keeps it opaque inside the circle of transparency (ClassicUO: trees).</summary>
    public bool[] StaticNoCot;
}

/// <summary>Everything the renderer reads from a pack at startup (small tables). Pages and regions stream later.</summary>
public sealed class PackSet
{
    public readonly RenderMetadata RenderMetadata;
    public readonly string Root;
    public readonly SpriteEntry[] Sprites;
    public readonly SpriteEntry[] Texmaps;
    public readonly LandTileData[] Land;
    public readonly StaticTileData[] Statics;
    public readonly int HueCount;
    public readonly uint[] Hues;
    /// <summary>Host table (<see cref="PackTables.StaticNoCot"/>), or null.</summary>
    public readonly bool[] StaticNoCot;
    /// <summary>Land graphic replacement (0x4000 entries, e.g. the host's season tiles), or null. Set it through
    /// <see cref="WorldRenderer.SetLandRemap"/>, which rebakes the chunks.</summary>
    public ushort[] LandRemap;
    /// <summary>Static graphic replacement (0x10000 entries, e.g. the host's season graphics), or null: the bake draws the
    /// replacement's sprite and tiledata but keeps the original graphic in the object key, so overrides still match. Set
    /// it through <see cref="WorldRenderer.SetStaticRemap"/>, which rebakes the chunks.</summary>
    public ushort[] StaticRemap;
    /// <summary>What the host draws by place, or null: wins over the two tables above. Set with them, before the chunks are
    /// rebaked. Not copied by <see cref="WithFacet"/>: it is of one facet.</summary>
    public SeasonTiles SeasonTiles;
    public StaticBakeFacts StaticFacts;
    /// <summary>Statics the bake leaves out, by original graphic (0x10000 entries, the host's hidden plants), or null. Set
    /// it with <see cref="StaticRemap"/>, before <see cref="WorldRenderer.SetStaticRemap"/> rebakes the chunks.</summary>
    public bool[] StaticOmit;
    /// <summary>Bake a <see cref="SpriteInstance.LightWobble"/> copy of each wet flat land tile (the host's animated water).
    /// Set it through <see cref="WorldRenderer.SetWaterWobble"/>, which rebakes the chunks. Not copied by <see cref="WithFacet"/>.</summary>
    public bool WaterWobble;

    /// <summary>Bake tiledata Translucent statics at alpha 178 on the chunk's translucent sub-list (ClassicUO's settled
    /// alpha). Needs a translucent pass that lists them: <see cref="WorldRenderer"/> sets it; consumers that drive
    /// <see cref="Renderer"/> directly without one leave it off, and those statics bake opaque.</summary>
    public bool BakeTranslucentAlpha;

    /// <summary>Bake the clip-2 shape bits (<see cref="SpriteInstance.ZGeoWall"/>, <see cref="SpriteInstance.ZGeoFlat"/>,
    /// <see cref="SpriteInstance.ZGeoBuried"/>) into the statics' Corners, for the geometric depth model. Set it through
    /// <see cref="WorldRenderer.GeometricDepth"/>, which rebakes the chunks. Off: the instances are the key model's.</summary>
    public bool BakeGeo;

    /// <summary>Logical page id → file. Art pages first, then texmap pages (offset by <see cref="TexPageBase"/>).</summary>
    public readonly string[] PagePaths;
    public readonly int TexPageBase;

    /// <summary>Page pixel format, size and mip count, identical for every page of the pack (mixed packs are rejected).</summary>
    public readonly PixelFormat Format;
    public readonly int PageSize, PageMips;

    /// <summary>Animations (null when the pack has none). <see cref="AnimPageBase"/> is anim page 0's logical id in the GPU
    /// page table. 16-bit anim pages matching the art page format join the art array (appended to <see cref="PagePaths"/>);
    /// Indexed8 pages get their own R8_UINT array (<see cref="AnimPagePaths"/>) plus the palette table.</summary>
    public readonly AnimBodyEntry[] AnimBodies;
    public readonly AnimDirEntry[] AnimDirs;
    public readonly AnimFrameEntry[] AnimFrames;
    public readonly string AnimDir;
    public readonly int AnimPageBase;
    public readonly bool AnimIndexed;
    public readonly string[] AnimPagePaths = [];
    public readonly PixelFormat AnimFormat;
    public readonly int AnimPageSize, AnimPageMips;
    public readonly uint[] FramePalette;
    /// <summary>palettes.bin (Indexed8 anims), its palette count and the byte offset of the u16 palette data. The palettes
    /// themselves (18.5 MiB) are not held: <see cref="Renderer"/> streams them from the file into its GPU buffer, and
    /// <see cref="ReadPalettes"/> reads a CPU copy for the rare reader that wants one.</summary>
    public readonly string PalettePath;
    public readonly int PaletteCount;
    public readonly long PaletteOffset;

    /// <summary>A CPU copy of every palette (u16 B5G5R5A1, 256 per palette), read from the pack on each call; empty without
    /// Indexed8 anims.</summary>
    public ushort[] ReadPalettes() => PalettePath == null ? [] : AnimPaletteFile.Read(PalettePath).Palettes;
    public bool HasAnims => AnimBodies != null;

    public readonly int Facet;
    public readonly string FacetDir;
    public readonly int MapWidth, MapHeight, BlocksX, BlocksY, RegionBlocks;
    /// <summary>The facet's facet.json. With a <see cref="FacetInfo.Base"/> it is an overlay (pack revision 1.7):
    /// <see cref="RegionSource"/> names the files a region is composed from.</summary>
    public readonly FacetInfo FacetInfo;
    /// <summary>The base facet's directory for an overlay facet, else null.</summary>
    public readonly string BaseFacetDir;

    /// <summary>The files region (rx, ry) is read from: <paramref name="path"/> alone for a self-contained facet or a
    /// region wholly inherited from the base (then the base's file); for an overlay region, its own file composed over
    /// <paramref name="basePath"/>'s (<see cref="FacetOverlay.ComposeInto"/>).</summary>
    public void RegionSource(int rx, int ry, out string path, out string basePath)
        => FacetOverlay.RegionSource(FacetInfo, FacetDir, BaseFacetDir, rx, ry, out path, out basePath);

    /// <param name="animRoot">Pack (or its anim/ directory) to take animations from; null = this pack's own.</param>
    public PackSet(string root, int facet, string animRoot = null) : this(root, facet, animRoot, null) { }

    /// <param name="shared">Tables the host already loaded from this pack (see <see cref="PackTables"/>), or null.</param>
    public PackSet(string root, int facet, string animRoot, PackTables shared)
    {
        Root = root;
        RenderMetadata = shared?.RenderMetadata ?? Uo.Pack.RenderMetadata.Empty;
        var artDir = shared?.ArtDir ?? Path.Combine(root, "art");
        Sprites = shared?.Sprites ?? SpriteTable.Read(Path.Combine(artDir, "sprites.bin"));
        var texPath = Path.Combine(root, "tex", "texmaps.bin");
        Texmaps = shared?.Texmaps ?? (File.Exists(texPath) ? SpriteTable.Read(texPath) : []);
        // The compact 12-byte arrays are built from the pack's single tiledata.bin (no separate renderer copy since pack 1.1).
        (Land, Statics) = TileDataFile.ReadCompact(Path.Combine(root, TableConst.TileDataFile));
        if (shared?.Hues != null) (HueCount, Hues) = (shared.HueCount, shared.Hues);
        else
        {
            // Built from hues_raw.bin (one source of truth per pack file); an older pack's hues.bin is ignored.
            var hueEntries = HueRawFile.Read(Path.Combine(root, TableConst.HueRawFile));
            (HueCount, Hues) = (hueEntries.Length, HueLut.Build(hueEntries));
        }
        StaticNoCot = shared?.StaticNoCot;

        var artPaths = PageFiles(artDir);
        var artPages = artPaths.Length;
        var texPages = CountPages(Path.Combine(root, "tex"));
        TexPageBase = artPages;
        PagePaths = new string[artPages + texPages];
        artPaths.CopyTo(PagePaths, 0);
        for (int i = 0; i < texPages; i++) PagePaths[artPages + i] = PackConst.PagePath(Path.Combine(root, "tex"), i);

        // One pack = one format: the Texture2DArray has a single format, so every page must match.
        for (int i = 0; i < PagePaths.Length; i++)
        {
            var h = PageFormats.ReadHeader(PagePaths[i]);
            if (i == 0) { Format = h.Format; PageSize = h.Width; PageMips = h.MipCount; continue; }
            if (h.Format != Format || h.Width != PageSize || h.Height != PageSize || h.MipCount != PageMips)
                throw new InvalidDataException($"mixed pack: {PagePaths[i]} is {PageFormats.Name(h.Format)} {h.Width}x{h.Height}/{h.MipCount} mips, " +
                    $"page 0 is {PageFormats.Name(Format)} {PageSize}/{PageMips}. One pack must use one page format.");
        }
        if (PagePaths.Length == 0) { Format = PixelFormat.Rgba8; PageSize = PackConst.PageSize; PageMips = PackConst.PageMipCount; }
        _ = PageFormats.Gpu(Format); // throws for unknown formats

        AnimDir = ResolveAnimDir(animRoot ?? root);
        if (AnimDir != null)
        {
            if (shared?.AnimFrames != null) (AnimBodies, AnimDirs, AnimFrames) = (shared.AnimBodies, shared.AnimDirs, shared.AnimFrames);
            else (AnimBodies, AnimDirs, AnimFrames) = AnimTableFile.Read(Path.Combine(AnimDir, AnimTableFile.FileName));
            int n = CountPages(AnimDir);
            var paths = new string[n];
            for (int i = 0; i < n; i++) paths[i] = PackConst.PagePath(AnimDir, i);
            if (n > 0)
            {
                var h = PageFormats.ReadHeader(paths[0]); // the converter writes one format per anim set
                AnimFormat = h.Format; AnimPageSize = h.Width; AnimPageMips = h.MipCount;
            }
            AnimPageBase = PagePaths.Length;
            if (AnimFormat == PixelFormat.Indexed8)
            {
                AnimIndexed = true;
                AnimPageMips = 1; // mips_NNNN.bin sidecars (variant b) are ignored: mip0 + manual filtering
                AnimPagePaths = paths;
                PalettePath = Path.Combine(AnimDir, AnimPaletteFile.FileName);
                // validated (packs are untrusted): counts, payload extent against the file length, palette ids
                if (shared?.FramePalette != null)
                {
                    var layout = AnimPaletteFile.ReadLayout(PalettePath);
                    FramePalette = shared.FramePalette;
                    AnimPaletteFile.ValidateFramePalette(FramePalette, layout.PaletteCount);
                    (PaletteCount, PaletteOffset) = (layout.PaletteCount, layout.PaletteOffset);
                }
                else FramePalette = AnimPaletteFile.ReadFramePalette(PalettePath, out PaletteCount, out PaletteOffset);
                if (FramePalette.Length != AnimFrames.Length)
                    throw new InvalidDataException($"{PalettePath}: {FramePalette.Length} frame palettes for {AnimFrames.Length} anim frames");
            }
            else if (n > 0)
            {
                if (AnimFormat != Format || AnimPageSize != PageSize || AnimPageMips != PageMips)
                    throw new InvalidDataException($"{AnimDir}: 16-bit anim pages are {PageFormats.Name(AnimFormat)} {AnimPageSize}/{AnimPageMips} mips but art is " +
                        $"{PageFormats.Name(Format)} {PageSize}/{PageMips}; they share the art array, so they must match (or use Indexed8 anims)");
                PagePaths = [.. PagePaths, .. paths];
            }
        }

        (Facet, FacetDir, MapWidth, MapHeight, BlocksX, BlocksY, RegionBlocks, FacetInfo, BaseFacetDir) = ReadFacet(root, facet);
    }

    /// <summary>The same pack (all tables shared) on another facet.</summary>
    public PackSet WithFacet(int facet) => facet == Facet ? this : new PackSet(this, facet);

    PackSet(PackSet o, int facet)
    {
        RenderMetadata = o.RenderMetadata;
        Root = o.Root; Sprites = o.Sprites; Texmaps = o.Texmaps; Land = o.Land; Statics = o.Statics; HueCount = o.HueCount; Hues = o.Hues; StaticNoCot = o.StaticNoCot; LandRemap = o.LandRemap;
        StaticRemap = o.StaticRemap;
        StaticFacts = o.StaticFacts;
        StaticOmit = o.StaticOmit;
        PagePaths = o.PagePaths; TexPageBase = o.TexPageBase; Format = o.Format; PageSize = o.PageSize; PageMips = o.PageMips;
        AnimBodies = o.AnimBodies; AnimDirs = o.AnimDirs; AnimFrames = o.AnimFrames; AnimDir = o.AnimDir; AnimPageBase = o.AnimPageBase;
        AnimIndexed = o.AnimIndexed; AnimPagePaths = o.AnimPagePaths; AnimFormat = o.AnimFormat; AnimPageSize = o.AnimPageSize;
        AnimPageMips = o.AnimPageMips; FramePalette = o.FramePalette;
        PalettePath = o.PalettePath; PaletteCount = o.PaletteCount; PaletteOffset = o.PaletteOffset;
        (Facet, FacetDir, MapWidth, MapHeight, BlocksX, BlocksY, RegionBlocks, FacetInfo, BaseFacetDir) = ReadFacet(Root, facet);
    }

    static (int, string, int, int, int, int, int, FacetInfo, string) ReadFacet(string root, int facet)
    {
        var dir = FacetOverlay.FacetDir(root, facet);
        var f = FacetFileIo.Read(dir);
        if (f.Width <= 0 || f.Height <= 0 || f.BlocksX <= 0 || f.BlocksY <= 0) throw new InvalidDataException($"{dir}/facet.json: missing or invalid size");
        string baseDir = null;
        if (f.Base is int b)
        {
            // the base rules (FacetOverlay) and every region an overlay must hold, checked here because region loads run
            // on workers, where a missing file would only blank the region
            baseDir = FacetOverlay.FacetDir(root, b);
            FacetOverlay.Validate([f, FacetFileIo.Read(baseDir)]);
            for (int ry = 0; ry < FacetOverlay.RegionsY(f); ry++)
                for (int rx = 0; rx < FacetOverlay.RegionsX(f); rx++)
                    if (!File.Exists(PackConst.RegionPath(FacetOverlay.IsInherited(f, rx, ry) ? baseDir : dir, rx, ry)))
                        throw new InvalidDataException($"map facet {facet}: region {rx},{ry} has no file (own or inherited); convert the pack again");
        }
        else FacetOverlay.Validate([f]);
        return (facet, dir, f.Width, f.Height, f.BlocksX, f.BlocksY, f.RegionBlocks, f, baseDir);
    }

    /// <summary>A folder's pages in page order.</summary>
    public static string[] PageFiles(string dir)
    {
        var files = new string[CountPages(dir)];
        for (int i = 0; i < files.Length; i++) files[i] = PackConst.PagePath(dir, i);
        return files;
    }

    static int CountPages(string dir)
    {
        int n = 0;
        while (File.Exists(PackConst.PagePath(dir, n))) n++;
        return n;
    }

    public int PageCount => PagePaths.Length;
    /// <summary>Logical pages in the GPU page table: art + tex (+ 16-bit anims), then Indexed8 anim pages.</summary>
    public int TablePageCount => PagePaths.Length + AnimPagePaths.Length;

    static string ResolveAnimDir(string dir)
    {
        if (File.Exists(Path.Combine(dir, AnimTableFile.FileName))) return dir;
        var sub = Path.Combine(dir, "anim");
        return File.Exists(Path.Combine(sub, AnimTableFile.FileName)) ? sub : null;
    }

    /// <summary>Default pack location: the converter's output, else the synthetic pack.</summary>
    public static string FindDefault()
    {
        const string real = @"C:\Repositories\uo-packs\classic";
        if (File.Exists(Path.Combine(real, "manifest.json")) && File.Exists(Path.Combine(real, "art", "sprites.bin")))
            return real;
        return Path.Combine(Path.GetTempPath(), "uo-synthetic-pack"); // Uo.Render --make-synthetic's default
    }
}
