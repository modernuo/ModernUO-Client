using System;
using System.Linq;
using System.Runtime.InteropServices;
using MUOC.Assets;
using Microsoft.Xna.Framework;
using Uo.Buffers;
using Uo.Pack;
using Uo.Pack.WorldMap;

namespace MUOC.Game.UI.Gumps.WorldMapTiles
{
    /// <summary>What the detail levels need beside the map: the texture id of each land tile (0: none) and the
    /// thumbnails.</summary>
    internal sealed record MapGround(ushort[] TextureOfLand, GroundThumbnails Thumbnails)
    {
        public static MapGround Of(UOFileManager files, GroundThumbnails thumbnails) =>
            new MapGround(files.TileData.LandData.Select(static t => t.TexID).ToArray(), thumbnails);
    }

    // The levels -1, -2 and -3: 256, 128 or 64 cells a side, all in one region, with the land's textures (GroundDetail).
    internal sealed partial class MapFacetTiles
    {
        private readonly MapGround _ground;

        private MapTileStep BuildDetail(in MapTileKey key, Span<uint> pixels)
        {
            if (_ground == null)
            {
                throw new NotSupportedException($"world map level {key.Level} without ground textures");
            }

            int scale = 1 << -key.Level, side = MapTileStore.TilePixels / scale, stride = side + 1, plane = stride * stride;
            int left = key.X * side, top = key.Y * side;
            int width = Math.Clamp(_size.X - left, 0, side), height = Math.Clamp(_size.Y - top, 0, side);
            byte[] bytes = null;
            uint[] words = null; // as in Compose

            try
            {
                bytes = BufferPool.Rent<byte>(2 * plane);
                words = BufferPool.Rent<uint>(plane + 1);
                Span<sbyte> heights = MemoryMarshal.Cast<byte, sbyte>(bytes.AsSpan(0, plane));
                Span<bool> staticWon = MemoryMarshal.Cast<byte, bool>(bytes.AsSpan(plane, plane));
                Span<ushort> colors = MemoryMarshal.Cast<uint, ushort>(words).Slice(0, plane);
                Span<ushort> textures = MemoryMarshal.Cast<uint, ushort>(words).Slice(plane, plane);
                heights.Clear();
                colors.Clear();
                textures.Clear();
                ComposeDetail(left, top, side, colors, heights, staticWon, textures);
                _ground.Thumbnails.Load(textures);

                if (width < side || height < side)
                {
                    pixels.Clear();
                }

                // as in ClassicUO's image: the facet's outermost cells are not shaded
                Rectangle shaded = new Rectangle(1 - left, 1 - top, _size.X - 2, _size.Y - 2);
                GroundDetail.Paint(colors, heights, textures, stride, width, height, shaded, _ground.Thumbnails, scale, pixels, MapTileStore.TilePixels);
            }
            finally
            {
                BufferPool.Return(bytes);
                BufferPool.Return(words);
            }

            return MapTileStep.Finished;
        }

        /// <summary>Composes the tile's blocks into planes laid out as <see cref="PlaneStride"/>'s, and the heights west and
        /// south of them.</summary>
        private void ComposeDetail(int left, int top, int side, Span<ushort> colors, Span<sbyte> heights, Span<bool> staticWon, Span<ushort> textures)
        {
            int rx = left / Cells, ry = top / Cells, stride = side + 1, blocks = side / BlockSize;
            int firstX = left % Cells / BlockSize, firstY = top % Cells / BlockSize;
            MapLoader.RegionData region = null;
            Span<ushort> shownLand = stackalloc ushort[_look == null ? 0 : BlockSize * BlockSize];

            try
            {
                region = _regions.Read(_facet, rx, ry);
                KeepRim(rx, ry, region);

                for (int by = 0; region != null && by < blocks; by++)
                {
                    for (int bx = 0; bx < blocks; bx++)
                    {
                        if (region.TryGetBlock(firstX + bx, firstY + by, out MapBlockData block))
                        {
                            int at = by * BlockSize * stride + bx * BlockSize + 1;
                            ShowLand(region, rx, ry, firstX + bx, firstY + by, block, shownLand);
                            MapCellComposer.ComposeBlock(block.Land, block.Statics, _palette, _gargoyle, colors.Slice(at),
                                heights.Slice(at), stride, staticWon.Slice(at), shownLand, _look, left + bx * BlockSize, top + by * BlockSize);
                            AddTextures(block.Land, shownLand, staticWon.Slice(at), textures.Slice(at), stride);
                        }
                    }
                }

                Span<sbyte> neighbour = stackalloc sbyte[BlockSize * BlockSize];

                for (int by = 0; by <= blocks; by++)
                {
                    NeighbourHeights(region, rx, ry, firstX - 1, firstY + by, neighbour);

                    // of the block south-west of the tile only the first row
                    for (int y = 0; y < (by < blocks ? BlockSize : 1); y++)
                    {
                        heights[(by * BlockSize + y) * stride] = neighbour[y * BlockSize + BlockSize - 1];
                    }
                }

                for (int bx = 0; bx < blocks; bx++)
                {
                    NeighbourHeights(region, rx, ry, firstX + bx, firstY + blocks, neighbour);
                    neighbour.Slice(0, BlockSize).CopyTo(heights.Slice(side * stride + 1 + bx * BlockSize));
                }
            }
            catch (Exception ex)
            {
                heights.Clear();
                colors.Clear();
                textures.Clear();
                NoteFailed(rx, ry, ex);
            }
            finally
            {
                _regions.Release(region);
            }
        }

        private void AddTextures(ReadOnlySpan<LandCell> land, ReadOnlySpan<ushort> shownLand, ReadOnlySpan<bool> staticWon, Span<ushort> textures, int stride)
        {
            for (int y = 0; y < BlockSize; y++)
            {
                for (int x = 0; x < BlockSize; x++)
                {
                    int id = shownLand.IsEmpty ? land[y * BlockSize + x].TileId : shownLand[y * BlockSize + x];

                    // land that is never drawn has a texture too, with text on it
                    if (!staticWon[y * stride + x] && id < _ground.TextureOfLand.Length
                        && (id >= _palette.LandFlags.Length || TileDraw.Land((TilePackFlags) _palette.LandFlags[id])))
                    {
                        textures[y * stride + x] = _ground.TextureOfLand[id];
                    }
                }
            }
        }

        /// <summary>The heights of a block beside the tile, which may be in the region to the west, to the south or both; then
        /// only the cells at this region's edge are filled in. 0 where the map has none.</summary>
        private void NeighbourHeights(MapLoader.RegionData region, int rx, int ry, int bx, int by, Span<sbyte> heights)
        {
            bool west = bx < 0, south = by >= PackConst.RegionBlocks;
            heights.Clear();

            if (!west && !south)
            {
                if (region != null && region.TryGetBlock(bx, by, out MapBlockData block))
                {
                    Span<ushort> colors = stackalloc ushort[BlockSize * BlockSize];
                    Span<bool> staticWon = stackalloc bool[BlockSize * BlockSize];
                    MapCellComposer.ComposeBlock(block.Land, block.Statics, _palette, _gargoyle, colors, heights, BlockSize, staticWon,
                        default, _look, rx * Cells + bx * BlockSize, ry * Cells + by * BlockSize);
                }

                return;
            }

            if (west && rx == 0 || south && ry + 1 >= _down)
            {
                return; // past the facet's edge; no cell there is shaded
            }

            ReadOnlySpan<sbyte> edges = Edges(west ? rx - 1 : rx, south ? ry + 1 : ry);

            if (!south)
            {
                for (int y = 0; y < BlockSize; y++)
                {
                    heights[y * BlockSize + BlockSize - 1] = edges[by * BlockSize + y];
                }
            }
            else if (west)
            {
                heights[BlockSize - 1] = edges[0];
            }
            else
            {
                edges.Slice(Cells + bx * BlockSize, BlockSize).CopyTo(heights);
            }
        }
    }
}
