// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.UI.Gumps.WorldMapTiles
{
    /// <summary>One 512 x 512 world map tile. A level L of 0 to 3 has 1 &lt;&lt; L cells per pixel. The detail levels -1,
    /// -2 and -3 have 2, 4 and 8 pixels per cell, so their tiles cover 256, 128 and 64 cells a side. X and Y count tiles
    /// from the facet's top-left cell.</summary>
    internal readonly record struct MapTileKey(int Facet, sbyte Level, short X, short Y, bool Gargoyle);

    /// <summary>What the world map shows: the facet and its size in cells, the cell at the centre, the rectangle of the
    /// screen the map fills (inside the gump's frame), the zoom in pixels per cell and whether it is turned 45
    /// degrees.</summary>
    internal readonly record struct MapView(int Facet, bool Gargoyle, Point FacetSize, Point Center, Rectangle Area, float Zoom, bool Rotated);

    /// <summary>Which tiles of a <see cref="MapView"/> are on screen, and where. It places cells exactly where the
    /// one-texture draw in WorldMapGump.DrawDeferred does, integer rounding included, because the markers are placed for
    /// that picture.</summary>
    internal static class MapTileView
    {
        private const int TilePixels = 512;

        /// <summary>Screen pixels added around the map so that float rounding cannot drop a tile at its edge.</summary>
        private const float Slack = 0.5f;

        private static readonly float _sin = (float) Math.Sin(MathHelper.ToRadians(45));
        private static readonly float _cos = (float) Math.Cos(MathHelper.ToRadians(45));

        /// <summary>The level to draw at <paramref name="zoom"/> pixels per cell. With ground textures, a zoom of 2 or more
        /// takes the detail level with at least that many pixels per cell, and no finer: finer tiles would be too many to
        /// keep.</summary>
        public static int LevelFor(float zoom, bool groundTextures)
        {
            if (zoom <= 0.125f)
            {
                return 3;
            }

            if (zoom <= 0.25f)
            {
                return 2;
            }

            if (zoom <= 0.5f)
            {
                return 1;
            }

            if (zoom < 2f || !groundTextures)
            {
                return 0;
            }

            if (zoom <= 2f)
            {
                return -1;
            }

            return zoom <= 4f ? -2 : -3;
        }

        /// <summary>Writes the tiles on screen into <paramref name="result"/>, nearest the centre first, and returns how
        /// many it wrote. A span that is too small gets the nearest ones; <see cref="Count"/> gives the size that holds
        /// them all. <paramref name="ring"/> adds the tiles within that many tile widths around the screen.</summary>
        public static int Collect(in MapView view, int level, Span<MapTileKey> result, int ring = 0) => Walk(view, level, ring, result, out _);

        /// <summary>How many tiles are on screen, or within <paramref name="ring"/> tile widths of it.</summary>
        public static int Count(in MapView view, int level, int ring = 0)
        {
            Walk(view, level, ring, Span<MapTileKey>.Empty, out int visible);

            return visible;
        }

        /// <summary>The screen position of the top-left corner of tile (x, y); (x + 1, y + 1) gives its bottom-right one.
        /// It is the full tile's corner also where the facet ends inside the tile. For the tests, which hold
        /// <see cref="Place"/> to it.</summary>
        public static Vector2 Corner(in MapView view, int level, int x, int y)
        {
            Projection projection = new Projection(view);
            int span = Span(level);

            return projection.ToScreen(x * span, y * span);
        }

        /// <summary>The same place as <see cref="Corner"/>, as the batcher's rotated draw takes it: the tile's pixel
        /// <paramref name="origin"/> lies at <paramref name="pivot"/>, and the tile is scaled and turned about it. Pivot,
        /// scale and turn are the same for all tiles of a level, and origins are whole fractions that floats hold exactly, so
        /// neighbours compute their shared corners from equal numbers and meet without a gap or an overlap.</summary>
        public static void Place(in MapView view, int level, int x, int y, out Vector2 pivot, out Vector2 origin, out float scale)
        {
            Projection projection = new Projection(view);
            int span = Span(level);
            float cellsPerPixel = span / (float) TilePixels;

            pivot = projection.Pivot;
            origin = new Vector2((projection.Middle.X - x * span) / cellsPerPixel, (projection.Middle.Y - y * span) / cellsPerPixel);
            scale = projection.Scale * cellsPerPixel;
        }

        /// <summary>Cells a tile covers a side.</summary>
        private static int Span(int level) => level < 0 ? TilePixels >> -level : TilePixels << level;

        private static int Walk(in MapView view, int level, int ring, Span<MapTileKey> result, out int visible)
        {
            visible = 0;

            Projection projection = new Projection(view);
            int span = Span(level);

            float margin = Slack + ring * span * projection.Scale;
            float left = view.Area.Left - margin;
            float top = view.Area.Top - margin;
            float right = view.Area.Right + margin;
            float bottom = view.Area.Bottom + margin;

            // The tiles under the box, in cells, around the map's rectangle.
            Vector2 a = projection.ToCell(left, top);
            Vector2 b = projection.ToCell(right, top);
            Vector2 c = projection.ToCell(left, bottom);
            Vector2 d = projection.ToCell(right, bottom);
            Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
            Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));

            int firstX = Math.Max(0, (int) MathF.Floor(min.X / span));
            int firstY = Math.Max(0, (int) MathF.Floor(min.Y / span));
            int lastX = Math.Min((view.FacetSize.X - 1) / span, (int) MathF.Floor(max.X / span));
            int lastY = Math.Min((view.FacetSize.Y - 1) / span, (int) MathF.Floor(max.Y / span));

            int count = 0;

            for (int y = firstY; y <= lastY; y++)
            {
                for (int x = firstX; x <= lastX; x++)
                {
                    // Turned, the box holds tiles off its corners: test the tile's box on screen too.
                    a = projection.ToScreen(x * span, y * span);
                    b = projection.ToScreen((x + 1) * span, y * span);
                    c = projection.ToScreen(x * span, (y + 1) * span);
                    d = projection.ToScreen((x + 1) * span, (y + 1) * span);
                    min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
                    max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));

                    if (max.X <= left || min.X >= right || max.Y <= top || min.Y >= bottom)
                    {
                        continue;
                    }

                    visible++;

                    float distance = DistanceSquared(projection.Middle, x, y, span);

                    // Where this tile goes among the ones kept so far, which are in order.
                    int low = 0;
                    int high = count;

                    while (low < high)
                    {
                        int half = (low + high) >> 1;

                        if (DistanceSquared(projection.Middle, result[half].X, result[half].Y, span) <= distance)
                        {
                            low = half + 1;
                        }
                        else
                        {
                            high = half;
                        }
                    }

                    if (low == result.Length)
                    {
                        continue;
                    }

                    if (count < result.Length)
                    {
                        count++;
                    }

                    result.Slice(low, count - low - 1).CopyTo(result.Slice(low + 1));
                    result[low] = new MapTileKey(view.Facet, (sbyte) level, (short) x, (short) y, view.Gargoyle);
                }
            }

            return count;
        }

        private static float DistanceSquared(Vector2 middle, int x, int y, int span) =>
            Vector2.DistanceSquared(new Vector2((x + 0.5f) * span, (y + 0.5f) * span), middle);

        /// <summary>The one-texture draw as a transform. It draws a source square of (int) (size / zoom) cells into a
        /// square of size pixels, turned about the middle of the map's rectangle, so the scale is not quite the zoom, and
        /// an odd source square puts the centre cell half a cell off the middle.</summary>
        private readonly struct Projection
        {
            public readonly Vector2 Pivot;
            public readonly float Scale;
            private readonly float _sine, _cosine;

            /// <summary>The cell at the middle of the map's rectangle.</summary>
            public readonly Vector2 Middle;

            public Projection(in MapView view)
            {
                int width = view.Area.Width;
                int height = view.Area.Height;
                int size = (int) Math.Max(width * 1.75f, height * 1.75f);
                int cells = (int) (size / view.Zoom);
                float shift = cells * 0.5f - (cells >> 1);

                Pivot = new Vector2(view.Area.X + (width >> 1), view.Area.Y + (height >> 1));
                Scale = size / (float) cells;
                _sine = view.Rotated ? _sin : 0f;
                _cosine = view.Rotated ? _cos : 1f;
                Middle = new Vector2(view.Center.X + shift, view.Center.Y + shift);
            }

            public Vector2 ToScreen(int cellX, int cellY)
            {
                float x = (cellX - Middle.X) * Scale;
                float y = (cellY - Middle.Y) * Scale;

                return new Vector2(Pivot.X + _cosine * x - _sine * y, Pivot.Y + _sine * x + _cosine * y);
            }

            public Vector2 ToCell(float screenX, float screenY)
            {
                float x = screenX - Pivot.X;
                float y = screenY - Pivot.Y;

                return new Vector2(Middle.X + (_cosine * x + _sine * y) / Scale, Middle.Y + (_cosine * y - _sine * x) / Scale);
            }
        }
    }
}
