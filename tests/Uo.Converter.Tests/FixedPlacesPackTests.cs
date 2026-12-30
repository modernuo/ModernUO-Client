using FluentAssertions;
using Uo.Pack;
using Xunit;
using static Uo.Converter.Tests.FixedPlacesTestPack;

namespace Uo.Converter.Tests;

public sealed class FixedPlacesPackTests : IDisposable
{
    private readonly FixedPlacesTestPack _t = new();
    public void Dispose() => _t.Dispose();

    private static readonly HashSet<string> Art = ["art"], Anims = ["anims"];
    private static readonly SpriteImage[] Sprites = Enumerable.Range(0, 66).Select(i => Sprite(i * 3, 60 + i, 50 + i % 7, i)).ToArray();

    private (string Dir, SpriteEntry[] Entries) ArtPack(string name = "prev")
    {
        var dir = _t.Dir(name);
        var res = AtlasBuilder.Build(Path.Combine(dir, "art"), 400, Sprites);
        SpriteTable.Write(Path.Combine(dir, "art", "sprites.bin"), res.Entries);
        WriteManifest(dir);
        return (dir, res.Entries);
    }

    private PreviousPack Open(string dir, HashSet<string>? stages = null) => PreviousPack.Open(dir, _t.Dir("out"), stages ?? Art);

    private void Refused(string dir, string message, HashSet<string>? stages = null) =>
        FluentActions.Invoking(() => Open(dir, stages)).Should().Throw<PreviousPackException>().WithMessage(message);

    [Fact]
    public void Every_sprite_is_found_at_its_place()
    {
        var (dir, entries) = ArtPack();
        var art = Open(dir).Art!;
        art.PageCount.Should().Be(Directory.GetFiles(Path.Combine(dir, "art"), "page_*.bin").Length).And.BeGreaterThan(1);
        foreach (var s in Sprites)
        {
            art.TryFind(ArtKey(s), out var place).Should().BeTrue();
            place.Should().Be(entries[s.Id]);
        }
        art.TryFind(ArtKey(Sprite(1, 60, 50, 999)), out _).Should().BeFalse();
    }

    [Fact]
    public void The_key_covers_pixels_trim_and_original_size()
    {
        uint[] px = [1, 2, 3, 4];
        var k = CellKey.Of(px, 2, 2, 0, 0, 2, 2);
        CellKey.Of([1, 2, 3, 4], 2, 2, 0, 0, 2, 2).Should().Be(k);
        new[] { CellKey.Of([1, 2, 3, 5], 2, 2, 0, 0, 2, 2), CellKey.Of(px, 4, 1, 0, 0, 2, 2), CellKey.Of(px, 2, 2, 1, 0, 2, 2),
                CellKey.Of(px, 2, 2, 0, 1, 2, 2), CellKey.Of(px, 2, 2, 0, 0, 3, 2), CellKey.Of(px, 2, 2, 0, 0, 2, 3) }.Should().NotContain(k);
    }

    private string AnimPack(out AnimFrameEntry[] frames, out SpriteImage[] images)
    {
        var dir = _t.Dir("prev");
        var anim = Path.Combine(dir, "anim");
        Directory.CreateDirectory(anim);
        var atlas = new StreamingAtlas(anim);
        ushort[][] colours = [[0, 5, 700], [31, 0x7FFF, 1024, 33]];
        images = new SpriteImage[12];
        frames = new AnimFrameEntry[13];
        var pal = new uint[13];
        var palettes = new ushort[2 * 256];
        for (int i = 0; i < 12; i++)
        {
            var f = Frame(90, 70 + i, i, colours[i % 2]);
            images[i] = f.Image;
            f.Palette.CopyTo(palettes, i % 2 * 256);
            frames[i] = new AnimFrameEntry { Sprite = atlas.Add(f.Image, f.Indices, f.Palette), CenterX = 3 };
            pal[i] = (uint)(i % 2);
        }
        frames[12].Sprite = SpriteEntry.Absent;
        pal[12] = uint.MaxValue;
        atlas.Finish();
        AnimTableFile.Write(Path.Combine(anim, AnimTableFile.FileName), new AnimBodyEntry[1], [], frames);
        AnimPaletteFile.Write(Path.Combine(anim, AnimPaletteFile.FileName), pal, palettes);
        WriteManifest(dir);
        return dir;
    }

    [Fact]
    public void An_indexed_frame_is_found_with_its_palette()
    {
        var dir = AnimPack(out var frames, out var images);
        var anims = Open(dir, Anims).Anims!;
        anims.PageCount.Should().BeGreaterThan(1);
        for (int i = 0; i < images.Length; i++)
        {
            anims.TryFind(AnimKey(images[i]), out var place, out var palette).Should().BeTrue();
            (place, palette).Should().Be((frames[i].Sprite, (uint)(i % 2)));
        }
    }

    [Fact]
    public void A_file_that_differs_from_the_manifest_is_refused()
    {
        var (dir, _) = ArtPack();
        var page = PackConst.PagePath(Path.Combine(dir, "art"), 1);
        var b = File.ReadAllBytes(page);
        b[^1] ^= 1;
        File.WriteAllBytes(page, b);
        Refused(dir, "*art/page_0001.bin*");
    }

    [Fact]
    public void Missing_manifest_missing_table_and_page_gap_are_refused()
    {
        var (dir, _) = ArtPack();
        File.Delete(PackConst.PagePath(Path.Combine(dir, "art"), 0));
        WriteManifest(dir);
        Refused(dir, "*page_0000.bin*");
        File.Delete(Path.Combine(dir, "manifest.json"));
        Refused(dir, "*manifest.json*");
        (dir, _) = ArtPack("second");
        File.Delete(Path.Combine(dir, "art", "sprites.bin"));
        WriteManifest(dir);
        Refused(dir, "*sprites.bin*");
        Refused(dir, "*anim.bin*", Anims);
    }

    [Fact]
    public void A_page_file_that_the_manifest_does_not_list_is_refused()
    {
        var (dir, entries) = ArtPack();
        int n = entries.Where(e => e.Present).Max(e => e.Page) + 1;
        File.Copy(PackConst.PagePath(Path.Combine(dir, "art"), 0), PackConst.PagePath(Path.Combine(dir, "art"), n));
        Refused(dir, $"*page_{n:D4}.bin*");
    }

    [Fact]
    public void Other_format_page_size_chunk_size_or_partial_pages_are_refused()
    {
        var (dir, _) = ArtPack();
        ConvertOptions.PageSize = 1024;
        Refused(dir, "*page size*");
        ConvertOptions.PageSize = Side;
        ConvertOptions.ChunkBytes = Chunk * 2;
        Refused(dir, "*chunk*");
        ConvertOptions.ChunkBytes = Chunk;
        ConvertOptions.Format = PixelFormat.Rgba8;
        Refused(dir, "*format*");
        ConvertOptions.Format = PixelFormat.B5G5R5A1;
        ConvertOptions.ChunkedPages = false;
        Refused(dir, "*--raw-pages*");
        ConvertOptions.ChunkedPages = true;
        ConvertOptions.Pages = (0, 1);
        Refused(dir, "*--pages*");
        ConvertOptions.Pages = (0, int.MaxValue);
        ConvertOptions.IndexedMips = true;
        Refused(dir, "*mips*", Anims);
    }

    [Fact]
    public void A_table_that_points_outside_its_pages_is_refused()
    {
        var (dir, entries) = ArtPack();
        entries[0].X = Side - 5;
        SpriteTable.Write(Path.Combine(dir, "art", "sprites.bin"), entries);
        WriteManifest(dir);
        Refused(dir, "*outside*");
    }

    [Fact]
    public void An_animation_table_that_does_not_fit_together_is_refused_on_opening()
    {
        var dir = AnimPack(out var frames, out _);
        var anim = Path.Combine(dir, "anim");
        AnimTableFile.Write(Path.Combine(anim, AnimTableFile.FileName), new AnimBodyEntry[1], [new AnimDirEntry { FirstFrame = 12, FrameCount = 2 }], frames);
        WriteManifest(dir);
        Refused(dir, "*frames outside*", Anims);
    }

    [Fact]
    public void A_manifest_that_lists_a_file_twice_is_refused()
    {
        var (dir, _) = ArtPack();
        var path = Path.Combine(dir, "manifest.json");
        var m = ManifestFileIo.Read(path);
        m.Files.Add(m.Files[0]);
        ManifestFileIo.Write(path, m);
        Refused(dir, "*manifest*twice*");
    }

    [Theory]
    [InlineData("null entry")]
    [InlineData("null facets")]
    [InlineData("body policy")]
    public void A_manifest_that_no_converter_writes_is_refused(string how)
    {
        var (dir, _) = ArtPack();
        var path = Path.Combine(dir, "manifest.json");
        var m = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        if (how == "null entry") m["files"]!.AsArray().Add((System.Text.Json.Nodes.JsonNode?)null);
        else if (how == "null facets") m["facets"] = null;
        else m["bodies"] = new System.Text.Json.Nodes.JsonObject { ["policy"] = 999 };
        File.WriteAllText(path, m.ToJsonString());
        Refused(dir, "*manifest*");
    }

    [Fact]
    public void Out_equal_inside_or_around_previous_is_refused()
    {
        var (dir, _) = ArtPack();
        foreach (var o in new[] { dir, Path.Combine(dir, "sub"), _t.Root, dir.ToUpperInvariant() })
        {
            if (o != dir && !OperatingSystem.IsWindows() && o == dir.ToUpperInvariant()) continue;
            FluentActions.Invoking(() => PreviousPack.Open(dir, o, Art)).Should().Throw<PreviousPackException>().WithMessage("*--out*");
        }
    }
}
