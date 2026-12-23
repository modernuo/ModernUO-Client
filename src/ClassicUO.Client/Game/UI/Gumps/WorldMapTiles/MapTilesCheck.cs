// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
// world_map_tiles: CUO_WORLD_MAP_TILES_CHECK=1 also builds the old whole-facet image (WorldMapGump.BuildMapPixels, straight
// from the pack, not from the PNG cache) and compares every 1:1 tile with it as the tile is built, before the rounding to 16
// bits. The one intended difference is counted apart (nodraw): on land that is never drawn a drawable static wins whatever its
// height, which can also change the shade of the cell north-east of it. Other differences are logged and counted as
// mismatches. Detail tiles (world_map_ground_textures) are not compared: the old image has nothing like them; the 1:1 tiles
// under them are. The first tile of a facet waits for the old image (a second or more; about 150 MB while the checker runs). A summary with the
// switch state goes out at most every 5 s, when there is something new.
using System;
using System.Diagnostics;
using ClassicUO.Assets;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.Game.UI.Gumps.WorldMapTiles
{
    internal static class MapTilesCheck
    {
        private static readonly bool _on = Environment.GetEnvironmentVariable("CUO_WORLD_MAP_TILES_CHECK") == "1";

        private const int MaxLogs = 50;

        /// <summary>The old image of a facet for one race, and the cells where a drawable static stands on land that is never
        /// drawn (heights array reused).</summary>
        internal sealed class OldImage
        {
            public int Facet, Width, Height;
            public bool Gargoyle;
            public uint[] Pixels;
            public sbyte[] StaticOnHiddenLand;

            public int At(int x, int y) => (y + 1) * (Width + 2) + x + 1;
        }

        private static readonly object _sync = new object();
        private static OldImage _old;
        private static long _tiles, _cells, _noDraw, _mismatches, _logs, _reported = -1, _lastSummary;

        [Conditional("CUO_DEVTOOLS")]
        public static void Tile(in MapTileKey key, ReadOnlySpan<uint> pixels)
        {
            if (!_on)
            {
                return;
            }

            lock (_sync)
            {
                if (_old == null || _old.Facet != key.Facet || _old.Gargoyle != key.Gargoyle)
                {
                    _old = null; // the next one is as large
                    _old = Build(Client.Game.UO.FileManager, key.Facet, key.Gargoyle);
                }

                Compare(key, pixels, _old, out int cells, out int noDraw, out int mismatches);
                _tiles++;
                _cells += cells;
                _noDraw += noDraw;
                _mismatches += mismatches;
            }
        }

        /// <summary>The world map's Update.</summary>
        [Conditional("CUO_DEVTOOLS")]
        public static void Summary(bool on)
        {
            if (!_on || Stopwatch.GetElapsedTime(_lastSummary).TotalSeconds < 5 || !System.Threading.Monitor.TryEnter(_sync))
            {
                return; // a worker is comparing: the next Update reports
            }

            try
            {
                if (_reported != _tiles)
                {
                    _reported = _tiles;
                    _lastSummary = Stopwatch.GetTimestamp();
                    Log.Info($"[worldmap-tiles-check] switch={on} tiles={_tiles} cells={_cells} nodraw={_noDraw} mismatches={_mismatches}");
                }
            }
            finally
            {
                System.Threading.Monitor.Exit(_sync);
            }
        }

        internal static OldImage Build(UOFileManager files, int facet, bool gargoyle)
        {
            MapLoader maps = files.Maps;
            OldImage old = new OldImage
            {
                Facet = facet,
                Gargoyle = gargoyle,
                Width = maps.MapsDefaultSize[facet, 0],
                Height = maps.MapsDefaultSize[facet, 1]
            };

            old.Pixels = new uint[(old.Width + 2) * (old.Height + 2)];
            old.StaticOnHiddenLand = new sbyte[old.Pixels.Length];
            WorldMapGump.BuildMapPixels(maps, files.Hues, facet, gargoyle, old.Pixels, old.StaticOnHiddenLand);
            Array.Clear(old.StaticOnHiddenLand);

            int regionBlocks = maps.RegionBlocks(facet);

            for (int ry = 0; ry * regionBlocks * 8 < old.Height; ry++)
            {
                for (int rx = 0; rx * regionBlocks * 8 < old.Width; rx++)
                {
                    MapLoader.RegionData region = maps.ReadRegion(facet, rx, ry);

                    try
                    {
                        for (int block = 0; region != null && block < region.BlocksW * region.BlocksH; block++)
                        {
                            int bx = block % region.BlocksW, by = block / region.BlocksW;

                            if (region.TryGetBlock(bx, by, out MapBlockData data))
                            {
                                foreach (ref readonly StaticCell s in data.Statics)
                                {
                                    if (s.X < 8 && s.Y < 8 && s.Graphic < files.TileData.StaticData.Length
                                        && TileDraw.Static(files.TileData.StaticData[s.Graphic].PackFlags, gargoyle)
                                        && !TileDraw.Land(files.TileData.LandData[data.Land[s.Y * 8 + s.X].TileId].PackFlags))
                                    {
                                        old.StaticOnHiddenLand[old.At((rx * regionBlocks + bx) * 8 + s.X, (ry * regionBlocks + by) * 8 + s.Y)] = 1;
                                    }
                                }
                            }
                        }
                    }
                    finally
                    {
                        maps.ReleaseRegion(region);
                    }
                }
            }

            return old;
        }

        /// <summary>Compares a 1:1 tile with the old image, where blocks the map does not have are 0 and not black.</summary>
        internal static void Compare(in MapTileKey key, ReadOnlySpan<uint> pixels, OldImage old, out int cells, out int noDraw, out int mismatches)
        {
            const int side = MapTileStore.TilePixels;
            cells = noDraw = mismatches = 0;

            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    int cellX = key.X * side + x, cellY = key.Y * side + y;
                    uint pixel = pixels[y * side + x];
                    bool inside = cellX < old.Width && cellY < old.Height;
                    int at = inside ? old.At(cellX, cellY) : 0;
                    uint expected = !inside ? 0 : old.Pixels[at] == 0 ? 0xFF000000 : old.Pixels[at];
                    cells += inside ? 1 : 0;

                    if (pixel == expected)
                    {
                        continue;
                    }

                    if (inside && (old.StaticOnHiddenLand[at] != 0 || old.StaticOnHiddenLand[at + old.Width + 1] != 0))
                    {
                        noDraw++;

                        continue;
                    }

                    mismatches++;

                    if (_logs++ < MaxLogs)
                    {
                        Log.Warn($"[worldmap-tiles-check] map {key.Facet} gargoyle={key.Gargoyle} cell {cellX},{cellY}: tile 0x{pixel:X8}, old image 0x{expected:X8}");
                    }
                }
            }
        }
    }
}
#endif
