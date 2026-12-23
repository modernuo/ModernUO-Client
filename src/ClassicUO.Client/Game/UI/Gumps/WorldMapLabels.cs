// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.UI.Gumps
{
    /// <summary>How the world map draws characters. The numbers are stored in the profile (WorldMapNameStyle).</summary>
    internal enum MapNameStyle
    {
        Plate = 0,
        Outline = 1,
        PlateAndOutline = 2,
        Classic = 3
    }

    internal enum MapLabelFont
    {
        Regular,
        Bold
    }

    /// <summary>What the labels draw with: the batcher, or a recorder in the tests. Implemented by structs, so that a draw goes
    /// through no interface call.</summary>
    internal interface IMapLabelCanvas
    {
        Vector2 Measure(MapLabelFont font, string text);
        void Fill(Color color, Rectangle dest);
        void Sprite(Rectangle source, Rectangle dest, float alpha);
        void Text(MapLabelFont font, string text, int x, int y, Vector3 hue);
    }

    /// <summary>One character on the map.</summary>
    internal readonly struct MapLabel
    {
        public MapLabel(Color color, bool own, string name, ushort hue, bool bar, int hits)
        {
            Color = color;
            Own = own;
            Name = name;
            Hue = hue;
            Bar = bar;
            Hits = hits;
        }

        public readonly Color Color;
        public readonly bool Own;
        /// <summary>Null: the name is not shown.</summary>
        public readonly string Name;
        public readonly ushort Hue;
        public readonly bool Bar;
        /// <summary>Percent.</summary>
        public readonly int Hits;
    }

    /// <summary>Where the parts of a label go; an empty rectangle is not drawn. Bar includes its border, Name excludes its outline.</summary>
    internal readonly record struct MapLabelLayout(Rectangle Marker, Rectangle Plate, Rectangle Name, Rectangle Bar);

    /// <summary>The names, health bars and markers of characters on the world map.</summary>
    internal static class WorldMapLabels
    {
        internal const int MARKER_SIZE = WorldMapLabelSheet.MARKER_SIZE;
        internal const int BAR_WIDTH = 40;
        internal const int BAR_HEIGHT = 4;
        internal const int BAR_BOX_WIDTH = BAR_WIDTH + 2;
        internal const int BAR_BOX_HEIGHT = BAR_HEIGHT + 2;
        internal const float PLATE_ALPHA = 0.65f;

        // Names are lightened by drawing them a second time in white at this opacity. A lighter hue would not do: the hue table
        // has none for every hue, and players choose the notoriety hues. The mix with white works for each of them, and takes
        // the same share of every difference between two colours, so they stay apart.
        internal const float LIGHTEN = 0.45f;

        private const int GAP = 1;
        private const int PLATE_PAD_X = 5;
        // the font's line has two empty rows at the top
        private const int PLATE_PAD_TOP = 1;
        private const int PLATE_PAD_BOTTOM = 2;

        private const int CLASSIC_DOT = 4;

        internal static MapNameStyle StyleOf(int value) =>
            value >= (int) MapNameStyle.Plate && value <= (int) MapNameStyle.Classic ? (MapNameStyle) value : MapNameStyle.Plate;

        private static bool HasOutline(MapNameStyle style) => style != MapNameStyle.Plate;

        /// <summary>Keeps a character's point on the map in the window, as it always was.</summary>
        internal static Point ClampAnchor(Point at, Rectangle window)
        {
            if (at.X < window.X)
            {
                at.X = window.X;
            }

            if (at.X > window.Right - CLASSIC_DOT)
            {
                at.X = window.Right - CLASSIC_DOT;
            }

            if (at.Y < window.Y)
            {
                at.Y = window.Y;
            }

            if (at.Y > window.Bottom - CLASSIC_DOT)
            {
                at.Y = window.Bottom - CLASSIC_DOT;
            }

            return at;
        }

        internal static int HitsPercent(int hits, int max)
        {
            if (max <= 0)
            {
                return max;
            }

            return Math.Clamp(hits * 100 / max, 0, 100);
        }

        internal static void Draw<T>(ref T canvas, MapNameStyle style, Point anchor, Rectangle window, in MapLabel label, MapNameSizes sizes)
            where T : struct, IMapLabelCanvas
        {
            if (style == MapNameStyle.Classic)
            {
                DrawClassic(ref canvas, anchor, window, in label);

                return;
            }

            Point name = string.IsNullOrEmpty(label.Name) ? Point.Zero : sizes.Get(ref canvas, label.Name);
            MapLabelLayout layout = Layout(style, window, anchor, name, label.Bar);

            canvas.Sprite(WorldMapLabelSheet.Marker(label.Color, label.Own), layout.Marker, 1f);

            if (!layout.Plate.IsEmpty)
            {
                DrawPlate(ref canvas, layout.Plate);
            }

            if (!layout.Name.IsEmpty)
            {
                DrawName(ref canvas, label.Name, layout.Name.X, layout.Name.Y, label.Hue, HasOutline(style));
            }

            if (!layout.Bar.IsEmpty)
            {
                DrawBar(ref canvas, layout.Bar, label.Hits);
            }
        }

        /// <param name="name">The measured name, or zero.</param>
        internal static MapLabelLayout Layout(MapNameStyle style, Rectangle window, Point anchor, Point name, bool bar)
        {
            Rectangle marker = Inside(window, anchor.X - MARKER_SIZE / 2, anchor.Y - MARKER_SIZE / 2, MARKER_SIZE, MARKER_SIZE);
            bool named = name.X > 0 && name.Y > 0;

            if (!named && !bar)
            {
                return new MapLabelLayout(marker, default, default, default);
            }

            int edge = HasOutline(style) ? 1 : 0;
            int nameWidth = named ? name.X + 2 * edge : 0;
            int nameHeight = named ? name.Y + 2 * edge : 0;
            int barWidth = bar ? BAR_BOX_WIDTH : 0;
            int barHeight = bar ? BAR_BOX_HEIGHT : 0;
            int center = marker.X + MARKER_SIZE / 2;

            Rectangle plate = default;
            Rectangle nameBox;
            Rectangle barBox;

            if (style == MapNameStyle.Outline)
            {
                int nameY = marker.Y - GAP - nameHeight;
                int barY = marker.Bottom + GAP;

                if (named && nameY < window.Y)
                {
                    // no room above: marker, bar, name
                    nameY = barY + (bar ? barHeight + GAP : 0);
                }
                else if (bar && barY + barHeight > window.Bottom)
                {
                    // no room below: name, bar, marker
                    barY = marker.Y - GAP - barHeight;
                    nameY = barY - GAP - nameHeight;
                }

                nameBox = Inside(window, center - nameWidth / 2, nameY, nameWidth, nameHeight);
                barBox = Inside(window, center - barWidth / 2, barY, barWidth, barHeight);
            }
            else
            {
                int width = Math.Max(nameWidth, barWidth) + 2 * PLATE_PAD_X;
                int height = PLATE_PAD_TOP + nameHeight + barHeight + PLATE_PAD_BOTTOM;
                int y = marker.Y - GAP - height;

                if (y < window.Y)
                {
                    y = marker.Bottom + GAP;
                }

                plate = Inside(window, center - width / 2, y, width, height);
                nameBox = new Rectangle(plate.X + (width - nameWidth) / 2, plate.Y + PLATE_PAD_TOP, nameWidth, nameHeight);
                // in the middle of what shows of a plate wider than the window
                barBox = new Rectangle(plate.X + (Math.Min(width, window.Width) - barWidth) / 2, nameBox.Bottom, barWidth, barHeight);
            }

            return new MapLabelLayout
            (
                marker,
                plate,
                named ? new Rectangle(nameBox.X + edge, nameBox.Y + edge, name.X, name.Y) : default,
                bar ? barBox : default
            );
        }

        /// <summary>Moved into the window. What is too large for it keeps its left and top edge there.</summary>
        private static Rectangle Inside(Rectangle window, int x, int y, int width, int height) => new Rectangle
        (
            Math.Max(window.X, Math.Min(x, window.Right - width)),
            Math.Max(window.Y, Math.Min(y, window.Bottom - height)),
            width,
            height
        );

        internal static int BarFill(int hits) => hits <= 0 ? 0 : Math.Max(1, BAR_WIDTH * Math.Min(hits, 100) / 100);

        private static void DrawPlate<T>(ref T canvas, Rectangle plate) where T : struct, IMapLabelCanvas
        {
            // rounded corners; the strips do not overlap, it is see-through
            Rectangle black = WorldMapLabelSheet.Black;
            canvas.Sprite(black, new Rectangle(plate.X + 2, plate.Y, plate.Width - 4, 1), PLATE_ALPHA);
            canvas.Sprite(black, new Rectangle(plate.X + 1, plate.Y + 1, plate.Width - 2, 1), PLATE_ALPHA);
            canvas.Sprite(black, new Rectangle(plate.X, plate.Y + 2, plate.Width, plate.Height - 4), PLATE_ALPHA);
            canvas.Sprite(black, new Rectangle(plate.X + 1, plate.Bottom - 2, plate.Width - 2, 1), PLATE_ALPHA);
            canvas.Sprite(black, new Rectangle(plate.X + 2, plate.Bottom - 1, plate.Width - 4, 1), PLATE_ALPHA);
        }

        private static void DrawName<T>(ref T canvas, string name, int x, int y, ushort hue, bool outline) where T : struct, IMapLabelCanvas
        {
            if (outline)
            {
                Vector3 black = new Vector3(0f, 1f, 1f);

                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx != 0 || dy != 0)
                        {
                            canvas.Text(MapLabelFont.Bold, name, x + dx, y + dy, black);
                        }
                    }
                }
            }

            canvas.Text(MapLabelFont.Bold, name, x, y, new Vector3(hue, 1f, 1f));
            canvas.Text(MapLabelFont.Bold, name, x, y, new Vector3(0f, 0f, LIGHTEN));
        }

        private static void DrawBar<T>(ref T canvas, Rectangle box, int hits) where T : struct, IMapLabelCanvas
        {
            int fill = BarFill(hits);
            canvas.Sprite(WorldMapLabelSheet.Black, box, 1f);

            if (fill > 0)
            {
                canvas.Sprite(hits > 50 ? WorldMapLabelSheet.Green : WorldMapLabelSheet.Orange, new Rectangle(box.X + 1, box.Y + 1, fill, BAR_HEIGHT), 1f);
            }

            if (fill < BAR_WIDTH)
            {
                canvas.Sprite(WorldMapLabelSheet.DarkRed, new Rectangle(box.X + 1 + fill, box.Y + 1, BAR_WIDTH - fill, BAR_HEIGHT), 1f);
            }
        }

        // The original look, call for call.
        private static void DrawClassic<T>(ref T canvas, Point at, Rectangle window, in MapLabel label) where T : struct, IMapLabelCanvas
        {
            canvas.Fill(label.Color, new Rectangle(at.X - CLASSIC_DOT / 2, at.Y - CLASSIC_DOT / 2, CLASSIC_DOT, CLASSIC_DOT));

            if (label.Name != null)
            {
                Vector2 size = canvas.Measure(MapLabelFont.Regular, label.Name);

                if (at.X + size.X / 2 > window.Right)
                {
                    at.X = window.Right - (int) (size.X / 2);
                }
                else if (at.X - size.X / 2 < window.X)
                {
                    at.X = window.X + (int) (size.X / 2);
                }

                // 8: the gump's border, which this limit never left out
                if (at.Y + size.Y > window.Bottom + 8)
                {
                    at.Y = window.Bottom + 8 - (int) size.Y;
                }
                else if (at.Y - size.Y < window.Y)
                {
                    at.Y = window.Y + (int) size.Y;
                }

                int x = (int) (at.X - size.X / 2);
                int y = (int) (at.Y - size.Y);

                canvas.Text(MapLabelFont.Regular, label.Name, x + 1, y + 1, new Vector3(0f, 1f, 1f));
                canvas.Text(MapLabelFont.Regular, label.Name, x, y, new Vector3(label.Hue, 1f, 1f));
            }

            if (label.Bar)
            {
                DrawClassicBar(ref canvas, at.X, at.Y + CLASSIC_DOT + 1, label.Hits);
            }
        }

        private static void DrawClassicBar<T>(ref T canvas, int x, int y, int hp) where T : struct, IMapLabelCanvas
        {
            const int WIDTH = 25;
            const int HEIGHT = 3;

            x -= WIDTH / 2;
            y -= HEIGHT / 2;

            canvas.Fill(Color.Black, new Rectangle(x - 1, y - 1, WIDTH + 2, HEIGHT + 2));
            canvas.Fill(Color.Red, new Rectangle(x, y, WIDTH, HEIGHT));

            int fill = Math.Min(hp, 100);

            if (fill > 1)
            {
                fill = WIDTH * fill / 100;
            }

            canvas.Fill(Color.CornflowerBlue, new Rectangle(x, y, fill, HEIGHT));
        }
    }

    /// <summary>The sizes of names in the bold font, measured once per name.</summary>
    internal sealed class MapNameSizes
    {
        // far more than a party and a guild; a full table starts over
        internal const int MAX = 512;

        private readonly Dictionary<string, Point> _sizes = new Dictionary<string, Point>();

        public Point Get<T>(ref T canvas, string name) where T : struct, IMapLabelCanvas
        {
            if (_sizes.TryGetValue(name, out Point size))
            {
                return size;
            }

            if (_sizes.Count >= MAX)
            {
                _sizes.Clear();
            }

            Vector2 measured = canvas.Measure(MapLabelFont.Bold, name);
            size = new Point((int) Math.Ceiling(measured.X), (int) Math.Ceiling(measured.Y));
            _sizes[name] = size;

            return size;
        }
    }
}
