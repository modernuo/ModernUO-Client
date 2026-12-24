using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public sealed class FixedPlacesAnimTableTests
{
    private static AnimFrameEntry F(int place) => new() { Sprite = new SpriteEntry { Page = (ushort)(place / 100), X = (ushort)(place % 100 + 2), Y = 2, W = 5, H = 5 }, CenterX = (short)place };
    private static AnimFrameEntry[] Run(params int[] places) => places.Select(F).ToArray();
    private static uint[] Pal(int n, uint value = 0) => Enumerable.Repeat(value, n).ToArray();
    private static AnimDirEntry[] Block(params uint[] first) => first.Select(f => new AnimDirEntry { FirstFrame = f, FrameCount = 1 }).ToArray();
    private static ushort[] Palette(ushort c) { var p = new ushort[256]; p[1] = c; return p; }

    /// <summary>One body per entry: action 0 only, one run per stored direction, as AnimConvert builds them.</summary>
    private static (AnimTables Tables, AnimBodyEntry[] Bodies) Build(PreviousAnims? prev, params (int Body, int[][] Runs)[] bodies)
    {
        var t = new AnimTables(prev);
        var table = new AnimBodyEntry[100];
        int job = 0;
        foreach (var (b, runs) in bodies.OrderBy(x => x.Body))
        {
            var first = new uint[5];
            for (int d = 0; d < 5; d++) first[d] = t.Frames(b, 0, d, job++, Run(runs[d]), Pal(runs[d].Length));
            var dirs = Enumerable.Range(0, 8).Select(d =>
            {
                var (sd, _) = AnimConst.MapDirection(d);
                return new AnimDirEntry { FirstFrame = first[sd], FrameCount = (ushort)runs[sd].Length, StoredDir = sd };
            }).ToArray();
            table[b].ActionCount = 1;
            table[b].FirstDir = t.BodyDirs(b, dirs);
        }
        return (t, table);
    }

    private static PreviousAnims Prev((AnimTables Tables, AnimBodyEntry[] Bodies) p) =>
        PreviousAnims.FromTables(p.Bodies, p.Tables.DirTable(), p.Tables.FrameTable(), p.Tables.FramePalettes(), p.Tables.PaletteTable());

    private static int[][] Five(int from) => Enumerable.Range(0, 5).Select(d => new[] { from + d * 2, from + d * 2 + 1 }).ToArray();

    [Fact]
    public void Without_previous_runs_come_in_job_order()
    {
        var t = new AnimTables(null);
        t.Frames(1, 0, 0, 0, Run(1, 2), Pal(2, 7)).Should().Be(0);
        t.Frames(1, 0, 1, 1, [], []).Should().Be(2, "an empty run gets the number of the next frame");
        t.Frames(1, 0, 2, 2, Run(3), Pal(1)).Should().Be(2);
        t.Frames(2, 0, 0, 0, Run(1, 2), Pal(2, 7)).Should().Be(0, "two bodies share a job");
        t.Frames(2, 0, 1, 3, Run(3), Pal(1)).Should().Be(3, "equal content of another job is not merged");
        t.FrameTable().Should().Equal(Run(1, 2, 3, 3));
        t.FramePalettes().Should().Equal(7u, 7u, 0u, 0u);
        t.BodyDirs(1, Block(0, 1)).Should().Be(0);
        t.BodyDirs(2, Block(2)).Should().Be(2);
        t.DirTable().Should().Equal(Block(0, 1, 2));
        t.Palette(Palette(5)).Should().Be(0);
        t.Palette(Palette(6)).Should().Be(1);
        t.Palette(Palette(5)).Should().Be(0);
        t.PaletteTable().Length.Should().Be(512);
    }

    [Fact]
    public void The_same_input_again_gives_equal_tables()
    {
        var a = Build(null, (3, Five(0)), (9, Five(20)));
        a.Tables.Palette(Palette(5));
        var b = Build(Prev(a), (3, Five(0)), (9, Five(20)));
        b.Tables.Palette(Palette(5)).Should().Be(0);
        b.Bodies.Should().Equal(a.Bodies);
        b.Tables.DirTable().Should().Equal(a.Tables.DirTable());
        b.Tables.FrameTable().Should().Equal(a.Tables.FrameTable());
        b.Tables.FramePalettes().Should().Equal(a.Tables.FramePalettes());
        b.Tables.PaletteTable().Should().Equal(a.Tables.PaletteTable());
    }

    [Fact]
    public void A_new_body_with_a_low_id_shifts_no_frame_direction_or_palette_number()
    {
        var a = Build(null, (3, Five(0)), (9, Five(20)));
        a.Tables.Palette(Palette(5));
        var b = Build(Prev(a), (1, Five(40)), (3, Five(0)), (9, Five(20)));
        b.Tables.Palette(Palette(4)).Should().Be(1);
        b.Bodies[3].Should().Be(a.Bodies[3]);
        b.Bodies[9].Should().Be(a.Bodies[9]);
        b.Bodies[1].FirstDir.Should().Be(16);
        b.Tables.DirTable().Take(16).Should().Equal(a.Tables.DirTable());
        b.Tables.FrameTable().Take(20).Should().Equal(a.Tables.FrameTable());
        b.Tables.FrameTable().Skip(20).Should().Equal(Run(40, 41, 42, 43, 44, 45, 46, 47, 48, 49));
    }

    [Fact]
    public void A_removed_body_leaves_all_numbers()
    {
        var a = Build(null, (3, Five(0)), (9, Five(20)));
        var b = Build(Prev(a), (9, Five(20)));
        b.Bodies[9].Should().Be(a.Bodies[9]);
        b.Tables.DirTable().Should().Equal(a.Tables.DirTable());
        b.Tables.FrameTable().Should().Equal(a.Tables.FrameTable());
        var c = Build(Prev(b), (3, Five(0)), (9, Five(20)));
        c.Tables.FrameTable().Length.Should().Be(a.Tables.FrameTable().Length, "a body that comes back finds its frames");
    }

    [Fact]
    public void A_changed_run_is_appended_and_only_its_directions_change()
    {
        var a = Build(null, (3, Five(0)));
        var runs = Five(0);
        runs[2] = [70, 71, 72];
        var b = Build(Prev(a), (3, runs));
        b.Bodies[3].Should().Be(a.Bodies[3], "the block has the same size, so it is reused");
        b.Tables.FrameTable().Skip(10).Should().Equal(Run(70, 71, 72));
        for (int d = 0; d < 8; d++)
        {
            bool changed = AnimConst.MapDirection(d).Stored == 2;
            (b.Tables.DirTable()[d].FirstFrame == 10 && b.Tables.DirTable()[d].FrameCount == 3).Should().Be(changed);
            if (!changed) b.Tables.DirTable()[d].Should().Be(a.Tables.DirTable()[d]);
        }
    }

    [Fact]
    public void A_frame_that_only_changed_its_palette_is_another_run()
    {
        var a = Build(null, (3, Five(0)));
        var t = new AnimTables(Prev(a));
        t.Frames(3, 0, 0, 0, Run(0, 1), Pal(2, 1)).Should().Be(10);
    }

    [Fact]
    public void More_actions_append_a_new_block()
    {
        var a = Build(null, (3, Five(0)), (9, Five(20)));
        var t = new AnimTables(Prev(a));
        t.BodyDirs(3, [.. Block(0, 1, 2, 3, 4, 5, 6, 7), .. Block(8, 9, 10, 11, 12, 13, 14, 15)]).Should().Be(16);
        t.BodyDirs(9, Block(0, 1, 2, 3, 4, 5, 6, 7)).Should().Be(8);
        t.DirTable().Length.Should().Be(32);
    }

    [Fact]
    public void Two_old_runs_with_equal_content_both_keep_their_numbers()
    {
        var a = Build(null, (3, Five(0)), (9, Five(0))); // different jobs, same frames
        a.Tables.FrameTable().Length.Should().Be(20);
        var b = Build(Prev(a), (3, Five(0)), (9, Five(0)));
        b.Tables.DirTable().Should().Equal(a.Tables.DirTable());
        b.Tables.FrameTable().Length.Should().Be(20);
    }

    [Fact]
    public void Too_many_palettes_or_frames_stop_with_advice_to_repack()
    {
        var t = new AnimTables(null);
        for (int i = 0; i < AnimPaletteFile.MaxPalettes; i++)
        {
            var p = Palette((ushort)i);
            p[2] = 1;
            t.Palette(p);
        }
        FluentActions.Invoking(() => t.Palette(Palette(9))).Should().Throw<PreviousPackException>().WithMessage("*palettes*without --previous*");
        var many = new AnimFrameEntry[AnimPaletteFile.MaxFrames];
        var pal = new uint[many.Length];
        t.Frames(1, 0, 0, 0, many, pal);
        FluentActions.Invoking(() => t.Frames(1, 0, 1, 1, Run(1), Pal(1))).Should().Throw<PreviousPackException>().WithMessage("*frames*without --previous*");
    }
}
