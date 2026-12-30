// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.IO;
using MUOC.Utility;
using MUOC.Utility.Logging;
using System;
using System.IO;
using System.Runtime.InteropServices;
using Uo.Pack;

namespace MUOC.Assets
{
    /// <summary>
    /// Multimap.rle and the facet0*.mul images, from the pack's multimap.bin (the files' RLE streams, slot 0 the rle,
    /// slot 1 + n the n-th facet image in the order the client indexed the folder's files). Each call decodes the record
    /// it needs: the server asks for a map rarely (a map item opened), and nothing is kept between calls.
    /// </summary>
    public sealed class MultiMapLoader : UOFileLoader
    {
        private RecordStore _store;

        public MultiMapLoader(UOFileManager fileManager) : base(fileManager)
        {
        }

        public bool HasFacet(int map)
        {
            return map >= 0 && _store != null && _store.TryGet(MiscConst.MultiMapFacetSlot(map), out _, out _);
        }

        public override void Load()
        {
            string path = FileManager.Pack?.PathOf(MiscConst.MultiMapFile);

            if (path == null || !File.Exists(path))
            {
                Log.Trace("MultiMap: the pack has no multimap.bin");

                return;
            }

            try
            {
                _store = PackAssets.ReadFile(path, MiscConst.OpenMultiMapStore);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Log.Error($"MultiMap: cannot open '{path}' ({e.Message})");
            }
        }

        public override void Dispose()
        {
            _store?.Dispose();
            _store = null;
            base.Dispose();
        }

        private byte[] ReadSlot(int slot)
        {
            if (_store == null || !_store.TryGet(slot, out _, out var record) || record.RawBytes == 0)
            {
                return null;
            }

            // a forged size must not allocate before the decode finds the payload corrupt
            if (record.RawBytes > MiscConst.MaxMultiMapRecordBytes)
            {
                Log.Error($"MultiMap: slot {slot} declares {record.RawBytes} bytes; at most {MiscConst.MaxMultiMapRecordBytes}");

                return null;
            }

            try
            {
                var data = new byte[record.RawBytes];
                _store.Read(record, data);

                return data;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Log.Error($"MultiMap: cannot read slot {slot} ({e.Message})");

                return null;
            }
        }

        public unsafe MultiMapInfo LoadMap
        (
            int width,
            int height,
            int startx,
            int starty,
            int endx,
            int endy
        )
        {
            byte[] rle = ReadSlot(MiscConst.MultiMapRleSlot);

            if (rle == null)
            {
                Log.Warn("MultiMap.rle is not loaded!");

                return default;
            }

            var file = new StackDataReader(rle);

            int w = file.ReadInt32LE();
            int h = file.ReadInt32LE();

            if (w < 1 || h < 1)
            {
                Log.Warn("Failed to load bounds from MultiMap.rle");

                return default;
            }

            int mapSize = width * height;

            startx = startx >> 1;
            endx = endx >> 1;

            int widthDivisor = endx - startx;

            if (widthDivisor == 0)
            {
                widthDivisor++;
            }

            starty = starty >> 1;
            endy = endy >> 1;

            int heightDivisor = endy - starty;

            if (heightDivisor == 0)
            {
                heightDivisor++;
            }

            int pwidth = (width << 8) / widthDivisor;
            int pheight = (height << 8) / heightDivisor;

            byte[] data = new byte[mapSize];

            int x = 0, y = 0;

            int maxPixelValue = 1;
            int startHeight = starty * pheight;

            while (file.Position < file.Length)
            {
                byte pic = file.ReadUInt8();
                byte size = (byte) (pic & 0x7F);
                bool colored = (pic & 0x80) != 0;

                int currentHeight = y * pheight;
                int posY = width * ((currentHeight - startHeight) >> 8);

                for (int i = 0; i < size; i++)
                {
                    if (colored && x >= startx && x < endx && y >= starty && y < endy)
                    {
                        int position = posY + ((pwidth * (x - startx)) >> 8);

                        ref byte pixel = ref data[position];

                        if (pixel < 0xFF)
                        {
                            if (pixel == maxPixelValue)
                            {
                                maxPixelValue++;
                            }

                            pixel++;
                        }
                    }

                    x++;

                    if (x >= w)
                    {
                        x = 0;
                        y++;
                        currentHeight += pheight;
                        posY = width * ((currentHeight - startHeight) >> 8);
                    }
                }
            }

            if (maxPixelValue <= 0)
            {
                return default;
            }

            int s = Marshal.SizeOf<HuesGroup>();
            IntPtr ptr = Marshal.AllocHGlobal(s * FileManager.Hues.HuesRange.Length);

            for (int i = 0; i < FileManager.Hues.HuesRange.Length; i++)
            {
                Marshal.StructureToPtr(FileManager.Hues.HuesRange[i], ptr + i * s, false);
            }

            ushort* huesData = (ushort*)(byte*)(ptr + 30800);

            Span<uint> colorTable = stackalloc uint[byte.MaxValue];
            var pixels = new uint[mapSize];

            try
            {
                int colorOffset = 31 * maxPixelValue;

                for (int i = 0; i < maxPixelValue; i++)
                {
                    colorOffset -= 31;
                    colorTable[i] = HuesHelper.Color16To32(huesData[colorOffset / maxPixelValue]) | 0xFF_00_00_00;
                }

                for (int i = 0; i < mapSize; i++)
                {
                    pixels[i] = data[i] != 0 ? colorTable[data[i] - 1] : 0;
                }
            }
            finally
            {
                if (ptr != IntPtr.Zero)
                    Marshal.FreeHGlobal(ptr);
            }

            return new MultiMapInfo()
            {
                Pixels = pixels,
                Width = width,
                Height = height,
            };
        }

        public MultiMapInfo LoadFacet
        (
            int facet,
            int width,
            int height,
            int startx,
            int starty,
            int endx,
            int endy
        )
        {
            // as before: no facet image without Multimap.rle
            if (_store == null || !_store.TryGet(MiscConst.MultiMapRleSlot, out _, out _) || facet < 0 || facet > MapLoader.MAPS_COUNT)
            {
                return default;
            }

            byte[] data = ReadSlot(MiscConst.MultiMapFacetSlot(facet));

            if (data == null)
            {
                return default;
            }

            var file = new StackDataReader(data);

            int w = file.ReadUInt16LE();
            int h = file.ReadUInt16LE();

            if (w < 1 || h < 1)
            {
                return default;
            }

            int startX = startx;
            int endX = endx <= 0 ? width : endx;

            int startY = starty;
            int endY = endy <= 0 ? height : endy;

            int pwidth = endX - startX;
            int pheight = endY - startY;

            var pixels = new uint[pwidth * pheight];

            for (int y = 0; y < h; y++)
            {
                int x = 0;

                int colorCount = file.ReadInt32LE() / 3;

                for (int i = 0; i < colorCount; i++)
                {
                    int size = file.ReadUInt8();

                    uint color = HuesHelper.Color16To32(file.ReadUInt16LE()) | 0xFF_00_00_00;

                    for (int j = 0; j < size; j++)
                    {
                        if (x >= startX && x < endX && y >= startY && y < endY)
                        {
                            pixels[(y - startY) * pwidth + (x - startX)] = color;
                        }

                        x++;
                    }
                }
            }

            return new MultiMapInfo()
            {
                Pixels = pixels,
                Width = pwidth,
                Height = pheight,
            };
        }
    }

    public ref struct MultiMapInfo
    {
        public Span<uint> Pixels;
        public int Width, Height;
    }
}
