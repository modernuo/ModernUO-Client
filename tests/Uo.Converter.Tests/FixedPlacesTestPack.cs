using System.Security.Cryptography;
using ClassicUO.Utility;
using Uo.Pack;

namespace Uo.Converter.Tests;

/// <summary>Small synthetic packs for the fixed-place tests: 512 px art pages (64 KiB frames = 64 rows) and 256 px anim pages.</summary>
internal sealed class FixedPlacesTestPack : IDisposable
{
    public const int Side = 512, AnimSide = 256, Chunk = 64 << 10, BorderRows = 64;
    public readonly string Root = Path.Combine(Path.GetTempPath(), $"uo_fixed_places_{Guid.NewGuid():N}");

    public FixedPlacesTestPack()
    {
        ConvertOptions.PageSize = Side;
        ConvertOptions.AnimPageSizeOverride = AnimSide;
        ConvertOptions.ChunkBytes = Chunk;
        ConvertOptions.Threads = 4;
        Directory.CreateDirectory(Root);
    }

    public string Dir(string name) => Path.Combine(Root, name);

    /// <summary>Random 5-bit colours with transparent texels inside; the border is opaque, so nothing is trimmed.</summary>
    public static SpriteImage Sprite(int id, int w, int h, int seed, SpriteFlags flags = SpriteFlags.None)
    {
        var r = new Random(seed);
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool border = x == 0 || y == 0 || x == w - 1 || y == h - 1;
                if (border || r.Next(4) != 0) px[y * w + x] = HuesHelper.Color16To32((ushort)r.Next(0x8000)) | 0xFF000000;
            }
        return SpriteImage.Trim(id, px, w, h, flags)!;
    }

    public static SpriteImage Alias(int id, int of) => new() { Id = id, AliasOf = of };

    /// <summary>Colours limited to <paramref name="colours"/> (at most 255), with the indices into the palette built from them.</summary>
    public static (SpriteImage Image, byte[] Indices, ushort[] Palette) Frame(int w, int h, int seed, ushort[] colours)
    {
        var r = new Random(seed);
        var palette = new ushort[AnimPaletteFile.Entries];
        for (int i = 0; i < colours.Length; i++) palette[i + 1] = (ushort)(colours[i] | 0x8000);
        var idx = new byte[w * h];
        var px = new uint[w * h];
        for (int i = 0; i < idx.Length; i++)
        {
            idx[i] = (byte)(1 + r.Next(colours.Length));
            px[i] = HuesHelper.Color16To32((ushort)(palette[idx[i]] & 0x7FFF)) | 0xFF000000;
        }
        return (SpriteImage.Trim(0, px, w, h, SpriteFlags.None)!, idx, palette);
    }

    public static CellKey ArtKey(SpriteImage s) => CellKey.Of(s.Pixels, s.W, s.H, s.TrimX, s.TrimY, s.OrigW, s.OrigH);
    public static CellKey AnimKey(SpriteImage s) => CellKey.Of(s.Pixels, s.W, s.H, s.TrimX, s.TrimY, 0, 0);

    public static void WriteManifest(string pack)
    {
        var m = new Manifest();
        foreach (var path in Directory.GetFiles(pack, "*.bin", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var bytes = File.ReadAllBytes(path);
            m.Files.Add(new() { Path = Path.GetRelativePath(pack, path).Replace('\\', '/'), Size = bytes.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) });
        }
        ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), m);
    }

    /// <summary>File name -> hash of every file directly in <paramref name="dir"/>.</summary>
    public static Dictionary<string, string> Hashes(string dir) =>
        Directory.GetFiles(dir).ToDictionary(p => Path.GetFileName(p), p => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p))));

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }
}
