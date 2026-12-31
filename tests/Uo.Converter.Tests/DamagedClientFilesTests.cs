using FluentAssertions;
using MUOC.Assets;
using MUOC.IO;
using MUOC.Utility;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

/// <summary>Client files that are unusual (a frame with 256 colours) or broken: what the converter keeps, leaves out and says.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class DamagedClientFilesTests : IDisposable
{
    private readonly string _uo = Directory.CreateTempSubdirectory("uo-damaged-").FullName;

    public DamagedClientFilesTests() => DataProblems.Clear();

    public void Dispose()
    {
        DataProblems.Clear();
        // the loaders keep their files mapped, and the converter keeps animation files open, for the life of the process
        try { Directory.Delete(_uo, true); } catch (IOException) { }
    }

    private string Write(string name, params byte[] data)
    {
        var path = Path.Combine(_uo, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static byte[] Ints(params int[] v) => v.SelectMany(BitConverter.GetBytes).ToArray();
    private static byte[] Shorts(params int[] v) => v.SelectMany(x => BitConverter.GetBytes((ushort)x)).ToArray();

    private UOFileManager Fm()
    {
        ClientVersionHelper.IsClientVersionValid("7.0.10.3", out var cv);
        return new UOFileManager(cv, _uo);
    }

    // --- frames with 256 colours

    private static uint Rgba(int c) => HuesHelper.Color16To32((ushort)c) | 0xFF000000;

    [Fact]
    public void A_frame_with_255_colours_is_not_touched()
    {
        var px = Enumerable.Range(0, 255).Select(i => Rgba(i * 7)).Append(0u).ToArray();
        var before = px.ToArray();
        FrameColours.Fit(px).Should().Be(0);
        px.Should().Equal(before);
    }

    [Fact]
    public void Of_256_colours_the_rarer_of_the_closest_two_becomes_the_other()
    {
        // greys and blues far apart, plus one pair a single step apart; the first of the pair is drawn three times
        var spread = Enumerable.Range(0, 254).Select(i => (i % 16 * 2) | (i / 16 * 2) << 5).ToArray();
        int common = 30 << 10, rare = 29 << 10;
        var px = spread.Concat([common, common, common, rare]).Select(Rgba).Append(0u).ToArray();
        var before = px.ToArray();
        FrameColours.Fit(px).Should().Be(1);
        px[..^2].Should().Equal(before[..^2]);
        px[^2].Should().Be(Rgba(common));
        px[^1].Should().Be(0, "transparent stays transparent");
        px.Where(p => p != 0).Distinct().Should().HaveCount(255);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)] // UOP: value 0 is transparent, so 255 colours are left
    public void Only_a_palette_of_256_colours_can_exceed_the_page(bool zeroIsTransparent, bool exceeds)
    {
        var palette = Enumerable.Range(0, 256).Select(i => (ushort)i).ToArray();
        FrameColours.CanExceed(palette, zeroIsTransparent).Should().Be(exceeds);
        palette[9] = 0x8008; // the same colour as entry 8
        FrameColours.CanExceed(palette, zeroIsTransparent: false).Should().BeFalse();
    }

    // --- animation blocks

    private static byte[] AnimBlock(int width, int height, Func<int, byte> pixel)
    {
        var b = new List<byte>(Shorts(Enumerable.Range(0, 256).ToArray()));
        b.AddRange(Ints(1, 8));
        b.AddRange(Shorts(0, 0, width, height));
        for (int y = 0; y < height; y++)
        {
            b.AddRange(BitConverter.GetBytes((uint)(((y - height) & 0x3FF) << 12 | width)));
            for (int x = 0; x < width; x++) b.Add(pixel(y * width + x));
        }
        b.AddRange(Ints(0x7FFF7FFF));
        return b.ToArray();
    }

    // anim9.mul: the file handles are kept per file number for the process, and no other test uses number 9
    private AnimConvert.DirJob Job(byte[] block)
    {
        Write("anim9.mul", block);
        var meta = new AnimConvert.BodyMeta { Body = 5, FileIndex = 8, Idx = [new AnimationsLoader.AnimationDirection { Position = 0, Size = (uint)block.Length }] };
        return new AnimConvert.DirJob { Key = new AnimConvert.DirKey(false, 8, 0, (uint)block.Length, 0, false), Meta = meta };
    }

    // --- indexed files

    [Fact]
    public void An_index_entry_past_the_end_is_left_out_and_named_and_the_others_stay()
    {
        var mul = Write("art.mul", new byte[100]);
        var idx = Write("artidx.mul", [.. Ints(0, 50, 0), .. Ints(60, 50, 0), .. Ints(-1, -1, 0), .. Ints(50, 50, 0)]);
        using var file = new UOFileMul(mul, idx);
        file.FillEntries();
        file.Entries.Select(e => e.Length).Should().Equal(50, 0, -1, 50);
        DataProblems.All().Should().Equal(("art.mul", "land tile 0x0001", "the index points past the end of the file (byte 60 + 50 of 100)"));
    }

    [Theory]
    [InlineData(100, 0, "*idx.mul holds no entries (0 bytes)")]
    [InlineData(0, 12, "*x.mul is empty (0 bytes)")]
    public void An_empty_file_is_refused_by_name(int mulBytes, int idxBytes, string message)
    {
        using var file = new UOFileMul(Write("x.mul", new byte[mulBytes]), Write("idx.mul", new byte[idxBytes]));
        file.Invoking(f => f.FillEntries()).Should().Throw<InvalidDataException>().WithMessage(message);
    }

    [Fact]
    public void An_empty_file_can_be_opened_and_closed_and_only_reading_it_fails()
    {
        using var file = new UOFile(Write("statics3.mul"));
        file.Invoking(f => f.ReadUInt8()).Should().Throw<InvalidDataException>().WithMessage("*statics3.mul is empty*");
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, "*x.uop is not a UOP file")]
    [InlineData(new byte[] { 0x4D, 0x59, 0x50, 0, 5, 0, 0, 0 }, "*x.uop is damaged or cut short*")]
    public void A_broken_uop_is_refused_by_name(byte[] data, string message)
    {
        using var file = new UOFileUop(Write("x.uop", data), "build/{0:D8}.dat");
        file.Invoking(f => f.FillEntries()).Should().Throw<InvalidDataException>().WithMessage(message);
    }

    // --- art and gumps

    private ArtInfoCopy Static(params byte[] entry)
    {
        Write("art.mul", entry);
        Write("artidx.mul", [.. new byte[0x4000 * 12], .. Ints(0, entry.Length, 0)]);
        var fm = Fm();
        fm.Arts.Load();
        var a = fm.Arts.GetArt(0x4000);
        var copy = new ArtInfoCopy(a.Width, a.Height, a.Pixels.ToArray());
        fm.Dispose();
        return copy;
    }

    private sealed record ArtInfoCopy(int Width, int Height, uint[] Pixels);

    [Fact]
    public void A_good_static_is_read_as_before()
    {
        // 2x2: row 0 one pixel after a gap of one, row 1 two pixels
        var a = Static([.. Ints(0), .. Shorts(2, 2, 0, 5, 1, 1, 0x7C00, 0, 0, 0, 2, 0x03E0, 0x001F, 0, 0)]);
        (a.Width, a.Height).Should().Be((2, 2));
        a.Pixels.Should().Equal(0u, Rgba(0x7C00), Rgba(0x03E0), Rgba(0x001F));
        DataProblems.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(new[] { 2, 2, 0, 60000, 1, 1, 0x7C00, 0, 0 }, "its rows point outside its data")] // second row far past the end
    [InlineData(new[] { 2, 2, 0, 5, 0, 900, 1, 1, 1, 1, 1, 1 }, "its rows point outside its data")] // a run longer than the picture
    [InlineData(new[] { 30000, 30000, 0, 0, 0, 0 }, "it claims to be 30000x30000 pixels")]
    public void A_damaged_static_is_left_out_and_named(int[] words, string reason)
    {
        Static([.. Ints(0), .. Shorts(words)]).Pixels.Should().BeEmpty();
        DataProblems.All().Should().Equal(("art.mul", "static 0x0000", reason));
    }

    [Theory]
    [InlineData(2, 2, new[] { 2, 0x40000000, 0x00020001, 0x00020001 }, "row 1 starts outside its data")]
    [InlineData(20000, 20000, new[] { 1, 0 }, "it claims to be 20000x20000 pixels in 8 bytes of data")]
    public void A_damaged_gump_is_left_out_by_both_readers(int w, int h, int[] data, string reason)
    {
        var bytes = Ints(data);
        Write("gumpart.mul", bytes);
        Write("gumpidx.mul", Ints(0, bytes.Length, w << 16 | h));
        var fm = Fm();
        fm.Gumps.Load();
        fm.Gumps.GetGump16(0, out int gw, out _, out _).Should().BeNull();
        gw.Should().Be(0);
        fm.Gumps.GetGump(0).Width.Should().Be(0);
        fm.Dispose();
        DataProblems.All().Should().Equal(("gumpart.mul", "entry 0 (0x0000)", reason));
    }

    [Fact]
    public void A_frame_with_all_256_colours_is_read_with_255()
    {
        var frame = AnimConvert.ReadFrames(Fm(), Job(AnimBlock(16, 16, i => (byte)i)))!.Single();
        frame.Merged.Should().Be(1);
        frame.Pixels!.Distinct().Should().HaveCount(255);
    }

    [Fact]
    public void The_client_folder_may_be_named_like_a_facet_file()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_uo, "facet00.mul-old")).FullName;
        File.WriteAllBytes(Path.Combine(dir, "facet01.mul"), new byte[4]);
        File.WriteAllBytes(Path.Combine(dir, "art.mul"), new byte[4]);
        ClientVersionHelper.IsClientVersionValid("7.0.10.3", out var cv);
        var fm = new UOFileManager(cv, dir);
        fm.MultiMaps.Load();
        fm.MultiMaps.FacetPaths.Select(Path.GetFileName).Should().Equal("facet01.mul");
        fm.Dispose();
    }
}
