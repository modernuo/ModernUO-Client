// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using MUOC.Game.UI.Controls;
using MUOC.Game.UI.Gumps;
using MUOC.IO;
using MUOC.Renderer;
using MUOC.Resources;
using MUOC.Utility;
using MUOC.Utility.Logging;
using MUOC.Utility.Platforms;
using Microsoft.Xna.Framework;
using System;
using System.IO;
using System.Collections.Generic;
using System.Text;

namespace MUOC.Network
{
    sealed partial class PacketHandlers
    {
        private static void BookData(World world, ref NetReader p)
        {
            if (!world.InGame)
            {
                return;
            }

            uint serial = p.ReadUInt32();
            ushort pageCnt = p.ReadUInt16();

            ModernBookGump gump = UIManager.GetGump<ModernBookGump>(serial);

            if (gump == null || gump.IsDisposed)
            {
                return;
            }

            var pages = ReadBookPages(ref p, pageCnt, gump.BookPageCount, ModernBookGump.IsNewBook);
            if (pages == null)
            {
                return;
            }
            foreach (var page in pages)
            {
                gump.Receive(page.Index, page.Rows);
            }
            gump.RefreshPages();
        }

        internal static (int Index, string[] Rows)[] ReadBookPages(
            ref NetReader p, int pageCnt, int total, bool unicode)
        {
            if (pageCnt > total || pageCnt > p.Remaining / 4)
            {
                return null;
            }

            var pages = new (int Index, string[] Rows)[pageCnt];
            for (int i = 0; i < pageCnt; i++)
            {
                if (p.Remaining < 4)
                {
                    return null;
                }
                int page = p.ReadUInt16() - 1;
                int count = p.ReadUInt16();
                if ((uint)page >= total || count > BookPages.MaxRows || count > p.Remaining)
                {
                    return null;
                }
                var rows = new string[count];
                for (int line = 0; line < count; line++)
                {
                    if (p.Buffer.Slice(p.Position).IndexOf((byte)0) < 0)
                    {
                        return null;
                    }
                    rows[line] = unicode ? p.ReadUTF8Safe() : p.ReadCp1252();
                }
                pages[i] = (page, rows);
            }

            return pages;
        }

        private static void BulletinBoardData(World world, ref NetReader p)
        {
            if (!world.InGame)
            {
                return;
            }

            switch (p.ReadByte())
            {
                case 0: // open

                    {
                        uint serial = p.ReadUInt32();
                        Item item = world.FindItem(serial);

                        if (item != null)
                        {
                            GumpFactory.OpenBulletinBoard(world, item, p.ReadUTF8Safe(22)); //p.ReadCp1252(22));

                            item.Opened = true;
                        }
                    }

                    break;

                case 1: // summary msg

                    {
                        uint boardSerial = p.ReadUInt32();
                        BulletinBoardGump bulletinBoard = UIManager.GetGump<BulletinBoardGump>(
                            boardSerial
                        );

                        if (bulletinBoard != null)
                        {
                            uint serial = p.ReadUInt32();
                            uint parendID = p.ReadUInt32();

                            // poster
                            int len = p.ReadByte();
                            string text = (len <= 0 ? string.Empty : p.ReadUTF8Safe(len)) + " - ";

                            // subject
                            len = p.ReadByte();
                            text += (len <= 0 ? string.Empty : p.ReadUTF8Safe(len)) + " - ";

                            // datetime
                            len = p.ReadByte();
                            text += (len <= 0 ? string.Empty : p.ReadUTF8Safe(len));

                            bulletinBoard.AddBulletinObject(serial, text);
                        }
                    }

                    break;

                case 2: // message

                    {
                        uint boardSerial = p.ReadUInt32();
                        BulletinBoardGump bulletinBoard = UIManager.GetGump<BulletinBoardGump>(
                            boardSerial
                        );

                        if (bulletinBoard != null)
                        {
                            uint serial = p.ReadUInt32();

                            int len = p.ReadByte();
                            string poster = len > 0 ? p.ReadCp1252(len) : string.Empty;

                            len = p.ReadByte();
                            string subject = len > 0 ? p.ReadUTF8Safe(len) : string.Empty;

                            len = p.ReadByte();
                            string dataTime = len > 0 ? p.ReadCp1252(len) : string.Empty;

                            p.Skip(4);

                            byte unk = p.ReadByte();

                            if (unk > 0)
                            {
                                p.Skip(unk * 4);
                            }

                            byte lines = p.ReadByte();

                            Span<char> span = stackalloc char[256];
                            ValueStringBuilder sb = new ValueStringBuilder(span);

                            for (int i = 0; i < lines; i++)
                            {
                                byte lineLen = p.ReadByte();

                                if (lineLen > 0)
                                {
                                    string putta = p.ReadUTF8Safe(lineLen);
                                    sb.Append(putta);
                                    sb.Append('\n');
                                }
                            }

                            string msg = sb.ToString();
                            byte variant = (byte)(1 + (poster == world.Player.Name ? 1 : 0));

                            GumpFactory.OpenBulletinMessage(world, boardSerial, serial, poster, subject, dataTime, msg.TrimStart(), variant);

                            sb.Dispose();
                        }
                    }

                    break;
            }
        }

        private static void OpenMenu(World world, ref NetReader p)
        {
            if (!world.InGame)
            {
                return;
            }

            int layout = PacketLayouts.Resolve(ref p, PacketLayouts.Menu(p.Buffer), PacketLayouts.MenuItems);
            uint serial = p.ReadUInt32();
            ushort id = p.ReadUInt16();
            string name = p.ReadCp1252(p.ReadByte());
            int count = p.ReadByte();

            // the first item's graphic, peeked; a menu with no items has none
            ushort menuid = 0;

            if (layout == PacketLayouts.MenuItems && p.Remaining >= 2)
            {
                menuid = p.ReadUInt16();
                p.Seek(p.Position - 2, SeekOrigin.Begin);
            }

            if (menuid != 0)
            {
                var items = new MenuItemData[count];

                for (int i = 0; i < count; i++)
                {
                    ushort graphic = p.ReadUInt16();
                    ushort hue = p.ReadUInt16();
                    items[i] = new MenuItemData(graphic, hue, p.ReadCp1252(p.ReadByte()));
                }

                GumpFactory.OpenMenu(world, serial, id, name, items);
            }
            else
            {
                var names = new string[count];

                for (int i = 0; i < count; i++)
                {
                    p.Skip(4);
                    names[i] = p.ReadCp1252(p.ReadByte());
                }

                GumpFactory.OpenGrayMenu(world, serial, id, name, names);
            }
        }

        private static void OpenPaperdoll(World world, ref NetReader p)
        {
            Mobile mobile = world.FindMobile(p.ReadUInt32());

            if (mobile == null)
            {
                return;
            }

            string text = p.ReadCp1252(60);
            byte flags = p.ReadByte();

            mobile.Title = text;

            PaperDollGump paperdoll = UIManager.GetGump<PaperDollGump>(mobile);

            if (paperdoll == null)
            {
                if (!UIManager.GetGumpCachePosition(mobile, out Point location))
                {
                    location = new Point(100, 100);
                }

                UIManager.Add(
                    new PaperDollGump(world, mobile, (flags & 0x02) != 0) { Location = location }
                );
            }
            else
            {
                bool old = paperdoll.CanLift;
                bool newLift = (flags & 0x02) != 0;

                paperdoll.CanLift = newLift;
                paperdoll.UpdateTitle(text);

                if (old != newLift)
                {
                    paperdoll.RequestUpdateContents();
                }

                paperdoll.SetInScreen();
                paperdoll.BringOnTop();
            }
        }

        private static void DisplayMap(World world, ref NetReader p)
        {
            uint serial = p.ReadUInt32();
            ushort gumpid = p.ReadUInt16();
            ushort startX = p.ReadUInt16();
            ushort startY = p.ReadUInt16();
            ushort endX = p.ReadUInt16();
            ushort endY = p.ReadUInt16();
            ushort width = p.ReadUInt16();
            ushort height = p.ReadUInt16();

            int? facet = null;

            if (p[0] == 0xF5 || Client.Game.UO.Version >= Utility.ClientVersion.CV_308Z)
            {
                facet = p[0] == 0xF5 ? p.ReadUInt16() : 0;
            }

            GumpFactory.OpenMap(world, serial, gumpid, width, height, facet, startX, startY, endX, endY);

            Item it = world.FindItem(serial);

            if (it != null)
            {
                it.Opened = true;
            }
        }

        internal static bool ReadBookFields(ref NetReader p, bool legacy, out string title, out string author)
        {
            title = author = string.Empty;
            if (p.Remaining < (legacy ? 90 : 4))
            {
                return false;
            }
            int titleLength = legacy ? 60 : p.ReadUInt16();
            if (p.Remaining < titleLength + (legacy ? 30 : 2))
            {
                return false;
            }
            title = p.ReadUTF8Safe(titleLength);
            int authorLength = legacy ? 30 : p.ReadUInt16();
            if (p.Remaining < authorLength)
            {
                return false;
            }
            author = p.ReadUTF8Safe(authorLength);
            return true;
        }

        private static void OpenBook(World world, ref NetReader p)
        {
            uint serial = p.ReadUInt32();
            bool oldpacket = p[0] == 0x93;
            bool editable = p.ReadBoolean();

            if (!oldpacket)
            {
                editable = p.ReadBoolean();
            }
            else
            {
                p.Skip(1);
            }

            int count = p.ReadUInt16();
            // Sphere can send just the cover of an empty read-only book.
            if (count > 1024)
            {
                return;
            }
            if (!ReadBookFields(ref p, oldpacket, out string title, out string author))
            {
                return;
            }
            var book = UIManager.GetGump<ModernBookGump>(serial);
            if (book == null || book.IsDisposed)
            {
                book = GumpFactory.OpenBook(world, serial, (ushort)count, title, author, editable, oldpacket);
                book.RequestVisiblePages();
            }
            else
            {
                book.RefreshHeader(count, title, author, editable, oldpacket);
                book.SetInScreen();
                book.BringOnTop();
            }
        }

        private static void DyeData(World world, ref NetReader p)
        {
            uint serial = p.ReadUInt32();
            p.Skip(2);
            ushort graphic = p.ReadUInt16();

            GumpFactory.OpenColorPicker(world, serial, graphic);
        }

        private static void ASCIIPrompt(World world, ref NetReader p)
        {
            if (!world.InGame)
            {
                return;
            }

            world.MessageManager.PromptData = new PromptData(ConsolePrompt.ASCII, p.ReadUInt64());
        }

        private static void OpenUrl(World world, ref NetReader p)
        {
            string url = p.ReadCp1252();

            if (!string.IsNullOrEmpty(url))
            {
                PlatformHelper.LaunchBrowser(url);
            }
        }

        private static void TipWindow(World world, ref NetReader p)
        {
            byte flag = p.ReadByte();

            if (flag == 1)
            {
                return;
            }

            uint tip = p.ReadUInt32();
            string str = p.ReadCp1252(p.ReadUInt16())?.Replace('\r', '\n');

            int x = 20;
            int y = 20;

            if (flag == 0)
            {
                x = 200;
                y = 100;
            }

            UIManager.Add(new TipNoticeGump(world, tip, flag, str) { X = x, Y = y });
        }

        private static void TextEntryDialog(World world, ref NetReader p)
        {
            if (!world.InGame)
            {
                return;
            }

            uint serial = p.ReadUInt32();
            byte parentID = p.ReadByte();
            byte buttonID = p.ReadByte();

            ushort textLen = p.ReadUInt16();
            string text = p.ReadCp1252(textLen);

            bool haveCancel = p.ReadBoolean();
            byte variant = p.ReadByte();
            uint maxLength = p.ReadUInt32();

            ushort descLen = p.ReadUInt16();
            string desc = p.ReadCp1252(descLen);

            TextEntryDialogGump gump = new TextEntryDialogGump(
                world,
                serial,
                143,
                172,
                variant,
                (int)maxLength,
                text,
                desc,
                buttonID,
                parentID
            )
            {
                CanCloseWithRightClick = haveCancel
            };

            UIManager.Add(gump);
        }

        private static void CharacterProfile(World world, ref NetReader p)
        {
            if (!world.InGame)
            {
                return;
            }

            uint serial = p.ReadUInt32();
            string header = p.ReadCp1252();
            string footer = p.ReadBigUni();

            string body = p.ReadBigUni();

            GumpFactory.OpenProfile(world, serial, header, footer, body);
        }

        private static void DisplayQuestArrow(World world, ref NetReader p)
        {
            bool display = p.ReadBoolean();
            ushort mx = p.ReadUInt16();
            ushort my = p.ReadUInt16();

            uint serial = 0;
            int layout = PacketLayouts.Resolve(ref p, PacketLayouts.QuestArrow(p.Buffer),
                Client.Game.UO.Version >= Utility.ClientVersion.CV_7090 ? PacketLayouts.QuestArrowSerial : PacketLayouts.QuestArrowNoSerial);

            if (layout == PacketLayouts.QuestArrowSerial)
            {
                serial = p.ReadUInt32();
            }

            QuestArrowGump arrow = UIManager.GetGump<QuestArrowGump>(serial);

            if (display)
            {
                if (arrow == null)
                {
                    UIManager.Add(new QuestArrowGump(world, serial, mx, my));
                }
                else
                {
                    arrow.SetRelativePosition(mx, my);
                }
            }
            else
            {
                if (arrow != null)
                {
                    arrow.Dispose();
                }
            }
        }

        private static void UnicodePrompt(World world, ref NetReader p)
        {
            if (!world.InGame)
            {
                return;
            }

            world.MessageManager.PromptData = new PromptData(ConsolePrompt.Unicode, p.ReadUInt64());
        }

        private static void DisplayWaypoint(World world, ref NetReader p)
        {
            uint serial = p.ReadUInt32();
            ushort x = p.ReadUInt16();
            ushort y = p.ReadUInt16();
            sbyte z = p.ReadSByte();
            byte map = p.ReadByte();
            WaypointsType type = (WaypointsType)p.ReadUInt16();
            bool ignoreobject = p.ReadUInt16() != 0;
            uint cliloc = p.ReadUInt32();
            string name = p.ReadLittleUni();
        }

        private static void RemoveWaypoint(World world, ref NetReader p)
        {
            uint serial = p.ReadUInt32();
        }
    }
}
