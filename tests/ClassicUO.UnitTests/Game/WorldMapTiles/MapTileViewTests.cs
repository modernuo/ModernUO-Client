using System;
using System.Collections.Generic;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.Renderer;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.WorldMapTiles
{
    public class MapTileViewTests
    {
        // The gump's ten zooms (WorldMapGump._zooms).
        private static readonly float[] Zooms = { 0.125f, 0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f, 4f, 6f, 8f };

        // Gump sizes; the map area is 8 smaller a side.
        private static readonly Point[] Sizes = { new(400, 400), new(437, 311), new(1000, 800), new(2560, 1440) };

        private static readonly Point Britannia = new(7168, 4096);

        [Theory]
        [InlineData(0.125f, 3, 3), InlineData(0.25f, 2, 2), InlineData(0.5f, 1, 1), InlineData(0.75f, 0, 0), InlineData(1f, 0, 0)]
        [InlineData(1.5f, 0, 0), InlineData(2f, 0, -1), InlineData(4f, 0, -2), InlineData(6f, 0, -3), InlineData(8f, 0, -3)]
        public void Level_For_Zoom(float zoom, int flat, int textured)
        {
            MapTileView.LevelFor(zoom, false).Should().Be(flat);
            MapTileView.LevelFor(zoom, true).Should().Be(textured);
        }

        [Fact]
        public void No_View_Needs_More_Than_60_Tiles_At_2560x1440()
        {
            var size = new Point(2560, 1440);
            var facet = new Point(200000, 200000); // wider than any view, so only the view limits the count
            int most = 0;

            foreach (float zoom in Zooms)
            foreach (bool rotated in new[] { false, true })
            foreach (bool textures in new[] { false, true })
            {
                int level = MapTileView.LevelFor(zoom, textures);
                int step = Span(level) / 16;

                for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    MapView view = View(size, new Point(65536 + x * step, 65536 + y * step), zoom, rotated, facet);
                    most = Math.Max(most, MapTileView.Count(view, level));
                }
            }

            most.Should().BeLessThanOrEqualTo(60, "60 tiles of 512 KB are 30 MB");
        }

        [Fact]
        public void Collect_Covers_Every_Pixel_Of_The_Gump()
        {
            var keys = new MapTileKey[4096];
            var collected = new HashSet<(int, int)>();
            int missed = 0, unseen = 0, checkedPoints = 0;

            foreach (Point size in Sizes)
            foreach (float zoom in Zooms)
            foreach (bool rotated in new[] { false, true })
            foreach (bool textures in new[] { false, true })
            foreach (Point center in new[] { new Point(1495, 1629), new Point(3, 4090), new Point(7168, 0) })
            {
                MapView view = View(size, center, zoom, rotated, Britannia);
                int level = MapTileView.LevelFor(zoom, textures);
                int span = Span(level);
                int count = MapTileView.Collect(view, level, keys);

                count.Should().Be(MapTileView.Count(view, level));
                collected.Clear();
                var old = new OldDraw(view);

                for (int i = 0; i < count; i++)
                {
                    collected.Add((keys[i].X, keys[i].Y)).Should().BeTrue("a tile is collected once");
                    keys[i].Level.Should().Be((sbyte)level);
                    keys[i].Facet.Should().Be(view.Facet);
                    keys[i].Gargoyle.Should().Be(view.Gargoyle);

                    // No ring: the tile's box on screen overlaps the map area.
                    Box box = ScreenBox(old, keys[i].X * span, keys[i].Y * span, span);
                    Rectangle a = view.Area;

                    if (box.MaxX <= a.Left - 1 || box.MinX >= a.Right + 1 || box.MaxY <= a.Top - 1 || box.MinY >= a.Bottom + 1)
                    {
                        unseen++;
                    }
                }

                for (int iy = 0; iy <= 24; iy++)
                for (int ix = 0; ix <= 24; ix++)
                {
                    var point = new Vector2
                    (
                        view.Area.Left + 0.01f + ix * (view.Area.Width - 0.02f) / 24f,
                        view.Area.Top + 0.01f + iy * (view.Area.Height - 0.02f) / 24f
                    );

                    Vector2 cell = old.Cell(point);

                    if (cell.X < 0 || cell.Y < 0 || cell.X >= Britannia.X || cell.Y >= Britannia.Y)
                    {
                        continue;
                    }

                    checkedPoints++;

                    if (!collected.Contains(((int)cell.X / span, (int)cell.Y / span)))
                    {
                        missed++;
                    }
                }
            }

            checkedPoints.Should().BeGreaterThan(100_000);
            missed.Should().Be(0);
            unseen.Should().Be(0);
        }

        [Fact]
        public void Collect_Stays_Inside_The_Facet()
        {
            var keys = new MapTileKey[4096];

            foreach (Point facet in new[] { Britannia, new Point(1448, 1448), new Point(1280, 4096) })
            foreach (Point center in new[] { new Point(0, 0), new Point(facet.X - 1, 0), new Point(0, facet.Y - 1), new Point(facet.X - 1, facet.Y - 1) })
            foreach (float zoom in Zooms)
            foreach (bool rotated in new[] { false, true })
            {
                MapView view = View(new Point(1000, 800), center, zoom, rotated, facet);
                int level = MapTileView.LevelFor(zoom, true);
                int span = Span(level);
                int count = MapTileView.Collect(view, level, keys);
                bool hasCentre = false;

                for (int i = 0; i < count; i++)
                {
                    MapTileKey key = keys[i];
                    (key.X >= 0 && key.Y >= 0 && key.X * span < facet.X && key.Y * span < facet.Y).Should().BeTrue($"{key} lies in {facet}");
                    hasCentre |= key.X == center.X / span && key.Y == center.Y / span;
                }

                // Includes the partial tiles at the right and bottom edges.
                hasCentre.Should().BeTrue($"the tile under {center} of {facet} at zoom {zoom}");
            }
        }

        [Fact]
        public void Collect_Is_Empty_When_The_Facet_Is_Out_Of_View()
        {
            MapView view = View(new Point(400, 400), new Point(-3000, -3000), 1f, true, Britannia);

            MapTileView.Collect(view, 0, new MapTileKey[8]).Should().Be(0);
            MapTileView.Count(view, 0).Should().Be(0);
        }

        [Theory, InlineData(false), InlineData(true)]
        public void Nearest_Tiles_Come_First_And_Win_A_Short_Span(bool rotated)
        {
            MapView view = View(new Point(1000, 800), new Point(1495, 1629), 2f, rotated, Britannia);
            var all = new MapTileKey[4096];
            int count = MapTileView.Collect(view, -3, all);
            count.Should().BeGreaterThan(20);

            (all[0].X, all[0].Y).Should().Be(((short)(1495 / 64), (short)(1629 / 64)));

            float previous = 0;

            for (int i = 0; i < count; i++)
            {
                float distance = Vector2.DistanceSquared(new Vector2((all[i].X + 0.5f) * 64, (all[i].Y + 0.5f) * 64), new Vector2(1495, 1629));
                // The odd source rectangle moves the centre by up to half a cell.
                MathF.Sqrt(distance).Should().BeGreaterThanOrEqualTo(previous - 1.5f);
                previous = MathF.Sqrt(distance);
            }

            var few = new MapTileKey[12];
            MapTileView.Collect(view, -3, few.AsSpan(0, 10)).Should().Be(10);
            few.AsSpan(0, 10).ToArray().Should().Equal(all.AsSpan(0, 10).ToArray());
            few[10].Should().Be(default(MapTileKey), "nothing is written past the span");
            MapTileView.Collect(view, -3, Span<MapTileKey>.Empty).Should().Be(0);
        }

        [Fact]
        public void Tile_Corners_Match_The_Old_Map_Position()
        {
            float worst = 0;

            foreach (Point size in Sizes)
            foreach (float zoom in Zooms)
            foreach (bool rotated in new[] { false, true })
            foreach (Point center in new[] { new Point(1495, 1629), new Point(10, 4000) })
            {
                MapView view = View(size, center, zoom, rotated, Britannia);
                var old = new OldDraw(view);

                foreach (int level in new[] { MapTileView.LevelFor(zoom, false), MapTileView.LevelFor(zoom, true) })
                {
                    int span = Span(level);

                    for (int dy = -1; dy <= 2; dy++)
                    for (int dx = -1; dx <= 2; dx++)
                    {
                        int x = center.X / span + dx, y = center.Y / span + dy;
                        Vector2 expected = old.Screen(new Vector2(x * span, y * span));
                        worst = Math.Max(worst, Vector2.Distance(MapTileView.Corner(view, level, x, y), expected));
                    }
                }
            }

            worst.Should().BeLessThan(0.5f);
        }

        // What the gump draws: the batcher's quad from Place. Neighbours must have the same corners, bit for bit.
        [Fact]
        public void Placed_Quads_Match_The_Corners_And_Neighbours_Share_Theirs()
        {
            float worst = 0;
            int apart = 0;

            foreach (Point size in Sizes)
            foreach (float zoom in Zooms)
            foreach (bool rotated in new[] { false, true })
            foreach (Point center in new[] { new Point(1495, 1629), new Point(10, 4000), new Point(7001, 77) })
            {
                MapView view = View(size, center, zoom, rotated, Britannia);

                for (int level = -3; level <= 3; level++)
                {
                    int span = Span(level);

                    for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int x = center.X / span + dx, y = center.Y / span + dy;
                        Vector3[] tile = Quad(view, level, x, y), right = Quad(view, level, x + 1, y), below = Quad(view, level, x, y + 1);

                        apart += tile[1] == right[0] && tile[3] == right[2] && tile[2] == below[0] && tile[3] == below[1] ? 0 : 1;
                        worst = Math.Max(worst, Vector2.Distance(new Vector2(tile[0].X, tile[0].Y), MapTileView.Corner(view, level, x, y)));
                        worst = Math.Max(worst, Vector2.Distance(new Vector2(tile[3].X, tile[3].Y), MapTileView.Corner(view, level, x + 1, y + 1)));
                    }
                }
            }

            apart.Should().Be(0);
            worst.Should().BeLessThan(0.02f);
        }

        // UltimaBatcher2D.Draw(texture, position, null, color, rotation, origin, scale, ...) on a 512 x 512 texture.
        private static Vector3[] Quad(in MapView view, int level, int x, int y)
        {
            MapTileView.Place(view, level, x, y, out Vector2 pivot, out Vector2 origin, out float scale);
            float rotation = view.Rotated ? MathHelper.ToRadians(45) : 0f;
            UltimaBatcher2D.PositionNormalTextureColor4 quad = default;
            UltimaBatcher2D.BuildQuad
            (
                ref quad, 0, 0, 1, 1, pivot.X, pivot.Y, scale * 512, scale * 512, Vector3.Zero,
                origin.X / 1f / 512f, origin.Y / 1f / 512f, (float)Math.Sin(rotation), (float)Math.Cos(rotation), 0, 0
            );

            return new[] { quad.Position0, quad.Position1, quad.Position2, quad.Position3 };
        }

        private static int Span(int level) => level < 0 ? 512 >> -level : 512 << level;

        private static MapView View(Point gump, Point center, float zoom, bool rotated, Point facet) =>
            new(1, true, facet, center, new Rectangle(37 + 4, 53 + 4, gump.X - 8, gump.Y - 8), zoom, rotated);

        private readonly record struct Box(float MinX, float MinY, float MaxX, float MaxY);

        private static Box ScreenBox(in OldDraw old, int cellX, int cellY, int span)
        {
            Vector2 a = old.Screen(new Vector2(cellX, cellY)), b = old.Screen(new Vector2(cellX + span, cellY));
            Vector2 c = old.Screen(new Vector2(cellX, cellY + span)), d = old.Screen(new Vector2(cellX + span, cellY + span));
            Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d)), max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));

            return new Box(min.X, min.Y, max.X, max.Y);
        }

        /// <summary>WorldMapGump's one-texture draw: its rectangles, then the batcher's own quad.</summary>
        private readonly struct OldDraw
        {
            private readonly Vector2 _topLeft, _right, _down;
            private readonly Point _source;
            private readonly int _sourceSize;

            public OldDraw(in MapView view)
            {
                int gWidth = view.Area.Width, gHeight = view.Area.Height;
                int size = (int)Math.Max(gWidth * 1.75f, gHeight * 1.75f);
                int sizeZoom = (int)(size / view.Zoom);
                float rotation = view.Rotated ? MathHelper.ToRadians(45) : 0;
                UltimaBatcher2D.PositionNormalTextureColor4 quad = default;

                // The origin is half the source rectangle, which the batcher normalizes to 0.5.
                UltimaBatcher2D.BuildQuad
                (
                    ref quad, 0, 0, 1, 1,
                    view.Area.X + (gWidth >> 1), view.Area.Y + (gHeight >> 1), size, size,
                    Vector3.Zero, 0.5f, 0.5f, (float)Math.Sin(rotation), (float)Math.Cos(rotation), 0, 0
                );

                _topLeft = new Vector2(quad.Position0.X, quad.Position0.Y);
                _right = new Vector2(quad.Position1.X, quad.Position1.Y) - _topLeft;
                _down = new Vector2(quad.Position2.X, quad.Position2.Y) - _topLeft;
                _source = new Point(view.Center.X + 1 - (sizeZoom >> 1), view.Center.Y + 1 - (sizeZoom >> 1));
                _sourceSize = sizeZoom;
            }

            // The texture has one cell of padding: cell c is texel c + 1.
            public Vector2 Screen(Vector2 cell) =>
                _topLeft + _right * ((cell.X + 1 - _source.X) / _sourceSize) + _down * ((cell.Y + 1 - _source.Y) / _sourceSize);

            public Vector2 Cell(Vector2 screen)
            {
                Vector2 d = screen - _topLeft;
                float u = Vector2.Dot(d, _right) / _right.LengthSquared();
                float v = Vector2.Dot(d, _down) / _down.LengthSquared();

                return new Vector2(u * _sourceSize + _source.X - 1, v * _sourceSize + _source.Y - 1);
            }
        }
    }
}
