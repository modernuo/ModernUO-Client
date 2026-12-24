using System.Runtime.InteropServices;
using FluentAssertions;
using Uo.Pack;
using Xunit;
using static Uo.Converter.Tests.FixedPlacesTestPack;

namespace Uo.Converter.Tests;

public sealed class FixedPlacesArtTests : IDisposable
{
    private const int Table = 1000;
    private readonly FixedPlacesTestPack _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>70 sprites on every fifth id: two pages, the second one partly filled.</summary>
    private static List<SpriteImage> Base() => Enumerable.Range(0, 70).Select(i => Sprite(i * 5, 60 + i % 9, 50 + i % 7, i)).ToList();

    private static SpriteImage New(int id, int w = 40, int h = 30) => Sprite(id, w, h, 10_000 + id);

    private string ArtDir(string name) => Path.Combine(_t.Dir(name), "art");

    private AtlasResult Pack(string name, IEnumerable<SpriteImage> sprites, string? previous = null)
    {
        var prev = previous == null ? null : PreviousPack.Open(_t.Dir(previous), _t.Dir(name), new HashSet<string> { "art" }).Art;
        var res = AtlasBuilder.Build(ArtDir(name), Table, sprites.OrderBy(s => s.Id).ToList(), previous: prev);
        SpriteTable.Write(Path.Combine(ArtDir(name), "sprites.bin"), res.Entries);
        WriteManifest(_t.Dir(name));
        return res;
    }

    private byte[] Page(string name, int p) => File.ReadAllBytes(PackConst.PagePath(ArtDir(name), p));

    /// <summary>The stored (compressed) frames of a page file.</summary>
    private static List<byte[]> Frames(byte[] file)
    {
        var body = file.AsSpan(StructIo.SizeOf<FileHeader>());
        var h = ChunkedFile.ReadHeader(body);
        var sizes = MemoryMarshal.Cast<byte, uint>(body.Slice(ChunkedFile.HeaderBytes, (int)h.ChunkCount * 4));
        int at = ChunkedFile.HeaderBytes + (int)h.ChunkCount * 4;
        var res = new List<byte[]>();
        foreach (uint s in sizes) { res.Add(body.Slice(at, (int)s).ToArray()); at += (int)s; }
        return res;
    }

    /// <summary>Every sprite of <paramref name="sprites"/> reads back from the pages at its table entry.</summary>
    private void Holds(string name, SpriteEntry[] entries, IEnumerable<SpriteImage> sprites)
    {
        var pages = Directory.GetFiles(ArtDir(name), "page_*.bin").Order().Select(p => PageCodec.ReadMip(p, 0, out _)).ToArray();
        foreach (var s in sprites.Where(s => s.AliasOf < 0))
        {
            var e = entries[s.Id];
            (e.W, e.H, e.OrigW, e.OrigH, e.Flags).Should().Be(((ushort)s.W, (ushort)s.H, (ushort)s.OrigW, (ushort)s.OrigH, s.Flags));
            for (int y = 0; y < s.H; y++)
                pages[e.Page].AsSpan((e.Y + y) * Side + e.X, s.W).SequenceEqual(s.Pixels.AsSpan(y * s.W, s.W)).Should().BeTrue($"sprite {s.Id} row {y}");
        }
    }

    private static int LastRow(SpriteEntry[] entries, int page) => entries.Where(e => e.Present && e.Page == page).Max(e => e.Y + e.H + PackConst.Gutter);

    [Fact]
    public void Without_previous_the_output_is_unchanged()
    {
        Pack("a", Base());
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var f in Directory.GetFiles(ArtDir("a")).Order(StringComparer.Ordinal)) sha.AppendData(File.ReadAllBytes(f));
        // taken from the converter before --previous (500ed46db); a new zstd version in .NET changes it too
        Convert.ToHexStringLower(sha.GetHashAndReset()).Should().Be("170f5db7930af448a8cabb8e5f729445ac580ac3ff5d8d60adcb0f07f1c5ceb6");
    }

    [Fact]
    public void The_same_sprites_again_give_identical_files()
    {
        Pack("a", Base());
        var r = Pack("b", Base(), "a");
        Hashes(ArtDir("b")).Should().BeEquivalentTo(Hashes(ArtDir("a")));
        (r.Kept, r.Added, r.PagesCopied, r.PagesWritten, r.PageCount).Should().Be((70, 0, 2, 0, 2));
    }

    [Fact]
    public void Added_ids_in_gaps_move_nothing_and_change_only_the_newest_page()
    {
        var a = Pack("a", Base());
        var add = new[] { New(1), New(2), New(17), New(203) };
        var b = Pack("b", Base().Concat(add), "a");
        foreach (var s in Base()) b.Entries[s.Id].Should().Be(a.Entries[s.Id]);
        Page("b", 0).Should().Equal(Page("a", 0));
        add.Should().OnlyContain(s => b.Entries[s.Id].Page == 1);
        (b.PageCount, b.Kept, b.Added, b.PagesCopied, b.PagesWritten).Should().Be((2, 70, 4, 1, 1));
        Holds("b", b.Entries, Base().Concat(add));
    }

    [Fact]
    public void New_art_starts_at_a_frame_border_below_the_last_release()
    {
        var a = Pack("a", Base());
        int border = (LastRow(a.Entries, 1) + BorderRows - 1) / BorderRows * BorderRows;
        var b = Pack("b", Base().Append(New(1)), "a");
        (b.Entries[1].X, b.Entries[1].Y).Should().Be((PackConst.Gutter, (ushort)(border + PackConst.Gutter)));
        var (fa, fb) = (Frames(Page("a", 1)), Frames(Page("b", 1)));
        for (int i = 0; i < border / BorderRows; i++) fb[i].Should().Equal(fa[i], $"frame {i} holds only old art");
        fb[border / BorderRows].Should().NotEqual(fa[border / BorderRows]);

        var c = Pack("c", Base().Append(New(1)).Append(New(2)), "b");
        c.Entries[1].Should().Be(b.Entries[1]);
        c.Entries[2].Y.Should().Be((ushort)(border + BorderRows + PackConst.Gutter), "the third release starts below the second");
    }

    [Fact]
    public void A_full_newest_page_opens_a_new_page()
    {
        Pack("a", Base());
        var add = Enumerable.Range(0, 60).Select(i => New(i * 5 + 1, 70, 60)).ToArray();
        var b = Pack("b", Base().Concat(add), "a");
        b.PageCount.Should().BeGreaterThan(2);
        add.Should().OnlyContain(s => b.Entries[s.Id].Page >= 1);
        Page("b", 0).Should().Equal(Page("a", 0));
        Holds("b", b.Entries, Base().Concat(add));
    }

    [Fact]
    public void Art_that_does_not_fit_below_leaves_the_newest_page_as_it_is()
    {
        Pack("a", Base());
        var b = Pack("b", Base().Append(New(1, 300, 500)), "a");
        b.Entries[1].Page.Should().Be(2);
        Page("b", 1).Should().Equal(Page("a", 1));
        (b.PagesCopied, b.PagesWritten).Should().Be((2, 1));
    }

    [Theory]
    [InlineData(60, 50)] // same size
    [InlineData(80, 65)] // grown
    public void An_edited_sprite_goes_to_the_newest_page_and_its_old_page_stays_identical(int w, int h)
    {
        var a = Pack("a", Base());
        var edited = Base();
        (edited[0].W, edited[0].H).Should().Be((60, 50));
        edited[0] = Sprite(0, w, h, 777);
        var b = Pack("b", edited, "a");
        a.Entries[0].Page.Should().Be(0);
        b.Entries[0].Page.Should().Be(1);
        Page("b", 0).Should().Equal(Page("a", 0));
        foreach (var s in edited.Skip(1)) b.Entries[s.Id].Should().Be(a.Entries[s.Id]);
        Holds("b", b.Entries, edited);
    }

    [Fact]
    public void A_removed_sprite_changes_only_the_table()
    {
        Pack("a", Base());
        var b = Pack("b", Base().Skip(1), "a");
        b.Entries[0].Present.Should().BeFalse();
        for (int p = 0; p < 2; p++) Page("b", p).Should().Equal(Page("a", p));
    }

    [Fact]
    public void Removing_everything_on_the_newest_page_keeps_the_page_and_its_rows()
    {
        var a = Pack("a", Base());
        var left = Base().Where(s => a.Entries[s.Id].Page == 0).ToList();
        var b = Pack("b", left, "a");
        b.PageCount.Should().Be(2);
        Page("b", 1).Should().Equal(Page("a", 1));
        var c = Pack("c", left.Append(New(1)), "b");
        c.Entries[1].Page.Should().Be(1);
        ((int)c.Entries[1].Y).Should().BeGreaterThan(LastRow(a.Entries, 1), "removed art still occupies its rows");
        Holds("c", c.Entries, left.Append(New(1)));
    }

    [Fact]
    public void Art_whose_last_row_is_almost_transparent_is_not_written_over_and_may_come_back()
    {
        // the last 62 rows of the page hold one texel per row: only they tell where the used part ends
        var px = new uint[20 * 126];
        for (int y = 0; y < 126; y++) px[y * 20 + y % 20] = 0xFFFFFFFF;
        var thin = SpriteImage.Trim(900, px, 20, 126, SpriteFlags.None)!;
        var wide = Sprite(1, 100, 60, 1);
        var a = Pack("a", [wide, thin]).Entries;
        var later = Enumerable.Range(300, 20).Select(i => New(i)).ToList();
        Pack("b", [wide], "a");
        var c = Pack("c", [wide, .. later], "b").Entries;
        c.Where((e, id) => id >= 300 && e.Present).Min(e => (int)e.Y).Should().BeGreaterThanOrEqualTo(a[900].Y + 126 + PackConst.Gutter);
        Holds("c", a, [thin]); // still on the page, though no id names it
        var d = Pack("d", [wide, .. later, thin], "c").Entries;
        Holds("d", d, [wide, .. later, thin]);
        d[300].Should().Be(c[300]);
    }

    [Fact]
    public void An_id_with_the_old_pixels_keeps_the_place_when_another_id_is_edited()
    {
        var a = Pack("a", Base().Append(Alias(901, 0)));
        a.Entries[901].Should().Be(a.Entries[0]);
        var next = Base();
        next[0] = Sprite(0, 60, 50, 777);
        next.Add(Sprite(901, 60, 50, 0)); // the pixels id 0 had
        var b = Pack("b", next, "a");
        b.Entries[901].Should().Be(a.Entries[901]);
        b.Entries[0].Page.Should().Be(1);
        Holds("b", b.Entries, next);
    }

    [Fact]
    public void A_kept_sprite_takes_its_flags_from_the_new_source()
    {
        Pack("a", [Sprite(1, 30, 30, 5)]);
        Pack("b", [Sprite(1, 30, 30, 5, SpriteFlags.Land)], "a").Entries[1].Flags.Should().Be(SpriteFlags.Land);
    }

    [Fact]
    public void The_mips_of_the_newest_page_equal_mips_built_from_scratch()
    {
        Pack("a", Base());
        Pack("b", Base().Append(New(1)), "a");
        var path = PackConst.PagePath(ArtDir("b"), 1);
        int mips = ConvertOptions.MipsFor(Side);
        var chain = new byte[AtlasPage.ChainBytes(Side, mips)];
        MemoryMarshal.AsBytes(PageCodec.ReadMip(path, 0, out _).AsSpan()).CopyTo(chain);
        AtlasBuilder.BuildMips(chain, Side, mips);
        using var s = AtlasPage.OpenChain(path, out var h);
        var stored = new byte[h.DataBytes];
        s.ReadExactly(stored);
        stored.Should().Equal(PageCodec.EncodeB5G5R5A1(chain, Side, mips));
    }

    [Fact]
    public void Equal_frames_are_copied_even_when_the_encoder_differs()
    {
        var a = Pack("a", Base());
        for (int p = 0; p < 2; p++)
        {
            var path = PackConst.PagePath(ArtDir("a"), p);
            byte[] logical;
            using (var s = AtlasPage.OpenChain(path, out var h))
            {
                logical = new byte[StructIo.SizeOf<PageHeader>() + (int)h.DataBytes];
                MemoryMarshal.Write(logical, in h);
                s.ReadExactly(logical.AsSpan(StructIo.SizeOf<PageHeader>()));
            }
            using var f = ReplacingFile.Create(path);
            StructIo.WriteHeader(f, PackConst.MagicPage, FileKind.ChunkedZstd);
            ChunkedFile.Write(f, logical, PackCodec.Zstd, Chunk, level: 3);
            f.Commit();
        }
        WriteManifest(_t.Dir("a"));
        Pack("b", Base().Append(New(1)), "a");
        Page("b", 0).Should().Equal(Page("a", 0));
        int border = (LastRow(a.Entries, 1) + BorderRows - 1) / BorderRows;
        var (fa, fb) = (Frames(Page("a", 1)), Frames(Page("b", 1)));
        for (int i = 0; i < border; i++) fb[i].Should().Equal(fa[i], $"frame {i} is unchanged");
    }

    [Fact]
    public void Thread_count_does_not_change_the_output()
    {
        Pack("a", Base());
        var next = Base().Concat(Enumerable.Range(0, 60).Select(i => New(i * 5 + 1, 70, 60))).ToList();
        ConvertOptions.Threads = 1;
        Pack("b", next, "a");
        ConvertOptions.Threads = 7;
        Pack("c", next, "a");
        Hashes(ArtDir("c")).Should().BeEquivalentTo(Hashes(ArtDir("b")));
    }

    [Fact]
    public void Pages_left_in_the_output_folder_are_deleted()
    {
        Pack("a", Base());
        Pack("b", Base().Concat(Enumerable.Range(0, 60).Select(i => New(i * 5 + 1, 70, 60))));
        Directory.GetFiles(ArtDir("b"), "page_*.bin").Length.Should().BeGreaterThan(2);
        Pack("b", Base(), "a");
        Hashes(ArtDir("b")).Should().BeEquivalentTo(Hashes(ArtDir("a")));
    }

    [Fact]
    public void Verify_accepts_pages_beyond_the_table_but_no_gap_and_no_missing_page()
    {
        Pack("a", Base()); // two pages
        string[] Check(int named) { Verify.Reset(); Verify.CheckPageFiles(ArtDir("a"), named); return Verify.Failures.ToArray(); }
        Check(2).Should().BeEmpty();
        Check(1).Should().BeEmpty();
        Check(3).Should().ContainSingle();
        File.Delete(PackConst.PagePath(ArtDir("a"), 0));
        Check(1).Should().ContainSingle();
        Verify.Reset();
    }
}
