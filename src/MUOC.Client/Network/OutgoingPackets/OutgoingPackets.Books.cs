// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.IO;
using MUOC.Assets;
using MUOC.Utility;

namespace MUOC.Network
{
    internal static partial class NetClientExt
    {
        public static void Send_BulletinBoardRequestMessage(this NetClient socket, uint serial, uint msgSerial)
        {
            const byte ID = 0x71;

            int length = socket.PacketsTable.GetPacketLength(ID);

            var writer = new NetWriter(length < 0 ? 64 : length);

            writer.Write((byte)ID);

            if (length < 0)
            {
                writer.WriteZero(2);
            }

            writer.Write((byte)0x03);
            writer.Write((uint)serial);
            writer.Write((uint)msgSerial);

            if (length < 0)
            {
                writer.Seek(1, SeekOrigin.Begin);
                writer.Write((ushort)writer.BytesWritten);
            }
            else
            {
                writer.WriteZero(length - writer.BytesWritten);
            }

            socket.Send(writer.BufferWritten);
            writer.Dispose();
        }

        public static void Send_BulletinBoardRequestMessageSummary(this NetClient socket, uint serial, uint msgSerial)
        {
            const byte ID = 0x71;

            int length = socket.PacketsTable.GetPacketLength(ID);

            var writer = new NetWriter(length < 0 ? 64 : length);

            writer.Write((byte)ID);

            if (length < 0)
            {
                writer.WriteZero(2);
            }

            writer.Write((byte)0x04);
            writer.Write((uint)serial);
            writer.Write((uint)msgSerial);

            if (length < 0)
            {
                writer.Seek(1, SeekOrigin.Begin);
                writer.Write((ushort)writer.BytesWritten);
            }
            else
            {
                writer.WriteZero(length - writer.BytesWritten);
            }

            socket.Send(writer.BufferWritten);
            writer.Dispose();
        }

        public static void Send_BulletinBoardPostMessage(this NetClient socket, uint serial, uint msgSerial, string subject, string text)
        {
            const byte ID = 0x71;

            int length = socket.PacketsTable.GetPacketLength(ID);

            var writer = new NetWriter(length < 0 ? 64 : length);

            writer.Write((byte)ID);

            if (length < 0)
            {
                writer.WriteZero(2);
            }

            // cleanup windows CR
            subject = subject.Replace("\r\n", "\n");
            text = text.Replace("\r\n", "\n");

            writer.Write((byte)0x05);
            writer.Write((uint)serial);
            writer.Write((uint)msgSerial);
            writer.Write((byte)(subject.Length + 1));

            byte[] title = Encoding.UTF8.GetBytes(subject);
            writer.Write(title);
            writer.Write((byte)0x00);

            var lines = text.Split('\n');

            if (lines.Length > 0)
            {
                writer.Write((byte)lines.Length);

                foreach (var line in lines)
                {
                    var bytes = Encoding.UTF8.GetBytes(line);
                    writer.Write((byte)(bytes.Length + 1));
                    writer.Write(bytes.AsSpan());
                    writer.Write((byte)0x00);
                }
            }
            else
            {
                writer.Write((byte)0x01);
                var bytes = Encoding.UTF8.GetBytes(text);
                writer.Write((byte)(bytes.Length + 1));
                writer.Write(bytes.AsSpan());
                writer.Write((byte)0x00);
            }


            if (length < 0)
            {
                writer.Seek(1, SeekOrigin.Begin);
                writer.Write((ushort)writer.BytesWritten);
            }
            else
            {
                writer.WriteZero(length - writer.BytesWritten);
            }


            socket.Send(writer.BufferWritten);
            writer.Dispose();
        }

        public static void Send_BulletinBoardRemoveMessage(this NetClient socket, uint serial, uint msgSerial)
        {
            const byte ID = 0x71;

            int length = socket.PacketsTable.GetPacketLength(ID);

            var writer = new NetWriter(length < 0 ? 64 : length);

            writer.Write((byte)ID);

            if (length < 0)
            {
                writer.WriteZero(2);
            }

            writer.Write((byte)0x06);
            writer.Write((uint)serial);
            writer.Write((uint)msgSerial);

            if (length < 0)
            {
                writer.Seek(1, SeekOrigin.Begin);
                writer.Write((ushort)writer.BytesWritten);
            }
            else
            {
                writer.WriteZero(length - writer.BytesWritten);
            }


            socket.Send(writer.BufferWritten);
            writer.Dispose();
        }

        internal static bool WriteLegacyBookFields(ref NetWriter writer, string title, string author)
        {
            if (Encoding.UTF8.GetByteCount(title) > 60 || Encoding.UTF8.GetByteCount(author) > 30)
            {
                return false;
            }
            writer.WriteUTF8(title, 60);
            writer.WriteUTF8(author, 30);
            return true;
        }

        public static bool Send_BookHeaderChanged_Old(this NetClient socket, uint serial, string title, string author)
        {
            const byte ID = 0x93;

            int length = socket.PacketsTable.GetPacketLength(ID);

            var writer = new NetWriter(length < 0 ? 64 : length);

            writer.Write((byte)ID);

            if (length < 0)
            {
                writer.WriteZero(2);
            }

            writer.Write((uint)serial);
            writer.Write((byte)0x00);
            writer.Write((byte)0x01);
            writer.Write((ushort)0);
            if (!WriteLegacyBookFields(ref writer, title, author))
            {
                writer.Dispose();
                return false;
            }

            if (length < 0)
            {
                writer.Seek(1, SeekOrigin.Begin);
                writer.Write((ushort)writer.BytesWritten);
            }
            else
            {
                writer.WriteZero(length - writer.BytesWritten);
            }


            try
            {
                return socket.TrySend(writer.BufferWritten);
            }
            finally
            {
                writer.Dispose();
            }
        }

        public static bool Send_BookHeaderChanged(this NetClient socket, uint serial, string title, string author)
        {
            const byte ID = 0xD4;

            int length = socket.PacketsTable.GetPacketLength(ID);

            var writer = new NetWriter(length < 0 ? 64 : length);

            writer.Write((byte)ID);

            if (length < 0)
            {
                writer.WriteZero(2);
            }

            writer.Write((uint)serial);
            writer.Write((byte)0x00);
            writer.Write((byte)0x00);
            writer.Write((ushort)0);
            int titleLength = Encoding.UTF8.GetByteCount(title);
            writer.Write((ushort)titleLength);
            writer.WriteUTF8(title, titleLength);
            int authorLength = Encoding.UTF8.GetByteCount(author);
            writer.Write((ushort)authorLength);
            writer.WriteUTF8(author, authorLength);

            if (length < 0)
            {
                writer.Seek(1, SeekOrigin.Begin);
                writer.Write((ushort)writer.BytesWritten);
            }
            else
            {
                writer.WriteZero(length - writer.BytesWritten);
            }


            try
            {
                return socket.TrySend(writer.BufferWritten);
            }
            finally
            {
                writer.Dispose();
            }
        }

        public static bool Send_BookPageData(this NetClient socket, uint serial, string[] lines, int page)
        {
            const byte ID = 0x66;

            int length = socket.PacketsTable.GetPacketLength(ID);

            var writer = new NetWriter(length < 0 ? 64 : length);

            writer.Write((byte)ID);

            if (length < 0)
            {
                writer.WriteZero(2);
            }

            writer.Write((uint)serial);
            WriteBookPage(ref writer, page, lines);

            if (length < 0)
            {
                writer.Seek(1, SeekOrigin.Begin);
                writer.Write((ushort)writer.BytesWritten);
            }
            else
            {
                writer.WriteZero(length - writer.BytesWritten);
            }


            try
            {
                return socket.TrySend(writer.BufferWritten);
            }
            finally
            {
                writer.Dispose();
            }
        }

        internal static void WriteBookPage(ref NetWriter writer, int page, string[] lines)
        {
            writer.Write((ushort)0x01);
            writer.Write((ushort)page);
            writer.Write((ushort)lines.Length);

            for (int i = 0; i < lines.Length; ++i)
            {
                if (!string.IsNullOrEmpty(lines[i]))
                {
                    writer.WriteUTF8(lines[i], Encoding.UTF8.GetByteCount(lines[i]));
                }

                writer.Write((byte)0x00);
            }

            writer.Write((byte)0x00);
        }

        public static void Send_BookPageDataRequest(this NetClient socket, uint serial, ushort page)
        {
            const byte ID = 0x66;

            int length = socket.PacketsTable.GetPacketLength(ID);

            var writer = new NetWriter(length < 0 ? 64 : length);

            writer.Write((byte)ID);

            if (length < 0)
            {
                writer.WriteZero(2);
            }

            writer.Write((uint)serial);
            writer.Write((ushort)0x01);
            writer.Write((ushort)page);
            writer.Write((ushort)0xFFFF);

            if (length < 0)
            {
                writer.Seek(1, SeekOrigin.Begin);
                writer.Write((ushort)writer.BytesWritten);
            }
            else
            {
                writer.WriteZero(length - writer.BytesWritten);
            }


            socket.Send(writer.BufferWritten);
            writer.Dispose();
        }
    }
}
