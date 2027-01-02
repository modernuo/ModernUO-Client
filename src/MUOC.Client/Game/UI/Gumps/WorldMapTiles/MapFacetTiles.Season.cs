using System;
using MUOC.Assets;
using MUOC.Game.Managers;
using Uo.Pack;

namespace MUOC.Game.UI.Gumps.WorldMapTiles
{
    // The land as the season shows it (SeasonMapLook). Snow depends on the eight tiles around one, which for a region's
    // outermost cells are in other regions: of each region read, the land ids along its four sides are kept (4 KB).
    internal sealed partial class MapFacetTiles
    {
        // the parts of a rim, Cells long each: its north row, south row, west column and east column
        private const int South = Cells, West = 2 * Cells, East = 3 * Cells, RimSize = 4 * Cells;

        /// <summary>What a block's land shows; nothing when <paramref name="shown"/> is empty.</summary>
        private void ShowLand(MapLoader.RegionData region, int rx, int ry, int bx, int by, in MapBlockData block, Span<ushort> shown)
        {
            if (shown.IsEmpty)
            {
                return;
            }

            if (!_look.NeedsNeighbours)
            {
                _look.Land(block.Land, shown);

                return;
            }

            Span<ushort> near = stackalloc ushort[SeasonMapLook.NearStride * SeasonMapLook.NearStride];
            SeasonMapLook.CopyNear(block.Land, 0, 0, near);

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = bx + dx, y = by + dy;

                    if (dx == 0 && dy == 0)
                    {
                        continue;
                    }

                    if ((uint) x < PackConst.RegionBlocks && (uint) y < PackConst.RegionBlocks)
                    {
                        bool there = region.TryGetBlock(x, y, out MapBlockData beside);
                        SeasonMapLook.CopyNear(there ? beside.Land : default, dx, dy, near);
                    }
                    else
                    {
                        CopyFromRim(rx, ry, x, y, dx, dy, near);
                    }
                }
            }

            _look.Land(near, rx * Cells + bx * BlockSize, ry * Cells + by * BlockSize, shown);
        }

        /// <summary>The cells beside a block that are in another region.</summary>
        private void CopyFromRim(int rx, int ry, int x, int y, int dx, int dy, Span<ushort> near)
        {
            int toX = x < 0 ? -1 : x >= PackConst.RegionBlocks ? 1 : 0, toY = y < 0 ? -1 : y >= PackConst.RegionBlocks ? 1 : 0;
            ushort[] rim = Rim(rx + toX, ry + toY);
            int firstX = dx < 0 ? 7 : 0, lastX = dx > 0 ? 0 : 7, firstY = dy < 0 ? 7 : 0, lastY = dy > 0 ? 0 : 7;

            for (int cy = firstY; cy <= lastY; cy++)
            {
                for (int cx = firstX; cx <= lastX; cx++)
                {
                    // the cell in that region: on its south or north row, else on its east or west column
                    int atX = x * BlockSize + cx - toX * Cells, atY = y * BlockSize + cy - toY * Cells;
                    int at = toY < 0 ? South + atX : toY > 0 ? atX : toX < 0 ? East + atY : West + atY;
                    near[(dy * 8 + cy + 1) * SeasonMapLook.NearStride + dx * 8 + cx + 1] = rim?[at] ?? SeasonalLand.OUTSIDE_MAP;
                }
            }
        }

        /// <summary>Null outside the facet.</summary>
        private ushort[] Rim(int rx, int ry)
        {
            if ((uint) rx >= (uint) _across || (uint) ry >= (uint) _down)
            {
                return null;
            }

            int index = ry * _across + rx;

            lock (_sync)
            {
                if (_rims[index] != null)
                {
                    return _rims[index];
                }
            }

            Edges(rx, ry); // reads the region and keeps both; a region that cannot be read has no rim

            lock (_sync)
            {
                return _rims[index];
            }
        }

        /// <summary>Keeps the rim of a region that was just read; null: outside everywhere, as it has no land.</summary>
        private void KeepRim(int rx, int ry, MapLoader.RegionData region)
        {
            if (_rims == null)
            {
                return;
            }

            int index = ry * _across + rx;

            lock (_sync)
            {
                if (_rims[index] != null)
                {
                    return;
                }
            }

            ushort[] rim = new ushort[RimSize];
            Array.Fill(rim, SeasonalLand.OUTSIDE_MAP);

            for (int i = 0; region != null && i < PackConst.RegionBlocks; i++)
            {
                const int last = PackConst.RegionBlocks - 1;
                int at = i * BlockSize;

                if (region.TryGetBlock(i, 0, out MapBlockData block))
                {
                    for (int c = 0; c < BlockSize; c++) rim[at + c] = block.Land[c].TileId;
                }

                if (region.TryGetBlock(i, last, out block))
                {
                    for (int c = 0; c < BlockSize; c++) rim[South + at + c] = block.Land[7 * BlockSize + c].TileId;
                }

                if (region.TryGetBlock(0, i, out block))
                {
                    for (int c = 0; c < BlockSize; c++) rim[West + at + c] = block.Land[c * BlockSize].TileId;
                }

                if (region.TryGetBlock(last, i, out block))
                {
                    for (int c = 0; c < BlockSize; c++) rim[East + at + c] = block.Land[c * BlockSize + 7].TileId;
                }
            }

            lock (_sync)
            {
                _rims[index] ??= rim;
            }
        }
    }
}
