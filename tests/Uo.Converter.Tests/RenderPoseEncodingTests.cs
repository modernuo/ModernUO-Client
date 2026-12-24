using System.Runtime.InteropServices;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

[Collection(ConverterStateCollection.Name)]
public class RenderPoseEncodingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pose-encoding-" + Guid.NewGuid());

    private string Pack(string name, PixelFormat format, uint rgba, bool mirror = false, ushort target = 0x9000,
        ushort canonical = 0x9000, bool relocate = false)
    {
        string pack = Path.Combine(_root, name), anim = Path.Combine(pack, "anim");
        Directory.CreateDirectory(anim);
        var bodies = new AnimBodyEntry[201]; bodies[200].ActionCount = 1;
        var dirs = new AnimDirEntry[8];
        uint first = relocate ? 1U : 0U;
        dirs[6] = new() { FirstFrame = first, FrameCount = 1 };
        if (mirror) dirs[0] = new() { FirstFrame = first + 1, FrameCount = 1, Flags = AnimDirFlags.Mirrored };
        var sprite = new SpriteEntry { Page = relocate ? (ushort)2 : (ushort)0, X = relocate ? (ushort)12 : (ushort)4, Y = 4, W = 3, H = 2, OrigW = 5, OrigH = 4, TrimX = 1, TrimY = 1 };
        var frame = new AnimFrameEntry { Sprite = sprite, CenterX = 1, CenterY = -2 };
        var frames = new List<AnimFrameEntry>(); var framePalettes = new List<uint>();
        if (relocate) { frames.Add(new() { Sprite = SpriteEntry.Absent }); framePalettes.Add(uint.MaxValue); }
        frames.Add(frame); framePalettes.Add(0);
        if (mirror) { frames.Add(frame); framePalettes.Add(1); }
        AnimTableFile.Write(Path.Combine(anim, AnimTableFile.FileName), bodies, dirs, frames.ToArray());
        ushort[] palettes = new ushort[512]; palettes[1] = canonical; palettes[257] = target;
        AnimPaletteFile.Write(Path.Combine(anim, AnimPaletteFile.FileName), framePalettes.ToArray(), palettes);
        byte[] data;
        if (format == PixelFormat.Indexed8)
        {
            data = new byte[256 * 256];
            for (int y = sprite.Y; y < sprite.Y + 2; y++) for (int x = sprite.X; x < sprite.X + 3; x++) data[y * 256 + x] = 1;
        }
        else
        {
            var pixels = new uint[256 * 256];
            // Whole constant blocks avoid atlas-edge effects in the BC7 controls.
            for (int y = 0; y < 256; y++) for (int x = 0; x < 256; x++) pixels[y * 256 + x] = rgba;
            var bytes = MemoryMarshal.AsBytes(pixels.AsSpan());
            data = format switch
            {
                PixelFormat.Rgba8 => bytes.ToArray(),
                PixelFormat.B5G5R5A1 => PagePixels.EncodeB5G5R5A1(bytes, 256, 1),
                PixelFormat.Bc7 when rgba == 0xFE0000FEU => ConstantBc7Red(),
                PixelFormat.Bc7 => PageCodec.EncodeBc7(bytes.ToArray(), 256, 1),
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            };
        }
        AtlasPage.Write(PackConst.PagePath(anim, sprite.Page), 256, 1, format, data, false);
        return pack;
    }

    private static byte[] ConstantBc7Red()
    {
        // Mode 6: both endpoints have R=A=127, G=B=0; both p-bits and all indices are 0.
        // Seven-bit endpoints plus the p-bit give R=A=254, G=B=0 for every texel.
        ReadOnlySpan<byte> block = [0xC0, 0xFF, 0x1F, 0, 0, 0, 0xFE, 0x7F, 0, 0, 0, 0, 0, 0, 0, 0];
        byte[] data = new byte[256 * 256];
        for (int i = 0; i < data.Length; i += 16) block.CopyTo(data.AsSpan(i, 16));
        return data;
    }

    [Fact]
    public void SharedCellPaletteMutationRejectsStaleRows()
    {
        var before = RenderPoseContent.FromPack(Pack("green", PixelFormat.Indexed8, 0, true, 0x83E0), [200]);
        var after = RenderPoseContent.FromPack(Pack("blue", PixelFormat.Indexed8, 0, true, 0x801F), [200]);
        var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(before), RenderPoseCompilationTests.Profiles, before);
        Assert.NotEqual(before.BodyHash(200), after.BodyHash(200));
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bundle.Poses, bundle.Profiles, after));
    }

    [Fact]
    public void SharedCellDifferentPalettesCannotDeclareMirrorReuse()
    {
        var source = RenderPoseContent.FromPack(Pack("mirror", PixelFormat.Indexed8, 0, true, 0x83E0), [200]);
        string json = RenderPoseCompilationTests.Poses(source, "\"action\":0,\"direction\":6,\"mirrorDirection\":0,\"anchors\":{\"contact\":[1,2]}");
        Assert.False(source.CanMirror(new(200, 0, 6, PoseKind.Live, 0), 0));
        Assert.Throws<InvalidDataException>(() => RenderPoseJson.Compile(json, RenderPoseCompilationTests.Profiles, source));
    }

    [Theory]
    [InlineData(32U, false)]
    [InlineData(33U, true)]
    public void Red5FourBindsToRgba33AndRejectsRgba32(uint red, bool equivalent)
    {
        var source = RenderPoseContent.FromPack(Pack("b16", PixelFormat.B5G5R5A1, 0xFF000020), [200]);
        var rgba = RenderPoseContent.FromPack(Pack("rgba", PixelFormat.Rgba8, 0xFF000000 | red), [200]);
        var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(source), RenderPoseCompilationTests.Profiles, source);
        if (equivalent) _ = RenderPoseFile.Read(bundle.Poses, bundle.Profiles, rgba);
        else Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bundle.Poses, bundle.Profiles, rgba));
    }

    [Theory]
    [InlineData(PixelFormat.B5G5R5A1, 0xFF000021U)]
    [InlineData(PixelFormat.Indexed8, 0xFF000021U)]
    [InlineData(PixelFormat.Rgba8, 0xFF000021U)]
    [InlineData(PixelFormat.Bc7, 0xFFFFFFFFU)]
    [InlineData(PixelFormat.Bc7, 0xFE0000FEU)]
    public void EquivalentPixelsAdmitRowsAndChangedPixelsRejectRows(PixelFormat format, uint expected)
    {
        var source = RenderPoseContent.FromPack(Pack("encoded", format, expected), [200]);
        var equivalent = RenderPoseContent.FromPack(Pack("equivalent", PixelFormat.Rgba8, expected), [200]);
        var changed = RenderPoseContent.FromPack(Pack("changed", PixelFormat.Rgba8, expected - 1), [200]);
        var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(source), RenderPoseCompilationTests.Profiles, source);
        Assert.Equal(expected, source.Frames[0].Pixels[6]);
        Assert.Equal(source.BodyHash(200), equivalent.BodyHash(200));
        _ = RenderPoseFile.Read(bundle.Poses, bundle.Profiles, equivalent);
        Assert.NotEqual(source.BodyHash(200), changed.BodyHash(200));
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bundle.Poses, bundle.Profiles, changed));
        var changedEncoding = RenderPoseContent.FromPack(Pack("changed-encoding", format,
            format == PixelFormat.Bc7 ? 0xFF000000U : 0xFF000029U, canonical: 0x9400), [200]);
        Assert.NotEqual(source.BodyHash(200), changedEncoding.BodyHash(200));
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bundle.Poses, bundle.Profiles, changedEncoding));
    }

    [Fact]
    public void IndexedAtlasAndGlobalFrameRelocationPreserveBindingAndMirrorReuse()
    {
        var source = RenderPoseContent.FromPack(Pack("original", PixelFormat.Indexed8, 0, true), [200]);
        var moved = RenderPoseContent.FromPack(Pack("relocated", PixelFormat.Indexed8, 0, true, relocate: true), [200]);
        Assert.Equal(source.BodyHash(200), moved.BodyHash(200));
        Assert.True(moved.CanMirror(new(200, 0, 6, PoseKind.Live, 0), 0));
        string json = RenderPoseCompilationTests.Poses(source, "\"action\":0,\"direction\":6,\"mirrorDirection\":0,\"anchors\":{\"contact\":[1,2]}");
        var bundle = RenderPoseJson.Compile(json, RenderPoseCompilationTests.Profiles, source);
        _ = RenderPoseFile.Read(bundle.Poses, bundle.Profiles, moved);
    }

    [Fact]
    public void AllPackedColorsAndPaletteEntriesUseCanonicalBitReplication()
    {
        ushort[] raw = Enumerable.Range(0, 65536).Select(i => (ushort)i).ToArray();
        uint[] actual = new uint[raw.Length];
        PackPixels.Decode(PixelFormat.B5G5R5A1, MemoryMarshal.AsBytes(raw.AsSpan()), raw.Length, 1, default, actual);
        for (int c = 0; c < raw.Length; c++)
        {
            static uint Ch(int v) => (uint)(v * 8 + v / 4);
            uint expected = Ch((c >> 10) & 31) | Ch((c >> 5) & 31) << 8 | Ch(c & 31) << 16 |
                ((c & 0x8000) == 0 ? 0 : 0xFF000000U);
            Assert.Equal(expected, actual[c]);
        }
        uint[] palette = new uint[256], indexed = new uint[256];
        var indices = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        for (int offset = 0; offset < raw.Length; offset += 256)
        {
            PackPixels.ExpandPalette(raw.AsSpan(offset, 256), palette);
            PackPixels.Decode(PixelFormat.Indexed8, indices, 256, 1, palette, indexed);
            Assert.Equal(0U, indexed[0]);
            Assert.Equal(actual.AsSpan(offset + 1, 255).ToArray(), indexed.AsSpan(1).ToArray());
        }
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
