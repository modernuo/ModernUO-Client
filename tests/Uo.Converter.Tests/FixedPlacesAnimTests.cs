using ClassicUO.IO;
using FluentAssertions;
using Uo.Pack;
using Xunit;
using static Uo.Converter.Tests.FixedPlacesTestPack;

namespace Uo.Converter.Tests;

/// <summary>Pages only: no install.</summary>
public sealed class FixedPlacesAnimPageTests : IDisposable
{
    private readonly FixedPlacesTestPack _t = new();
    public void Dispose() => _t.Dispose();

    private static readonly ushort[] Colours = [1, 2, 3, 900];

    [Fact]
    public void New_frames_start_on_a_new_page()
    {
        var dir = _t.Dir("anim");
        var atlas = new StreamingAtlas(dir, firstPage: 7);
        var f = Frame(100, 90, 1, Colours);
        var places = Enumerable.Range(0, 6).Select(_ => atlas.Add(f.Image, f.Indices, f.Palette)).ToArray();
        atlas.Finish();
        places[0].Page.Should().Be(7);
        places[^1].Page.Should().Be(8);
        atlas.PageCount.Should().Be(9);
        Directory.GetFiles(dir).Select(Path.GetFileName).Order().Should().Equal("page_0007.bin", "page_0008.bin");
    }

    [Fact]
    public void No_new_frames_write_no_page()
    {
        var dir = _t.Dir("anim");
        Directory.CreateDirectory(dir);
        var atlas = new StreamingAtlas(dir, firstPage: 7);
        atlas.Finish();
        atlas.PageCount.Should().Be(7);
        Directory.GetFiles(dir).Should().BeEmpty();
    }

    [Fact]
    public void The_page_number_that_means_absent_is_never_given_out()
    {
        var atlas = new StreamingAtlas(_t.Dir("anim"), firstPage: PackConst.NoPage - 1);
        var f = Frame(200, 200, 1, Colours);
        atlas.Add(f.Image, f.Indices, f.Palette).Page.Should().Be(PackConst.NoPage - 1);
        FluentActions.Invoking(() => atlas.Add(f.Image, f.Indices, f.Palette)).Should().Throw<PreviousPackException>().WithMessage("*pages*without --previous*");
    }
}

/// <summary>AnimConvert.Run on a few bodies of a real install.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class FixedPlacesAnimInstallTests : IDisposable
{
    private readonly FixedPlacesTestPack _t = new();

    public FixedPlacesAnimInstallTests() => ConvertOptions.AnimPageSizeOverride = 1024;

    public void Dispose()
    {
        AnimConvert.Bodies = null;
        _t.Dispose();
    }

    private string Anim(string name) => Path.Combine(_t.Dir(name), "anim");

    private void Convert(string name, int[] bodies, string? previous = null)
    {
        var fm = BodyChoicesInstallTests.Fm();
        AnimConvert.Bodies = [.. bodies];
        var prev = previous == null ? null : PreviousPack.Open(_t.Dir(previous), _t.Dir(name), new HashSet<string> { "anims" }).Anims;
        AnimConvert.Run(fm, _t.Dir(name), BodyPlan.Build(fm, BodyChoices.Default), prev);
        WriteManifest(_t.Dir(name));
    }

    /// <summary>What the client draws for a body: every frame's texels, size and centre.</summary>
    private Dictionary<int, List<CellKey>> Drawn(string name, params int[] bodies)
    {
        var (table, dirs, frames) = AnimTableFile.Read(Path.Combine(Anim(name), AnimTableFile.FileName));
        var (fp, pal) = AnimPaletteFile.Read(Path.Combine(Anim(name), AnimPaletteFile.FileName));
        var pages = new Dictionary<int, byte[]>();
        var res = new Dictionary<int, List<CellKey>>();
        foreach (var b in bodies)
        {
            var l = res[b] = new();
            for (int a = 0; a < table[b].ActionCount; a++)
                for (int d = 0; d < 8; d++)
                {
                    var run = AnimTableFile.Frames(table, dirs, frames, b, a, d, out var de);
                    for (int i = 0; i < run.Length; i++)
                    {
                        var e = run[i].Sprite;
                        var px = new uint[e.Present ? e.W * e.H : 0];
                        if (e.Present)
                        {
                            if (!pages.TryGetValue(e.Page, out var idx))
                            {
                                using var s = AtlasPage.OpenChain(PackConst.PagePath(Anim(name), e.Page), out var h);
                                s.ReadExactly(idx = pages[e.Page] = new byte[h.DataBytes]);
                            }
                            for (int y = 0; y < e.H; y++)
                                for (int x = 0; x < e.W; x++)
                                    px[y * e.W + x] = pal[fp[de.FirstFrame + i] * 256 + idx[(e.Y + y) * 1024 + e.X + x]];
                        }
                        l.Add(CellKey.Of(px, run[i].CenterX, run[i].CenterY, e.TrimX, e.TrimY, e.OrigW, e.OrigH));
                    }
                }
        }
        return res;
    }

    // SequenceEqual, not BeEquivalentTo: these are tens of thousands of frames
    private void DrawnAlike(string x, string y, int[] bodies)
    {
        var (dx, dy) = (Drawn(x, bodies), Drawn(y, bodies));
        foreach (var b in bodies)
        {
            dx[b].Should().NotBeEmpty();
            dx[b].SequenceEqual(dy[b]).Should().BeTrue($"body {b} is drawn alike");
        }
    }

    private static readonly int[] Old = [28, 95, 200, 400];

    [ClassicUoFact]
    public void The_same_bodies_again_give_identical_files()
    {
        Convert("a", Old);
        Convert("b", Old, "a");
        Hashes(Anim("b")).Should().BeEquivalentTo(Hashes(Anim("a")));
    }

    [ClassicUoFact]
    public void Adding_a_body_below_the_others_keeps_all_old_pages_and_numbers()
    {
        Convert("a", Old);
        Convert("b", [9, .. Old], "a");
        Convert("fresh", [9, .. Old]);
        var (ha, hb) = (Hashes(Anim("a")), Hashes(Anim("b")));
        foreach (var (file, hash) in ha.Where(f => f.Key.StartsWith("page_"))) hb[file].Should().Be(hash);
        hb.Count.Should().BeGreaterThan(ha.Count);
        var a = AnimTableFile.Read(Path.Combine(Anim("a"), AnimTableFile.FileName));
        var b = AnimTableFile.Read(Path.Combine(Anim("b"), AnimTableFile.FileName));
        foreach (var body in Old) b.Bodies[body].Should().Be(a.Bodies[body]);
        b.Dirs.AsSpan(0, a.Dirs.Length).SequenceEqual(a.Dirs).Should().BeTrue();
        b.Frames.AsSpan(0, a.Frames.Length).SequenceEqual(a.Frames).Should().BeTrue();
        var (fa, pa) = AnimPaletteFile.Read(Path.Combine(Anim("a"), AnimPaletteFile.FileName));
        var (fb, pb) = AnimPaletteFile.Read(Path.Combine(Anim("b"), AnimPaletteFile.FileName));
        fb.AsSpan(0, fa.Length).SequenceEqual(fa).Should().BeTrue();
        pb.AsSpan(0, pa.Length).SequenceEqual(pa).Should().BeTrue();
        DrawnAlike("b", "fresh", [9, .. Old]);
    }

    [ClassicUoFact]
    public void Removing_a_body_and_bringing_it_back_adds_no_page()
    {
        Convert("a", Old);
        Convert("b", [95, 200, 400], "a");
        AnimTableFile.Read(Path.Combine(Anim("b"), AnimTableFile.FileName)).Bodies[28].HasFrames.Should().BeFalse();
        Convert("c", Old, "b");
        var (ha, hb, hc) = (Hashes(Anim("a")), Hashes(Anim("b")), Hashes(Anim("c")));
        foreach (var (file, hash) in ha.Where(f => f.Key.StartsWith("page_"))) (hb[file], hc[file]).Should().Be((hash, hash));
        hc.Count.Should().Be(ha.Count);
        DrawnAlike("c", "a", Old);
    }

    [ClassicUoFact]
    public void A_known_frame_keeps_its_palette_when_its_source_palette_gains_colours()
    {
        // The converter reduces a source palette to the colours that the converted frames use, so more bodies on one
        // palette give another reduced palette. Simulated: the previous pack's palettes with one more, unused colour.
        Convert("a", Old);
        var path = Path.Combine(Anim("a"), AnimPaletteFile.FileName);
        var (fp, pal) = AnimPaletteFile.Read(path);
        int changed = 0;
        for (int p = 0; p < pal.Length; p += 256)
            if (pal[p + 255] == 0) { pal[p + 255] = 0x8001; changed++; }
        changed.Should().BeGreaterThan(0);
        AnimPaletteFile.Write(path, fp, pal);
        WriteManifest(_t.Dir("a"));
        Convert("b", Old, "a");
        Hashes(Anim("b")).Should().BeEquivalentTo(Hashes(Anim("a")), "known frames bring their palette; no other palette is stored");
    }
}
