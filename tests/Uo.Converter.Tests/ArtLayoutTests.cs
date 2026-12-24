using System.Runtime.InteropServices;
using ClassicUO.Utility;
using FluentAssertions;
using Uo.Pack;
using Xunit;
using static Uo.Converter.Tests.FixedPlacesTestPack;

namespace Uo.Converter.Tests;

/// <summary>The client's own art layout: the pack's sprites in id order again, built from the pack's pages.</summary>
public sealed class ArtLayoutTests : IDisposable
{
    private const int Table = 2000;
    private readonly FixedPlacesTestPack _t = new();
    public void Dispose() => _t.Dispose();

    private string ArtDir(string name) => Path.Combine(_t.Dir(name), "art");

    private SpriteEntry[] Pack(string name, IEnumerable<SpriteImage> sprites, string? previous = null)
    {
        var prev = previous == null ? null : PreviousPack.Open(_t.Dir(previous), _t.Dir(name), new HashSet<string> { "art" }).Art;
        var res = AtlasBuilder.Build(ArtDir(name), Table, sprites.OrderBy(s => s.Id).ToList(), previous: prev);
        SpriteTable.Write(Path.Combine(ArtDir(name), "sprites.bin"), res.Entries);
        WriteManifest(_t.Dir(name));
        return res.Entries;
    }

    private static List<SpriteImage> Base() => Enumerable.Range(0, 200).Select(i => Sprite(i * 8, 60 + i % 9, 50 + i % 7, i)).ToList();
    private static SpriteImage New(int id) => Sprite(id, 40 + id % 11, 30 + id % 5, 10_000 + id);
    private static List<SpriteImage> Added(int n) => Enumerable.Range(0, n).Select(i => New(i * 13 + 1)).Where(s => s.Id % 8 != 0).ToList();

    private string Build(string name, SpriteEntry[] table, CancellationToken cancel = default)
    {
        var o = _t.Dir(name);
        Directory.CreateDirectory(o);
        ArtLayout.Build(ArtDir("b"), ArtLayout.Create(table, Side), o, Side, ConvertOptions.MipsFor(Side), Chunk, cancel);
        return o;
    }

    private static ushort[] Texels(string dir, int page)
    {
        using var s = AtlasPage.OpenChain(PackConst.PagePath(dir, page), out var h);
        var b = new byte[h.DataBytes];
        s.ReadExactly(b);
        return MemoryMarshal.Cast<byte, ushort>(b).ToArray();
    }

    [Fact]
    public void A_fresh_pack_has_no_strays_and_its_plan_is_its_own_layout()
    {
        var table = Pack("a", Base());
        ArtLayout.Strays(table).Should().Be(0);
        ArtLayout.Create(table, Side).Entries.Should().Equal(table);
    }

    [Fact]
    public void Aliases_from_low_to_high_ids_are_no_strays()
    {
        var sprites = Base();
        sprites.AddRange(Enumerable.Range(0, 60).Select(i => Alias(i * 8 + 3, 1592 - i * 8)));
        ArtLayout.Strays(Pack("a", sprites)).Should().Be(0);
    }

    [Fact]
    public void New_art_on_the_newest_page_counts_as_strays_and_the_new_layout_has_none()
    {
        Pack("a", Base());
        var table = Pack("b", [.. Base(), .. Added(80)], "a");
        table.Max(e => e.Present ? e.Page : 0).Should().BeGreaterThan(3);
        ArtLayout.Strays(table).Should().BeGreaterThan(20);
        ArtLayout.Strays(ArtLayout.Create(table, Side).Entries).Should().Be(0);
    }

    [Fact]
    public void The_layout_equals_a_fresh_conversion_texel_for_texel_with_mips()
    {
        List<SpriteImage> all = [.. Base().Skip(10), .. Added(80)];
        Pack("a", Base());
        var table = Pack("b", all, "a"); // ten sprites removed, eighty added
        var fresh = Pack("fresh", all);
        var o = Build("out", table);
        SpriteTable.Read(Path.Combine(o, "sprites.bin")).Should().Equal(fresh);
        int pages = Directory.GetFiles(ArtDir("fresh"), "page_*.bin").Length;
        Directory.GetFiles(o, "page_*.bin").Length.Should().Be(pages);
        for (int p = 0; p < pages; p++) Texels(o, p).AsSpan().SequenceEqual(Texels(ArtDir("fresh"), p)).Should().BeTrue($"page {p}");
    }

    [Fact]
    public void Aliases_and_flags_stay()
    {
        List<SpriteImage> all = [.. Base(), .. Added(80), Alias(1999, 16)];
        all[3].Flags = SpriteFlags.RetiredPartialHue;
        Pack("a", Base());
        var table = Pack("b", all, "a");
        var laid = ArtLayout.Create(table, Side).Entries;
        for (int i = 0; i < Table; i++)
            (laid[i].Present, laid[i].W, laid[i].H, laid[i].TrimX, laid[i].TrimY, laid[i].OrigW, laid[i].OrigH, laid[i].Flags)
                .Should().Be((table[i].Present, table[i].W, table[i].H, table[i].TrimX, table[i].TrimY, table[i].OrigW, table[i].OrigH, table[i].Flags));
        (laid[1999].Page, laid[1999].X, laid[1999].Y).Should().Be((laid[16].Page, laid[16].X, laid[16].Y));
    }

    [Fact]
    public void Expansion_equals_the_converters_for_every_colour()
    {
        var all = Enumerable.Range(0, 0x10000).Select(i => (ushort)i).ToArray();
        var rgba = new uint[all.Length];
        PagePixels.DecodeB5G5R5A1(all, rgba);
        rgba.Should().Equal(all.Select(c => c < 0x8000 ? 0u : HuesHelper.Color16To32((ushort)(c & 0x7FFF)) | 0xFF000000));
    }

    [Fact]
    public void A_table_outside_its_pages_is_refused()
    {
        var table = Pack("a", Base());
        table[9] = table[8];
        table[9].W++; // shares the place, not the size
        FluentActions.Invoking(() => ArtLayout.Create(table, Side)).Should().Throw<InvalidDataException>();
        table[9] = default;
        table[9].Page = PackConst.NoPage;
        table[8].X = Side - 3;
        FluentActions.Invoking(() => ArtLayout.Create(table, Side)).Should().Throw<InvalidDataException>();
        table[8].X = 0;
        FluentActions.Invoking(() => ArtLayout.Create(table, Side)).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Cancelling_stops_and_writes_no_table()
    {
        Pack("a", Base());
        var table = Pack("b", [.. Base(), .. Added(80)], "a");
        FluentActions.Invoking(() => Build("out", table, new CancellationToken(true))).Should().Throw<OperationCanceledException>();
        File.Exists(Path.Combine(_t.Dir("out"), "sprites.bin")).Should().BeFalse();
    }
}
