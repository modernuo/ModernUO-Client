// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.UI.Gumps
{
    /// <summary>
    /// One small texture with the markers and bar colours of <see cref="WorldMapLabels"/>, made once. A marker is one sprite, and
    /// a crowd of them one batch: drawn from solid colours, each would change the texture twice.
    /// </summary>
    internal static class WorldMapLabelSheet
    {
        internal const int MARKER_SIZE = 11;
        // a marker and an empty column and row
        private const int CELL = MARKER_SIZE + 1;
        private const int SOLID = 4;

        // the colours the map gives its characters; any other one gets the first
        private static readonly Color[] _dots = { Color.Red, Color.Lime, Color.Yellow, Color.LimeGreen, Color.DarkGray };
        private static readonly Color[] _solids = { Color.Black, new Color(74, 201, 92), new Color(240, 150, 40), new Color(130, 20, 20) };

        internal static readonly int Width = (_dots.Length + 1) * CELL + _solids.Length * SOLID;
        internal const int HEIGHT = CELL;

        internal static readonly Rectangle Black = Solid(0);
        internal static readonly Rectangle Green = Solid(1);
        internal static readonly Rectangle Orange = Solid(2);
        internal static readonly Rectangle DarkRed = Solid(3);

        private static GfxTexture _texture;
        private static int _losses; // of the device, when it was made

        /// <summary>The sprite of a dot in that colour, or of the player's own diamond.</summary>
        internal static Rectangle Marker(Color color, bool own) =>
            new Rectangle((own ? _dots.Length : Math.Max(0, Array.IndexOf(_dots, color))) * CELL, 0, MARKER_SIZE, MARKER_SIZE);

        // the inside of a block of that colour
        private static Rectangle Solid(int index) => new Rectangle((_dots.Length + 1) * CELL + index * SOLID + 1, 1, SOLID - 2, SOLID - 2);

        internal static GfxTexture GetTexture(GfxDevice device)
        {
            if (_texture == null || _texture.IsDisposed || _losses != device.Losses)
            {
                _losses = device.Losses;
                _texture?.Dispose();
                _texture = device.CreateTexture(Width, HEIGHT, GfxFormat.Rgba8);
                device.Update(_texture, _texture.Bounds, MemoryMarshal.AsBytes<Color>(Pixels()));
                TextureUploads.Changed();
            }

            return _texture;
        }

        internal static Color[] Pixels()
        {
            // half widths of the rows, from the middle row out
            ReadOnlySpan<int> edge = [5, 5, 5, 4, 3, 2];
            ReadOnlySpan<int> inner = [3, 3, 2, 1];

            var pixels = new Color[Width * HEIGHT];

            for (int y = 0; y < MARKER_SIZE; y++)
            {
                for (int x = 0; x < MARKER_SIZE; x++)
                {
                    int dx = Math.Abs(x - MARKER_SIZE / 2);
                    int dy = Math.Abs(y - MARKER_SIZE / 2);

                    for (int i = 0; i < _dots.Length; i++)
                    {
                        if (dx <= edge[dy])
                        {
                            pixels[y * Width + i * CELL + x] = dy < inner.Length && dx <= inner[dy] ? _dots[i] : Color.Black;
                        }
                    }

                    if (dx + dy <= MARKER_SIZE / 2)
                    {
                        pixels[y * Width + _dots.Length * CELL + x] = dx + dy < MARKER_SIZE / 2 ? Color.White : Color.Black;
                    }
                }
            }

            for (int i = 0; i < _solids.Length; i++)
            {
                for (int y = 0; y < SOLID; y++)
                {
                    pixels.AsSpan(y * Width + (_dots.Length + 1) * CELL + i * SOLID, SOLID).Fill(_solids[i]);
                }
            }

            return pixels;
        }
    }
}
