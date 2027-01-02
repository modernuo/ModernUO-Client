// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Map;
using MUOC.Game.Scenes;
using MUOC.Graphics;
using MUOC.Input;
using MUOC.Renderer;
using MUOC.Utility;
using Microsoft.Xna.Framework;
using Uo.Pack.WorldMap;
using System;
using System.Runtime.InteropServices;
using System.Xml;

namespace MUOC.Game.UI.Gumps
{
    internal class MiniMapGump : Gump, IGumpDeferredDraw
    {
        struct ColorInfo
        {
            public ushort Color;
            public sbyte Z;
            public bool IsLand;
        }

        private bool _draw;
        private int _lastMap = -1;
        private int _losses; // of the device, when the map was drawn
        private long _timeMS;
        private bool _useLargeMap;
        private ushort _x, _y;
        private SeasonMapLook _look; // what the season showed when the map was drawn
        private static readonly uint[][] _blankGumpsPixels = new uint[4][];

        const ushort SMALL_MAP_GRAPHIC = 5010;
        const ushort BIG_MAP_GRAPHIC = 5011;

        public MiniMapGump(World world) : base(world, 0, 0)
        {
            CanMove = true;
            AcceptMouseInput = true;
            CanCloseWithRightClick = true;
        }

        public override GumpType GumpType => GumpType.MiniMap;

        public override void Save(XmlTextWriter writer)
        {
            base.Save(writer);
            writer.WriteAttributeString("isminimized", _useLargeMap.ToString());
        }

        public override void Restore(XmlElement xml)
        {
            base.Restore(xml);
            _useLargeMap = bool.Parse(xml.GetAttribute("isminimized"));
            CreateMap();
        }

        private void CreateMap()
        {
            // Gump.GetGump uploads this same decode to the atlas unchanged. Pack data: it needs no device, so a size change
            // while the device is lost still gets its pixels and its size
            GumpsLoader loader = Client.Game.UO.FileManager.Gumps;
            uint graphic = _useLargeMap ? BIG_MAP_GRAPHIC : SMALL_MAP_GRAPHIC;
            int index = _useLargeMap ? 1 : 0;

            if (_blankGumpsPixels[index] == null)
            {
                uint[] blank = new uint[loader.PixelCount(graphic)];

                if (!loader.GetGump(graphic, blank).Pixels.IsEmpty)
                {
                    _blankGumpsPixels[index] = blank;
                    _blankGumpsPixels[index + 2] = (uint[])blank.Clone();
                }
            }

            loader.TryGetSize(graphic, out int width, out int height);
            Width = width;
            Height = height;

            if (_blankGumpsPixels[index] == null)
            {
                return; // no such gump in the pack: Update closes this one
            }

            if (MUOC.Renderer.GpuSuspend.Active)
            {
                _lastMap = -1; // lost GPU device: no texture write; the first Update with a device draws the map

                return;
            }

            ref readonly var gumpInfo = ref Client.Game.UO.Gumps.GetGump(graphic);

            if (gumpInfo.Texture == null)
            {
                return; // evicted, and its decode failed this time: Update closes this one
            }

            CreateMiniMapTexture(gumpInfo.Texture, gumpInfo.UV, true);
        }

        // G7: everything that changes state happens here, not in DrawDeferred: closing the gump when its art is missing,
        // building the map (blank pixel buffers) and rewriting the map texture when the player moved. The draw only draws,
        // so a per-gump recording (ui_gump_dirty) can treat it as a live node without side effects.
        public override void Update()
        {
            if (MUOC.Renderer.GpuSuspend.Active)
            {
                _lastMap = -1; // lost GPU device: no map texture rewrites; the rebuilt art has no map in it, so draw it again

                return;
            }

            ref readonly var gumpInfo = ref Client.Game.UO.Gumps.GetGump(_useLargeMap ? BIG_MAP_GRAPHIC : SMALL_MAP_GRAPHIC);

            if (gumpInfo.Texture == null)
            {
                Dispose();

                return;
            }

            if (!World.InGame)
            {
                return;
            }

            if (_losses != Client.Game.Gfx.Losses)
            {
                _losses = Client.Game.Gfx.Losses;
                _lastMap = -1; // the gump's art was loaded again, without a map in it
            }

            // InvalidateContents (RequestUpdateContents: a multi loaded, changed or went away) is handled here, not by
            // Gump.Update: that would drop a request made while the GPU device is lost
            if (InvalidateContents || _lastMap != World.MapIndex || _blankGumpsPixels[_useLargeMap ? 1 : 0] == null)
            {
                InvalidateContents = false;
                CreateMap();
                _lastMap = World.MapIndex;
            }
            else if (World.Player != null)
            {
                CreateMiniMapTexture(gumpInfo.Texture, gumpInfo.UV, SeasonMapLook.Of(World, World.MapIndex) != _look);
            }

            if (_timeMS < Time.Ticks)
            {
                _draw = !_draw;
                _timeMS = (long)Time.Ticks + 500;
            }

            // visual-due tracking: the next timed change
            MUOC.Loop.VisualDue.At(_timeMS, MUOC.Loop.VisualSource.Gump);
        }

        public bool ToggleSize(bool? large = null)
        {
            if (large.HasValue)
            {
                _useLargeMap = large.Value;
            }
            else
            {
                _useLargeMap = !_useLargeMap;
            }

            CreateMap();

            return _useLargeMap;
        }

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            if (IsDisposed)
            {
                return false;
            }
            float layerDepth = layerDepthRef;

            renderLists.AddGumpNoAtlas(GumpCommand.Deferred(this, x, y, layerDepth));
            return base.AddToRenderLists(renderLists, x, y, ref layerDepthRef);
        }

        bool IGumpDeferredDraw.DrawDeferred(UltimaBatcher2D batcher, int x, int y, float layerDepth, int arg)
        {
            Vector3 hueVector = ShaderHueTranslator.GetHueVector(0);

            ref readonly var gumpInfo = ref Client.Game.UO.Gumps.GetGump(
                    _useLargeMap ? BIG_MAP_GRAPHIC : SMALL_MAP_GRAPHIC
                );

            // Update closes the gump
            if (gumpInfo.Texture == null)
            {
                return false;
            }

            // Drawn before its first Update (or before the player exists): the blank pixel buffers are built in CreateMap,
            // which Update has not run yet. Draw the empty frame only.
            if (_blankGumpsPixels[_useLargeMap ? 1 : 0] == null || !World.InGame || World.Player == null)
            {
                batcher.Draw(gumpInfo.Texture, new Vector2(x, y), gumpInfo.UV, hueVector, layerDepth);

                return true;
            }

            // Drawn twice as before (the map texture was rewritten between the two draws, which the GPU saw as one state)
            batcher.Draw(gumpInfo.Texture, new Vector2(x, y), gumpInfo.UV, hueVector, layerDepth);
            batcher.Draw(gumpInfo.Texture, new Vector2(x, y), gumpInfo.UV, hueVector, layerDepth);

            if (_draw)
            {
                int w = Width >> 1;
                int h = Height >> 1;

                GfxTexture mobilesTextureDot = SolidColorTextureCache.GetTexture(Color.Red);

                foreach (Mobile mob in World.Mobiles.Values)
                {
                    if (mob == World.Player)
                    {
                        continue;
                    }

                    int xx = mob.X - World.Player.X;
                    int yy = mob.Y - World.Player.Y;

                    int gx = xx - yy;
                    int gy = xx + yy;

                    hueVector = ShaderHueTranslator.GetHueVector(
                        Notoriety.GetHue(mob.NotorietyFlag)
                    );

                    batcher.Draw(
                        mobilesTextureDot,
                        new Rectangle(x + w + gx, y + h + gy, 2, 2),
                        hueVector,
                        layerDepth
                    );
                }

                //DRAW PLAYER DOT
                hueVector = ShaderHueTranslator.GetHueVector(0);

                batcher.Draw(
                    SolidColorTextureCache.GetTexture(Color.White),
                    new Rectangle(x + w, y + h, 2, 2),
                    hueVector,
                    layerDepth
                );
            }
            return true;
        }

        protected override bool OnMouseDoubleClick(int x, int y, MouseButtonType button)
        {
            if (button == MouseButtonType.Left)
            {
                ToggleSize();

                return true;
            }

            return false;
        }

        private unsafe void CreateMiniMapTexture(
            GfxTexture texture,
            Rectangle bounds,
            bool force = false
        )
        {
            ushort lastX = World.Player.X;
            ushort lastY = World.Player.Y;

            if (_x != lastX || _y != lastY)
            {
                _x = lastX;
                _y = lastY;
            }
            else if (!force)
            {
                return;
            }

            _look = SeasonMapLook.Of(World, World.MapIndex);
            int blockOffsetX = Width >> 2;
            int blockOffsetY = Height >> 2;
            int gumpCenterX = Width >> 1;
            //int gumpCenterY = Height >> 1;

            //0xFF080808 - pixel32
            //0x8421 - pixel16
            int minBlockX = ((lastX - blockOffsetX) >> 3) - 1;
            int minBlockY = ((lastY - blockOffsetY) >> 3) - 1;
            int maxBlockX = ((lastX + blockOffsetX) >> 3) + 1;
            int maxBlockY = ((lastY + blockOffsetY) >> 3) + 1;

            if (minBlockX < 0)
            {
                minBlockX = 0;
            }

            if (minBlockY < 0)
            {
                minBlockY = 0;
            }

            int maxBlockIndex = World.Map.BlocksCount;
            bool gargoyle = GameObject.PlayerIsGargoyle(World);
            int mapBlockHeight = Client.Game.UO.FileManager.Maps.MapBlocksSize[World.MapIndex, 1];
            int index = _useLargeMap ? 1 : 0;

            _blankGumpsPixels[index].CopyTo(_blankGumpsPixels[index + 2], 0);

            uint[] data = _blankGumpsPixels[index + 2];

            Span<Point> table = stackalloc Point[2];
            table[0].X = 0;
            table[0].Y = 0;
            table[1].X = 0;
            table[1].Y = 1;

            Span<ColorInfo> staticsZ = stackalloc ColorInfo[64];
            Span<ushort> shownLand = stackalloc ushort[64];
            var d = new ColorInfo() { Z = sbyte.MinValue };

            for (int i = minBlockX; i <= maxBlockX; i++)
            {
                int blockIndexOffset = i * mapBlockHeight;

                for (int j = minBlockY; j <= maxBlockY; j++)
                {
                    int blockIndex = blockIndexOffset + j;

                    if (blockIndex >= maxBlockIndex)
                    {
                        break;
                    }

                    if (!World.Map.TryGetBlock(i, j, out var mapBlock))
                    {
                        break;
                    }

                    staticsZ.Fill(d);
                    var cells = mapBlock.Land;
                    _look?.Land(World.Map, i, j, cells, shownLand);

                    Chunk block = World.Map.GetChunk(blockIndex);
                    int realBlockX = i << 3;
                    int realBlockY = j << 3;


                    foreach (ref readonly var stblock in mapBlock.Statics)
                    {
                        ushort graphic = _look == null ? stblock.Graphic : _look.Static(stblock.Graphic, realBlockX + stblock.X, realBlockY + stblock.Y);

                        if ((_look == null || graphic != MapCellComposer.HiddenStatic) && GameObject.CanBeDrawn(graphic, gargoyle))
                        {
                            ref var st = ref staticsZ[stblock.Y * 8 + stblock.X];
                            if (st.Z < stblock.Z)
                            {
                                st.Color = stblock.Hue > 0 ? (ushort)(stblock.Hue + 0x4000) : graphic;
                                st.Z = stblock.Z;
                                st.IsLand = stblock.Hue > 0;
                            }
                        }
                    }

                    for (int x = 0; x < 8; x++)
                    {
                        int px = realBlockX + x - lastX + gumpCenterX;

                        for (int y = 0; y < 8; y++)
                        {
                            ref readonly var cell = ref cells[(y << 3) + x];
                            int color = _look == null ? cell.TileId : shownLand[(y << 3) + x];
                            bool isLand = true;
                            int z = cell.Z;

                            ref var stZ = ref staticsZ[y * 8 + x];
                            if (stZ.Z >= z)
                            {
                                z = stZ.Z;
                                color = stZ.Color;
                                isLand = stZ.IsLand;
                            }

                            if (block != null)
                            {
                                TileListObject obj = block.Tiles[x, y];

                                while (obj?.TNext != null)
                                {
                                    obj = obj.TNext;
                                }

                                for (; obj != null; obj = obj.TPrevious)
                                {
                                    // not the house placement preview: it follows the cursor without asking for redraws
                                    if (obj is Multi { IsHousePreview: false })
                                    {
                                        if (obj.Hue == 0)
                                        {
                                            color = obj.Graphic;
                                            isLand = false;
                                        }
                                        else
                                        {
                                            color = obj.Hue + 0x4000;
                                        }

                                        break;
                                    }
                                }
                            }

                            if (!isLand)
                            {
                                color += 0x4000;
                            }

                            int tableSize = 2;

                            if (isLand && color > 0x4000)
                            {
                                color = Client.Game.UO.FileManager.Hues.GetColor16(
                                    16384,
                                    (ushort)(color - 0x4000)
                                ); //28672 is an arbitrary position in hues.mul, is the 14 position in the range
                            }
                            else
                            {
                                color = Client.Game.UO.FileManager.Hues.GetRadarColorData(color);
                            }

                            int py = realBlockY + y - lastY;
                            int gx = px - py;
                            int gy = px + py;

                            CreatePixels(
                                data,
                                0x8000 | color,
                                gx,
                                gy,
                                Width,
                                Height,
                                table,
                                tableSize
                            );
                        }
                    }
                }
            }

            Client.Game.Gfx.Update(texture, bounds, MemoryMarshal.AsBytes<uint>(data));
            MUOC.Renderer.TextureUploads.Changed();
        }

        private unsafe void CreatePixels(
            uint[] data,
            int color,
            int x,
            int y,
            int w,
            int h,
            Span<Point> table,
            int count
        )
        {
            int px = x;
            int py = y;

            for (int i = 0; i < count; i++)
            {
                px += table[i].X;
                py += table[i].Y;

                int gx = px;

                if (gx < 0 || gx >= w)
                {
                    continue;
                }

                int gy = py;

                if (gy < 0 || gy >= h)
                {
                    break;
                }

                int block = gy * w + gx;

                if (data[block] == 0xFF080808)
                {
                    data[block] = HuesHelper.Color16To32((ushort)color) | 0xFF_00_00_00;
                }
            }
        }

        public override bool Contains(int x, int y)
        {
            x -= Offset.X;
            y -= Offset.Y;

            if (x >= 0 && y >= 0 && x < Width && y < Height)
            {
                int index = (_useLargeMap ? 1 : 0) + 2;
                int pos = (y * Width) + x;

                if (pos < _blankGumpsPixels[index].Length)
                {
                    return _blankGumpsPixels[index][pos] != 0;
                }
            }

            return false;
        }
    }
}
