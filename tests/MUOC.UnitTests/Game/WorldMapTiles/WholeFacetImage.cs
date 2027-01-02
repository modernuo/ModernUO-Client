// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using MUOC.Assets;
using MUOC.Game.GameObjects;
using MUOC.Utility;

namespace MUOC.UnitTests.Game.WorldMapTiles
{
    /// <summary>ClassicUO's way to draw the world map, as one image of the whole facet: what 1:1 tiles are compared with.</summary>
    internal static class WholeFacetImage
    {
        /// <summary>One pixel per cell with a border of one pixel, into (width + 2) * (height + 2) zeroed pixels and heights.</summary>
        internal static void Build(MapLoader maps, HuesLoader huesLoader, int mapIndex, bool gargoyle, Span<uint> imgSpan, sbyte[] allZ)
        {
            const int OFFSET_PIX = 2;
            const int OFFSET_PIX_HALF = OFFSET_PIX / 2;

            int realWidth = maps.MapsDefaultSize[mapIndex, 0];
            int realHeight = maps.MapsDefaultSize[mapIndex, 1];
            int fixedWidth = maps.MapBlocksSize[mapIndex, 0];
            int fixedHeight = maps.MapBlocksSize[mapIndex, 1];

            int bx, by, mapX = 0, mapY = 0, x, y;

            int regionBlocks = maps.RegionBlocks(mapIndex);

            for (int rx = 0; rx * regionBlocks < fixedWidth; ++rx)
            {
                for (int ry = 0; ry * regionBlocks < fixedHeight; ++ry)
                {
                    var region = maps.ReadRegion(mapIndex, rx, ry);

                    if (region == null)
                    {
                        continue;
                    }

                    for (int lx = 0; lx < region.BlocksW; ++lx)
                    {
                        bx = rx * regionBlocks + lx;
                        mapX = bx << 3;

                        for (int ly = 0; ly < region.BlocksH; ++ly)
                        {
                            by = ry * regionBlocks + ly;

                            if (!region.TryGetBlock(lx, ly, out var mapBlock))
                            {
                                continue;
                            }

                            var cells = mapBlock.Land;
                            mapY = by << 3;

                            for (y = 0; y < 8; ++y)
                            {
                                var block = (mapY + y + OFFSET_PIX_HALF) * (realWidth + OFFSET_PIX) + mapX + OFFSET_PIX_HALF;
                                var pos = y << 3;

                                for (x = 0; x < 8; ++x, ++pos, ++block)
                                {
                                    ushort color = (ushort)(0x8000 | huesLoader.GetRadarColorData(cells[pos].TileId));

                                    imgSpan[block] = HuesHelper.Color16To32(color) | 0xFF_00_00_00;
                                    allZ[block] = cells[pos].Z;
                                }
                            }

                            foreach (ref readonly var sb in mapBlock.Statics)
                            {
                                if (GameObject.CanBeDrawn(sb.Graphic, gargoyle))
                                {
                                    int block = (mapY + sb.Y + OFFSET_PIX_HALF) * (realWidth + OFFSET_PIX) + mapX + sb.X + OFFSET_PIX_HALF;

                                    if (sb.Z >= allZ[block])
                                    {
                                        var color = (ushort)(0x8000 | (sb.Hue != 0 ? huesLoader.GetColor16(16384, sb.Hue) : huesLoader.GetRadarColorData(sb.Graphic + 0x4000)));

                                        imgSpan[block] = HuesHelper.Color16To32(color) | 0xFF_00_00_00;
                                        allZ[block] = sb.Z;
                                    }
                                }
                            }
                        }
                    }

                    maps.ReleaseRegion(region); // copied out above; the next region reuses the buffer
                }
            }

            int real_width_less_one = realWidth - 1;
            int real_height_less_one = realHeight - 1;
            const float MAG_0 = 80f / 100f;
            const float MAG_1 = 100f / 80f;

            for (mapY = 1; mapY < real_height_less_one; ++mapY)
            {
                int blockCurrent = (mapY + OFFSET_PIX_HALF) * (realWidth + OFFSET_PIX) + OFFSET_PIX_HALF;
                int blockNext = (mapY + 1 + OFFSET_PIX_HALF) * (realWidth + OFFSET_PIX) + OFFSET_PIX_HALF;

                for (mapX = 1; mapX < real_width_less_one; ++mapX)
                {
                    sbyte z0 = allZ[++blockCurrent];
                    sbyte z1 = allZ[blockNext++];

                    if (z0 == z1)
                    {
                        continue;
                    }

                    ref uint cc = ref imgSpan[blockCurrent];
                    if (cc == 0)
                    {
                        continue;
                    }

                    byte r = (byte)(cc & 0xFF);
                    byte g = (byte)((cc >> 8) & 0xFF);
                    byte b = (byte)((cc >> 16) & 0xFF);
                    byte a = (byte)((cc >> 24) & 0xFF);

                    if (r != 0 || g != 0 || b != 0)
                    {
                        if (z0 < z1)
                        {
                            r = (byte)Math.Min(0xFF, r * MAG_0);
                            g = (byte)Math.Min(0xFF, g * MAG_0);
                            b = (byte)Math.Min(0xFF, b * MAG_0);
                        }
                        else
                        {
                            r = (byte)Math.Min(0xFF, r * MAG_1);
                            g = (byte)Math.Min(0xFF, g * MAG_1);
                            b = (byte)Math.Min(0xFF, b * MAG_1);
                        }

                        cc = (uint)(r | (g << 8) | (b << 16) | (a << 24));
                    }
                }
            }
        }
    }
}
