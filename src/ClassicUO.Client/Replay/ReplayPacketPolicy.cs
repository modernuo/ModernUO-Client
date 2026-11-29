// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.IO;
using ClassicUO.Network;
using Uo.Replay;

namespace ClassicUO.Replay;

internal sealed class ReplayPacketPolicy
{
    private readonly int[] _lengths = new int[256];
    private readonly int _nestedItemLength;

    // Adding a handler requires auditing its callbacks/services as well as its body.
    public static string Coverage(byte id) => id switch
    {
        0x1B or 0x55 or 0xBD or 0xB9 => "entry/features; null sends; recorded login callback",
        0x11 or 0x1A or 0x1D or 0x20 or 0x21 or 0x22 or 0x25 or 0x2D or 0x2E or 0x3C or 0x77 or 0x78 or 0xD2 or 0xD3 or 0xF3 => "real entity/container/equipment/prediction handlers",
        0x24 => "in-memory container UI; real contents clear",
        0x4E or 0x4F or 0x54 or 0x5B or 0x65 or 0x6D or 0x6E or 0x70 or 0x72 or 0xAF or 0xBC or 0xC0 or 0xC7 or 0xC8 or 0xE2 => "world/visual semantics; null audio",
        0xB0 or 0xDD => "production gump decode; in-memory UI",
        0x6C => "real cursor state; recorded target response",
        0xBF => "audited extended subcommands only",
        0xD6 or 0xDC or 0xD8 => "properties/house responses independent of requests",
        0xF7 => "production nested F3 operations; one outer audit event",
        _ => null
    };

    public ReplayPacketPolicy(ReplayHeader header, PacketsTable production)
    {
        Array.Fill(_lengths, int.MinValue);
        if (header.PacketTable == null || header.PacketTable.Length == 0 ||
            ReplayHeader.ComputePacketTableSha256(header.PacketTable) != header.PacketTableSha256)
            throw new InvalidDataException("INVALID_INPUT: packet-table fingerprint");
        foreach (var row in header.PacketTable)
        {
            if (Forbidden(row.Id) || row.Direction == ReplayPacketDirection.Server && Coverage(row.Id) == null)
                throw Unsupported(row.Id);
            if (row.Length != production.GetPacketLength(row.Id) || row.VariableLengthOffset != (row.Length == -1 ? 1 : 0))
                throw new InvalidDataException($"INVALID_INPUT: production packet table 0x{row.Id:X2}");
            if (row.Direction == ReplayPacketDirection.Server)
            {
                if (_lengths[row.Id] != int.MinValue) throw new InvalidDataException("INVALID_INPUT: duplicate packet table row");
                _lengths[row.Id] = row.Length;
            }
            else if (row.Direction != ReplayPacketDirection.Client) throw new InvalidDataException("INVALID_INPUT: packet direction");
        }
        _nestedItemLength = production.GetPacketLength(0xF3);
    }

    public int HeaderOffset(byte id) => _lengths[id] == -1 ? 3 : 1;

    public void Validate(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty || packet.Length > 1048576) throw new InvalidDataException("INVALID_INPUT: decoded packet size");
        byte id = packet[0];
        int length = _lengths[id];
        if (length == int.MinValue) throw Unsupported(id);
        if (length == -1)
        {
            if (packet.Length < 3 || BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(1, 2)) != packet.Length)
                throw new InvalidDataException($"INVALID_INPUT: original header 0x{id:X2}");
        }
        else if (length != packet.Length) throw new InvalidDataException($"INVALID_INPUT: original length 0x{id:X2}");
        if (id == 0x6C && (packet[1] > 1 || packet[6] > 3)) throw Unsupported(id, packet[1]);
        if (id is 0x70 or 0xC0 or 0xC7 && packet[1] > 3) throw Unsupported(id, packet[1]);
        if (id == 0xD6)
        {
            if (packet.Length < 5) throw new InvalidDataException("INVALID_INPUT: OPL discriminator");
            if (BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(3, 2)) > 1) throw Unsupported(id, BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(3, 2)));
        }
        if (id == 0xD8)
        {
            if (packet.Length < 18) throw new InvalidDataException("INVALID_INPUT: house header");
            int offset = 18;
            for (int i = 0; i < packet[17]; i++)
            {
                if (offset > packet.Length - 4) throw new InvalidDataException("INVALID_INPUT: house plane header");
                uint plane = BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(offset, 4));
                if (plane >> 28 > 2) throw Unsupported(id, (int)(plane >> 28));
                int compressed = (int)(((plane & 0xFF00) >> 8) | ((plane & 0x0F) << 8));
                offset += 4;
                if (compressed > packet.Length - offset) throw new InvalidDataException("INVALID_INPUT: house plane length");
                offset += compressed;
            }
            if (offset != packet.Length) throw new InvalidDataException("INVALID_INPUT: house plane tail");
        }
        if (id == 0xBF)
        {
            if (packet.Length < 5) throw new InvalidDataException("INVALID_INPUT: extended header");
            ushort cmd = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(3, 2));
            if (cmd is not (1 or 2 or 8 or 0x19 or 0x1B or 0x1D or 0x21)) throw Unsupported(id, cmd);
            if (cmd == 0x19)
            {
                if (packet.Length < 10) throw new InvalidDataException("INVALID_INPUT: extended status header");
                if (packet[5] is not (0 or 2 or 5)) throw Unsupported(id, cmd);
            }
        }
        if (id == 0xF7)
        {
            if (packet.Length < 5) throw new InvalidDataException("INVALID_INPUT: nested header");
            int count = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(3, 2));
            int offset = 5;
            for (int i = 0; i < count; i++, offset += _nestedItemLength)
            {
                if (packet.Length - offset < _nestedItemLength || packet[offset] != 0xF3) throw Unsupported(id, offset < packet.Length ? packet[offset] : -1);
            }
            if (offset != packet.Length) throw new InvalidDataException("INVALID_INPUT: nested packet tail");
        }
    }

    private static bool Forbidden(byte id) => id is 0x00 or 0x5D or 0x80 or 0x83 or 0x86 or 0x8C or 0x91 or 0xA0 or 0xA4 or 0xA8 or 0xA9 or 0xB3 or 0xEF or 0xF8;
    internal static void ValidateOutgoing(ReadOnlySpan<byte> bytes)
    {
        if (Forbidden(bytes[0])) throw Unsupported(bytes[0]);
    }
    private static InvalidDataException Unsupported(byte id, int subcommand = -1) =>
        new($"UNSUPPORTED_INPUT: packet 0x{id:X2}" + (subcommand < 0 ? "" : $"/0x{subcommand:X4}"));
}
#endif
