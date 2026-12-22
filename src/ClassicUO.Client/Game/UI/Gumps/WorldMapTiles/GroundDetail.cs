// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Threading;
using ClassicUO.Assets;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Uo.Buffers;
using Uo.Pack;
using Uo.Pack.WorldMap;

namespace ClassicUO.Game.UI.Gumps.WorldMapTiles
{
    // world_map_ground_textures: what the detail levels -1, -2 and -3 of the world map show inside a cell

    /// <summary>The land textures at full size. Any thread.</summary>
    internal interface IGroundTextures
    {
        int Count { get; }

        /// <summary>(0, 0) when there is no such texture.</summary>
        Point Size(int id);

        /// <summary>Textures read in the order of this value are cheapest.</summary>
        long Place(int id);

        /// <summary>RGBA8, one row after the other.</summary>
        void Read(int id, Span<uint> pixels);

        /// <summary>Kept for the next reads.</summary>
        long HeldBytes { get; }

        /// <summary>No reads for a while: gives back what was kept for the next ones.</summary>
        void Rest();
    }

    /// <summary>
    /// The pack's land textures, read on the map's workers. The sprite table never changes after loading and
    /// <see cref="PackPages"/> takes any thread. The pages are a second reader of the same files and not
    /// <see cref="PackAssets.Tex"/>: that one's cache is small, and reading through it would push out chunks the world is
    /// about to need, which the game thread then decodes again.
    /// </summary>
    internal sealed class PackGroundTextures : IGroundTextures
    {
        private const long KeptBytes = 4 << 20;

        private readonly TexmapsLoader _textures;
        private readonly PackPages _pages;

        public PackGroundTextures(UOFileManager files)
        {
            _textures = files.Texmaps;
            _pages = new PackPages(files.Pack.PathOf("tex"), KeptBytes);
        }

        public int Count => _textures.Count;

        /// <summary>For the tests.</summary>
        internal int DecodedChunks => _pages.DecodedChunks;

        public long HeldBytes => _pages.CachedBytes;

        public Point Size(int id) => _textures.Exists(id) ? new Point(_textures.PackSpriteEntries[id].OrigW, _textures.PackSpriteEntries[id].OrigH) : Point.Zero;

        public long Place(int id)
        {
            ref readonly SpriteEntry sprite = ref _textures.PackSpriteEntries[id];

            return (long) sprite.Page << 32 | (uint) sprite.Y << 16 | sprite.X;
        }

        public void Read(int id, Span<uint> pixels) => PackSprites.DecodeColor(_pages, in _textures.PackSpriteEntries[id], pixels);

        public void Rest() => _pages.Clear();
    }

    /// <summary>
    /// Land textures averaged to 2 x 2, 4 x 4 and 8 x 8 pixels, made when a tile first needs them and kept for the process:
    /// 336 bytes per texture, and never more of them than there are textures. Any thread: a thumbnail is complete before it
    /// is put in the table and does not change after. Two workers that miss the same one both make it, and one is dropped.
    /// </summary>
    internal sealed class GroundThumbnails
    {
        private const int Pixels = 2 * 2 + 4 * 4 + 8 * 8;

        /// <summary>A texture that does not exist; one that could not be read, until <see cref="Rest"/>.</summary>
        private static readonly uint[] _none = new uint[0], _unread = new uint[0];

        private readonly IGroundTextures _textures;
        private readonly uint[][] _byId;
        private int _made, _failed;

        public GroundThumbnails(IGroundTextures textures)
        {
            _textures = textures;
            _byId = new uint[textures.Count][];
        }

        /// <summary>Thumbnails kept.</summary>
        public int Made => Volatile.Read(ref _made);

        /// <summary>The thumbnails, and what the reader keeps.</summary>
        public long HeldBytes => _byId.LongLength * IntPtr.Size + Made * (long) Pixels * sizeof(uint) + _textures.HeldBytes;

        /// <summary>The texture's <paramref name="side"/> x <paramref name="side"/> pixels (2, 4 or 8), or an empty span when
        /// it has none or <see cref="Load"/> was not asked for it.</summary>
        public ReadOnlySpan<uint> Get(int id, int side)
        {
            uint[] pixels = (uint) id < (uint) _byId.Length ? Volatile.Read(ref _byId[id]) : null;

            // the sizes one after the other, smallest first: 0, 4 and 20
            return pixels == null || pixels.Length == 0 ? default : pixels.AsSpan((side * side - 4) / 3, side * side);
        }

        /// <summary>Makes the thumbnails of a tile's textures that are missing. 0 stands for no texture.</summary>
        public void Load(ReadOnlySpan<ushort> ids)
        {
            ushort[] missing = null;
            long[] places = null;
            int count = 0;

            try
            {
                ushort last = 0;

                foreach (ushort id in ids)
                {
                    if (id == last || id == 0 || id >= _byId.Length || Volatile.Read(ref _byId[id]) != null)
                    {
                        continue;
                    }

                    last = id;
                    missing ??= BufferPool.Rent<ushort>(_byId.Length);

                    if (!missing.AsSpan(0, count).Contains(id))
                    {
                        missing[count++] = id;
                    }
                }

                if (count == 0)
                {
                    return;
                }

                places = BufferPool.Rent<long>(count);

                for (int i = 0; i < count; i++)
                {
                    places[i] = _textures.Place(missing[i]);
                }

                places.AsSpan(0, count).Sort(missing.AsSpan(0, count));

                for (int i = 0; i < count; i++)
                {
                    uint[] made = Make(missing[i]);

                    if (Interlocked.CompareExchange(ref _byId[missing[i]], made, null) == null && made.Length != 0)
                    {
                        Interlocked.Increment(ref _made);
                    }
                }
            }
            finally
            {
                BufferPool.Return(missing);
                BufferPool.Return(places);
            }
        }

        /// <summary>A map closed or changed facet: the reader gives back what it kept, and textures that could not be read get
        /// another try.</summary>
        public void Rest()
        {
            _textures.Rest();
            Volatile.Write(ref _failed, 0);

            for (int i = 0; i < _byId.Length; i++)
            {
                if (Volatile.Read(ref _byId[i]) == _unread)
                {
                    // another map's worker may have made it meanwhile
                    Interlocked.CompareExchange(ref _byId[i], null, _unread);
                }
            }
        }

        private uint[] Make(int id)
        {
            Point size = _textures.Size(id);

            if (size.X <= 0 || size.Y <= 0)
            {
                return _none;
            }

            uint[] full = null;

            try
            {
                full = BufferPool.Rent<uint>(size.X * size.Y);
                Span<uint> pixels = full.AsSpan(0, size.X * size.Y);
                _textures.Read(id, pixels);
                uint[] result = new uint[Pixels];
                GroundDetail.Average(pixels, size.X, size.Y, 2, result.AsSpan(0, 4));
                GroundDetail.Average(pixels, size.X, size.Y, 4, result.AsSpan(4, 16));
                GroundDetail.Average(pixels, size.X, size.Y, 8, result.AsSpan(20, 64));

                return result;
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref _failed, 1) == 0)
                {
                    Log.Error($"world map: land texture {id} could not be read, its ground shows the radar colour: {ex}");
                }

                return _unread;
            }
            finally
            {
                BufferPool.Return(full);
            }
        }
    }

    internal static class GroundDetail
    {
        /// <summary>The slope shade of <see cref="MapCellComposer.Shade"/> by channel value.</summary>
        private static readonly byte[] _darker = Table(80f / 100f), _lighter = Table(100f / 80f);

        /// <summary>Paints <paramref name="width"/> x <paramref name="height"/> composed cells, <paramref name="scale"/> (2, 4
        /// or 8) pixels a side each. A cell with a texture shows all of it, the right way up; one without (a static won it,
        /// or its land has none) is one colour. Both are shaded by the south-west neighbour.</summary>
        /// <param name="colors">0 where the map has no block. All three hold one more column to the west and one more row to
        /// the south, where the shade looks: cell (x, y) is at y * stride + x + 1.</param>
        /// <param name="textures">The land texture to show, or 0.</param>
        /// <param name="shaded">The other cells are on the facet's edge: they keep their colour.</param>
        public static void Paint(ReadOnlySpan<ushort> colors, ReadOnlySpan<sbyte> heights, ReadOnlySpan<ushort> textures, int stride,
            int width, int height, in Rectangle shaded, GroundThumbnails thumbnails, int scale, Span<uint> pixels, int pixelStride)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int at = y * stride + x + 1;
                    sbyte own = heights[at];
                    sbyte southWest = shaded.Contains(x, y) ? heights[at + stride - 1] : own;
                    Span<uint> to = pixels.Slice(y * scale * pixelStride + x * scale);
                    ReadOnlySpan<uint> texture = colors[at] != 0 && textures[at] != 0 ? thumbnails.Get(textures[at], scale) : default;

                    if (texture.IsEmpty)
                    {
                        uint flat = colors[at] == 0 ? 0xFF000000 : MapCellComposer.Shade(colors[at], own, southWest);

                        for (int row = 0; row < scale; row++)
                        {
                            to.Slice(row * pixelStride, scale).Fill(flat);
                        }

                        continue;
                    }

                    byte[] shade = own == southWest ? null : own < southWest ? _darker : _lighter;

                    for (int row = 0; row < scale; row++)
                    {
                        ReadOnlySpan<uint> from = texture.Slice(row * scale, scale);
                        Span<uint> line = to.Slice(row * pixelStride, scale);

                        if (shade == null)
                        {
                            from.CopyTo(line);

                            continue;
                        }

                        for (int i = 0; i < line.Length; i++)
                        {
                            uint pixel = from[i];
                            line[i] = 0xFF000000u | (uint) shade[(pixel >> 16) & 0xFF] << 16 | (uint) shade[(pixel >> 8) & 0xFF] << 8 | shade[pixel & 0xFF];
                        }
                    }
                }
            }
        }

        /// <summary>The mean colours of a picture in <paramref name="side"/> x <paramref name="side"/> boxes, opaque. A picture
        /// with fewer pixels than that repeats them.</summary>
        internal static void Average(ReadOnlySpan<uint> pixels, int width, int height, int side, Span<uint> result)
        {
            for (int by = 0; by < side; by++)
            {
                int top = by * height / side, bottom = Math.Max(top + 1, (by + 1) * height / side);

                for (int bx = 0; bx < side; bx++)
                {
                    int left = bx * width / side, right = Math.Max(left + 1, (bx + 1) * width / side);
                    uint r = 0, g = 0, b = 0;

                    for (int y = top; y < bottom; y++)
                    {
                        foreach (uint pixel in pixels.Slice(y * width + left, right - left))
                        {
                            r += pixel & 0xFF;
                            g += (pixel >> 8) & 0xFF;
                            b += (pixel >> 16) & 0xFF;
                        }
                    }

                    uint count = (uint) ((bottom - top) * (right - left)), half = count / 2;
                    result[by * side + bx] = 0xFF000000u | (b + half) / count << 16 | (g + half) / count << 8 | (r + half) / count;
                }
            }
        }

        private static byte[] Table(float factor)
        {
            byte[] table = new byte[256];

            for (int i = 0; i < table.Length; i++)
            {
                table[i] = (byte) Math.Min(255f, i * factor);
            }

            return table;
        }
    }
}
