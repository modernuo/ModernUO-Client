using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.UnitTests.TestSupport;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    /// <summary>World map names, health bars and markers: where each style puts them, and that Classic draws what the map drew
    /// before there was a choice.</summary>
    public sealed class WorldMapLabelsTests
    {
        private const int GumpX = 30, GumpY = 20, GumpWidth = 400, GumpHeight = 300;
        private static readonly Rectangle Window = new Rectangle(GumpX, GumpY, GumpWidth - 8, GumpHeight - 8);
        private static readonly Point Name = new Point(60, 15);
        private static readonly Rectangle None = default;

        private readonly record struct Call(string What, Color Color, Rectangle Source, Rectangle Dest, float Alpha, MapLabelFont Font, string Text, Vector3 Hue);

        private readonly struct Recorder : IMapLabelCanvas
        {
            public Recorder(List<Call> calls) => Calls = calls;

            public readonly List<Call> Calls;

            // 7.5: a width that is not a whole number
            public Vector2 Measure(MapLabelFont font, string text)
            {
                Calls.Add(new Call("measure", default, default, default, 0, font, text, default));

                return text.Length == 0 ? Vector2.Zero : new Vector2(text.Length * 7.5f, font == MapLabelFont.Bold ? 15 : 14);
            }

            public void Fill(Color color, Rectangle dest) => Calls.Add(new Call("fill", color, default, dest, 1, default, null, default));

            public void Sprite(Rectangle source, Rectangle dest, float alpha) => Calls.Add(new Call("sprite", default, source, dest, alpha, default, null, default));

            public void Text(MapLabelFont font, string text, int x, int y, Vector3 hue) =>
                Calls.Add(new Call("text", default, default, new Rectangle(x, y, 0, 0), 1, font, text, hue));
        }

        // counts only, for the allocation test
        private struct Counter : IMapLabelCanvas
        {
            public int Measured, Drawn;

            public Vector2 Measure(MapLabelFont font, string text)
            {
                Measured++;

                return new Vector2(text.Length * 7.5f, 15);
            }

            public void Fill(Color color, Rectangle dest) => Drawn++;
            public void Sprite(Rectangle source, Rectangle dest, float alpha) => Drawn++;
            public void Text(MapLabelFont font, string text, int x, int y, Vector3 hue) => Drawn++;
        }

        private static List<Call> Draw(MapNameStyle style, Point at, in MapLabel label)
        {
            var canvas = new Recorder(new List<Call>());
            WorldMapLabels.Draw(ref canvas, style, WorldMapLabels.ClampAnchor(at, Window), Window, in label, new MapNameSizes());

            return canvas.Calls;
        }

        private static MapLabel Label(string name = "Mirelle", bool bar = true, int hits = 100, bool own = false) =>
            new MapLabel(own ? Color.White : Color.Yellow, own, name, 0x34, bar, hits);

        public static TheoryData<int> NewStyles => new TheoryData<int> { (int) MapNameStyle.Plate, (int) MapNameStyle.Outline, (int) MapNameStyle.PlateAndOutline };

        // ------------------------------------------------------------------------------------------------ the old drawing

        // DrawMobile, DrawWMEntity and DrawHpBar as they were, from the projected point on; frozen here on purpose
        private static void OldLabel(Recorder batcher, Point rot, int x, int y, int Width, int Height, Color color, bool drawName, string name, ushort hue, bool drawHpBar, int hp)
        {
            const int DOT_SIZE = 4;
            const int DOT_SIZE_HALF = DOT_SIZE >> 1;

            if (rot.X < x)
            {
                rot.X = x;
            }

            if (rot.X > x + Width - 8 - DOT_SIZE)
            {
                rot.X = x + Width - 8 - DOT_SIZE;
            }

            if (rot.Y < y)
            {
                rot.Y = y;
            }

            if (rot.Y > y + Height - 8 - DOT_SIZE)
            {
                rot.Y = y + Height - 8 - DOT_SIZE;
            }

            batcher.Fill(color, new Rectangle(rot.X - DOT_SIZE_HALF, rot.Y - DOT_SIZE_HALF, DOT_SIZE, DOT_SIZE));

            if (drawName)
            {
                Vector2 size = batcher.Measure(MapLabelFont.Regular, name);

                if (rot.X + size.X / 2 > x + Width - 8)
                {
                    rot.X = x + Width - 8 - (int) (size.X / 2);
                }
                else if (rot.X - size.X / 2 < x)
                {
                    rot.X = x + (int) (size.X / 2);
                }

                if (rot.Y + size.Y > y + Height)
                {
                    rot.Y = y + Height - (int) size.Y;
                }
                else if (rot.Y - size.Y < y)
                {
                    rot.Y = y + (int) size.Y;
                }

                int xx = (int) (rot.X - size.X / 2);
                int yy = (int) (rot.Y - size.Y);

                batcher.Text(MapLabelFont.Regular, name, xx + 1, yy + 1, new Vector3(0, 1, 1));
                batcher.Text(MapLabelFont.Regular, name, xx, yy, new Vector3(hue, 1, 1));
            }

            if (drawHpBar)
            {
                rot.Y += DOT_SIZE + 1;
                OldHpBar(batcher, rot.X, rot.Y, hp);
            }
        }

        private static void OldHpBar(Recorder batcher, int x, int y, int hp)
        {
            const int BAR_MAX_WIDTH = 25;
            const int BAR_MAX_WIDTH_HALF = BAR_MAX_WIDTH / 2;

            const int BAR_MAX_HEIGHT = 3;
            const int BAR_MAX_HEIGHT_HALF = BAR_MAX_HEIGHT / 2;

            batcher.Fill(Color.Black, new Rectangle(x - BAR_MAX_WIDTH_HALF - 1, y - BAR_MAX_HEIGHT_HALF - 1, BAR_MAX_WIDTH + 2, BAR_MAX_HEIGHT + 2));
            batcher.Fill(Color.Red, new Rectangle(x - BAR_MAX_WIDTH_HALF, y - BAR_MAX_HEIGHT_HALF, BAR_MAX_WIDTH, BAR_MAX_HEIGHT));

            int max = 100;
            int current = hp;

            if (max > 0)
            {
                max = current * 100 / max;

                if (max > 100)
                {
                    max = 100;
                }

                if (max > 1)
                {
                    max = BAR_MAX_WIDTH * max / 100;
                }
            }

            batcher.Fill(Color.CornflowerBlue, new Rectangle(x - BAR_MAX_WIDTH_HALF, y - BAR_MAX_HEIGHT_HALF, max, BAR_MAX_HEIGHT));
        }

        private static int OldPercent(int hits, int hitsMax)
        {
            int ww = hitsMax;

            if (ww > 0)
            {
                ww = hits * 100 / ww;

                if (ww > 100)
                {
                    ww = 100;
                }
                else if (ww < 1)
                {
                    ww = 0;
                }
            }

            return ww;
        }

        [Fact]
        public void Classic_Makes_The_Same_Calls_As_Before()
        {
            string[] names = { null, "", "Al", "Aldric the Brave", new string('w', 90) };
            int[] hits = { 0, 1, 2, 50, 99, 100, 130 };
            int compared = 0;

            for (int px = Window.X - 20; px <= Window.Right + 20; px += 13)
            {
                for (int py = Window.Y - 20; py <= Window.Bottom + 20; py += 7)
                {
                    foreach (string name in names)
                    {
                        foreach (bool bar in new[] { false, true })
                        {
                            int hp = hits[compared++ % hits.Length];
                            var old = new Recorder(new List<Call>());
                            OldLabel(old, new Point(px, py), GumpX, GumpY, GumpWidth, GumpHeight, Color.Lime, name != null, name, 0x44, bar, hp);

                            List<Call> now = Draw(MapNameStyle.Classic, new Point(px, py), new MapLabel(Color.Lime, false, name, 0x44, bar, hp));

                            if (!now.SequenceEqual(old.Calls))
                            {
                                now.Should().Equal(old.Calls, $"at {px},{py}, name '{name}', bar {bar}, {hp} %");
                            }
                        }
                    }
                }
            }
        }

        [Fact]
        public void The_Percentage_Is_The_One_Drawn_Before()
        {
            foreach ((int hits, int max) in new[] { (0, 0), (5, 0), (0, 100), (1, 1000), (50, 100), (99, 100), (100, 100), (150, 100), (65535, 65535) })
            {
                WorldMapLabels.HitsPercent(hits, max).Should().Be(OldPercent(hits, max));
            }
        }

        // ------------------------------------------------------------------------------------------------ the new layouts

        [Fact]
        public void Outline_Puts_The_Name_Above_And_The_Bar_Below()
        {
            WorldMapLabels.Layout(MapNameStyle.Outline, Window, new Point(200, 150), Name, true).Should().Be(new MapLabelLayout
            (
                new Rectangle(195, 145, 11, 11),
                None,
                new Rectangle(170, 128, 60, 15), // its outline ends at 144, one free row above the marker
                new Rectangle(179, 157, 42, 6)
            ));
        }

        [Fact]
        public void Plate_Holds_The_Name_And_The_Bar_Above_The_Marker()
        {
            WorldMapLabels.Layout(MapNameStyle.Plate, Window, new Point(200, 150), Name, true).Should().Be(new MapLabelLayout
            (
                new Rectangle(195, 145, 11, 11),
                new Rectangle(165, 120, 70, 24),
                new Rectangle(170, 121, 60, 15),
                new Rectangle(179, 136, 42, 6)
            ));

            WorldMapLabels.Layout(MapNameStyle.PlateAndOutline, Window, new Point(200, 150), Name, true).Should().Be(new MapLabelLayout
            (
                new Rectangle(195, 145, 11, 11),
                new Rectangle(164, 118, 72, 26),
                new Rectangle(170, 120, 60, 15),
                new Rectangle(179, 136, 42, 6)
            ));
        }

        [Theory]
        [MemberData(nameof(NewStyles))]
        public void Only_What_Is_Shown_Gets_A_Place(int number)
        {
            var style = (MapNameStyle) number;
            var at = new Point(200, 150);

            MapLabelLayout nothing = WorldMapLabels.Layout(style, Window, at, Point.Zero, false);
            nothing.Should().Be(new MapLabelLayout(new Rectangle(195, 145, 11, 11), None, None, None));

            MapLabelLayout bar = WorldMapLabels.Layout(style, Window, at, Point.Zero, true);
            bar.Name.Should().Be(None);
            bar.Bar.Size().Should().Be(new Point(42, 6));

            MapLabelLayout name = WorldMapLabels.Layout(style, Window, at, Name, false);
            name.Bar.Should().Be(None);
            name.Name.Size().Should().Be(Name);

            foreach (MapLabelLayout layout in new[] { bar, name })
            {
                layout.Plate.IsEmpty.Should().Be(style == MapNameStyle.Outline);
            }
        }

        [Theory]
        [MemberData(nameof(NewStyles))]
        public void Stays_In_The_Window_And_Off_Its_Marker_Everywhere(int number)
        {
            var style = (MapNameStyle) number;
            int outline = style == MapNameStyle.Plate ? 0 : 1;

            // every edge and corner, and beyond them; the smallest map too
            foreach (Rectangle window in new[] { Window, new Rectangle(5, 7, 92, 92) })
            {
                foreach (Point size in new[] { Point.Zero, new Point(8, 15), new Point(60, 15), new Point(window.Width - 12, 15) })
                {
                    foreach (bool bar in new[] { false, true })
                    {
                        for (int x = window.X - 8; x <= window.Right + 8; x += 3)
                        {
                            for (int y = window.Y - 8; y <= window.Bottom + 8; y++)
                            {
                                MapLabelLayout layout = WorldMapLabels.Layout(style, window, new Point(x, y), size, bar);
                                Rectangle name = layout.Name;

                                if (!name.IsEmpty)
                                {
                                    name.Inflate(outline, outline);
                                }

                                bool good = window.Contains(layout.Marker)
                                    && Fits(layout.Plate) && Fits(name) && Fits(layout.Bar)
                                    && !name.Intersects(layout.Bar)
                                    && (layout.Plate.IsEmpty || (name.IsEmpty || layout.Plate.Contains(name)) && (layout.Bar.IsEmpty || layout.Plate.Contains(layout.Bar)));

                                good.Should().BeTrue($"{style} at {x},{y} in {window}, name {size}, bar {bar}: {layout}");

                                bool Fits(Rectangle part) => part.IsEmpty || window.Contains(part) && !part.Intersects(layout.Marker);
                            }
                        }
                    }
                }
            }
        }

        [Theory]
        [MemberData(nameof(NewStyles))]
        public void A_Name_Wider_Than_The_Map_Shows_Its_Start(int number)
        {
            var style = (MapNameStyle) number;
            MapLabelLayout layout = WorldMapLabels.Layout(style, Window, new Point(Window.Right, 150), new Point(900, 15), true);

            layout.Name.X.Should().BeInRange(Window.X, Window.X + 6);
            Window.Contains(layout.Bar).Should().BeTrue();
            Window.Contains(layout.Marker).Should().BeTrue();
        }

        [Fact]
        public void Goes_To_The_Other_Side_At_An_Edge()
        {
            MapLabelLayout top = WorldMapLabels.Layout(MapNameStyle.Outline, Window, new Point(200, Window.Y), Name, true);
            top.Bar.Y.Should().BeGreaterThan(top.Marker.Bottom);
            top.Name.Y.Should().BeGreaterThan(top.Bar.Bottom);

            MapLabelLayout bottom = WorldMapLabels.Layout(MapNameStyle.Outline, Window, new Point(200, Window.Bottom), Name, true);
            bottom.Bar.Bottom.Should().BeLessThan(bottom.Marker.Y);
            bottom.Name.Bottom.Should().BeLessThan(bottom.Bar.Y);

            MapLabelLayout plate = WorldMapLabels.Layout(MapNameStyle.Plate, Window, new Point(200, Window.Y), Name, true);
            plate.Plate.Y.Should().BeGreaterThan(plate.Marker.Bottom);
        }

        // ------------------------------------------------------------------------------------------------ what is drawn

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(50, 20)]
        [InlineData(51, 20)]
        [InlineData(100, 40)]
        [InlineData(130, 40)]
        public void Bar_Shows_The_Health(int hits, int fill)
        {
            List<Call> calls = Draw(MapNameStyle.Outline, new Point(200, 150), Label(null, hits: hits));

            var expected = new List<(Rectangle, Rectangle)> { (WorldMapLabelSheet.Black, new Rectangle(179, 157, 42, 6)) };

            if (fill > 0)
            {
                expected.Add((hits > 50 ? WorldMapLabelSheet.Green : WorldMapLabelSheet.Orange, new Rectangle(180, 158, fill, 4)));
            }

            if (fill < 40)
            {
                expected.Add((WorldMapLabelSheet.DarkRed, new Rectangle(180 + fill, 158, 40 - fill, 4)));
            }

            calls.Skip(1).Select(c => (c.Source, c.Dest)).Should().Equal(expected);
        }

        [Theory]
        [InlineData((int) MapNameStyle.Plate, 0, 5)]
        [InlineData((int) MapNameStyle.Outline, 8, 0)]
        [InlineData((int) MapNameStyle.PlateAndOutline, 8, 5)]
        public void Each_Style_Draws_Its_Own_Parts(int style, int outlines, int plates)
        {
            List<Call> calls = Draw((MapNameStyle) style, new Point(200, 150), Label());
            Call[] texts = calls.Where(c => c.What == "text").ToArray();
            Call name = texts[^2];

            texts.Should().OnlyContain(c => c.Font == MapLabelFont.Bold);
            name.Hue.Should().Be(new Vector3(0x34, 1, 1));
            texts[^1].Should().Be(name with { Hue = new Vector3(0, 0, WorldMapLabels.LIGHTEN) });
            texts[..^2].Count(c => c.Hue == new Vector3(0, 1, 1)).Should().Be(outlines);
            texts.Should().HaveCount(outlines + 2);
            texts[..^2].Select(c => (c.Dest.X - name.Dest.X, c.Dest.Y - name.Dest.Y)).Distinct()
                .Count(d => Math.Max(Math.Abs(d.Item1), Math.Abs(d.Item2)) == 1).Should().Be(outlines);

            Rectangle[] plate = calls.Where(c => c.Alpha == WorldMapLabels.PLATE_ALPHA).Select(c => c.Dest).ToArray();
            plate.Should().HaveCount(plates);

            for (int i = 0; i < plate.Length; i++)
            {
                plate.Skip(i + 1).Should().NotContain(p => p.Intersects(plate[i])); // an overlap would be darker
            }
        }

        [Theory]
        [MemberData(nameof(NewStyles))]
        public void With_Names_And_Bars_Off_Only_The_Marker_Is_Drawn(int number)
        {
            foreach (string name in new[] { null, "" })
            {
                Draw((MapNameStyle) number, new Point(200, 150), Label(name, false)).Should().ContainSingle().Which.What.Should().Be("sprite");
            }
        }

        [Fact]
        public void Measures_A_Name_Once_And_Allocates_Nothing()
        {
            var sizes = new MapNameSizes();
            var canvas = new Counter();
            MapLabel label = Label(hits: 40);

            foreach (MapNameStyle style in Enum.GetValues<MapNameStyle>())
            {
                WorldMapLabels.Draw(ref canvas, style, new Point(200, 150), Window, in label, sizes);
            }

            canvas.Measured.Should().Be(2); // the new styles once, Classic as it always did

            AllocationAssert.Zero(() =>
            {
                foreach (MapNameStyle style in (ReadOnlySpan<MapNameStyle>) [MapNameStyle.Plate, MapNameStyle.Outline, MapNameStyle.PlateAndOutline, MapNameStyle.Classic])
                {
                    var counter = new Counter();
                    WorldMapLabels.Draw(ref counter, style, new Point(200, 150), Window, in label, sizes);
                }
            });
        }

        [Fact]
        public void The_Name_Table_Starts_Over_When_Full()
        {
            var sizes = new MapNameSizes();
            var canvas = new Counter();

            for (int i = 0; i <= MapNameSizes.MAX; i++)
            {
                sizes.Get(ref canvas, "n" + i);
            }

            sizes.Get(ref canvas, "n" + MapNameSizes.MAX);
            canvas.Measured.Should().Be(MapNameSizes.MAX + 1);
            sizes.Get(ref canvas, "n0").Should().Be(new Point(15, 15));
            canvas.Measured.Should().Be(MapNameSizes.MAX + 2);
        }

        // ------------------------------------------------------------------------------------------------ the sheet

        [Fact]
        public void Sheet_Has_A_Black_Edged_Marker_For_Every_Colour()
        {
            Color[] pixels = WorldMapLabelSheet.Pixels();
            Color At(Rectangle cell, int x, int y) => pixels[(cell.Y + y) * WorldMapLabelSheet.Width + cell.X + x];

            foreach ((Color color, bool own, int inner) in new[]
            {
                (Color.Red, false, 7), (Color.Lime, false, 7), (Color.Yellow, false, 7), (Color.LimeGreen, false, 7), (Color.DarkGray, false, 7), (Color.White, true, 9)
            })
            {
                Rectangle cell = WorldMapLabelSheet.Marker(color, own);
                Enumerable.Range(0, 11).Count(x => At(cell, x, 5) == color).Should().Be(inner);
                Enumerable.Range(0, 11).Count(y => At(cell, 5, y) == color).Should().Be(inner);
                At(cell, 0, 5).Should().Be(Color.Black);
                At(cell, 5, 10).Should().Be(Color.Black);
                At(cell, 0, 0).Should().Be(default(Color));

                for (int y = 0; y < 11; y++)
                {
                    for (int x = 0; x < 11; x++)
                    {
                        if (At(cell, x, y) == color)
                        {
                            foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                            {
                                At(cell, x + dx, y + dy).A.Should().Be(255);
                            }
                        }
                    }
                }
            }

            At(WorldMapLabelSheet.Black, 0, 0).Should().Be(Color.Black);
            Color green = At(WorldMapLabelSheet.Green, 1, 1);
            green.G.Should().BeGreaterThan(green.R);
        }

        // ------------------------------------------------------------------------------------------------ the profile

        [Theory]
        [InlineData(0, "Plate")]
        [InlineData(1, "Outline")]
        [InlineData(2, "PlateAndOutline")]
        [InlineData(3, "Classic")]
        [InlineData(4, "Plate")]
        [InlineData(-1, "Plate")]
        [InlineData(int.MaxValue, "Plate")]
        public void An_Unknown_Number_Is_The_Plate(int number, string style) => WorldMapLabels.StyleOf(number).ToString().Should().Be(style);
    }

    internal static class RectangleSize
    {
        public static Point Size(this Rectangle r) => new Point(r.Width, r.Height);
    }
}
