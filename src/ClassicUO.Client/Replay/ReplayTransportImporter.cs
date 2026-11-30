// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
#nullable disable
using System;
using System.Buffers.Binary;
using System.IO;
using Uo.Buffers;
using Uo.Replay;
namespace ClassicUO.Replay;

internal interface IReplayTransportDecoder
{
    int Decode(byte value, Span<byte> output);
    bool Complete { get; }
}

internal static class ReplayTransportImporter
{
    internal static void Import(Stream input, Stream output, ReplayHeader header, Func<byte, int> lengths,
        IReplayTransportDecoder decoder, int connectionId)
    {
        if (header.Provenance != ReplayProvenance.Normalized || header.CaptureMode != ReplayCaptureMode.Imported ||
            header.ProtocolDialect != "uo-classic" || header.DecodingPolicy != "decoded-full-packets-v1" ||
            decoder == null || !decoder.Complete || connectionId < 0)
            throw new InvalidDataException("UNSUPPORTED_INPUT: explicit normalized import metadata/dialect required");
        using var source = new BinaryReader(input, System.Text.Encoding.UTF8, leaveOpen: true);
        try
        {
            Span<byte> prefix = stackalloc byte[8]; input.ReadExactly(prefix);
            Require(prefix.SequenceEqual("CUONETC1"u8) && source.ReadInt32() == 1, "transport magic/version");
            uint version = source.ReadUInt32();
            var v = header.WireVersion;
            Require(v.Major <= 255 && v.Minor <= 255 && v.Build <= 255 && v.Revision <= 255 &&
                version == ((uint)v.Major << 24 | (uint)v.Minor << 16 | (uint)v.Build << 8 | v.Revision), "wire version mismatch");
            using var sink = new ReplayRecordingSink(output, ReplayNormalizedPacketSource.Metadata(header), lengths);
            using var packets = new ReplayNormalizedPacketSource(sink, coldDrain: true, prefixLengths: lengths);
            byte[] chunk = BufferPool.Rent<byte>(1048576);
            bool connected = false, disconnected = false, compressed = false;
            long budget = 0;
            Span<byte> decoded = stackalloc byte[8];
            try
            {
                while (true)
                {
                    int kind = input.ReadByte(); if (kind < 0) break;
                    Require((budget += 13) <= 268435456, "transport record budget");
                    int conn = source.ReadInt32(); source.ReadUInt32(); source.ReadUInt32();
                    bool selected = conn == connectionId;
                    Require(conn >= 0 && kind is >= 1 and <= 4, "record kind/connection");
                    if (kind == 1)
                    {
                        if (selected) { Require(!connected && !disconnected, "duplicate selected connection"); connected = true; }
                    }
                    else if (kind == 4)
                    {
                        if (selected) { Require(connected && !disconnected, "disconnect without connection"); disconnected = true; }
                    }
                    else
                    {
                        bool compression = false, redacted = false;
                        int length;
                        if (kind == 2)
                        {
                            compression = Boolean(source); Require(source.ReadInt32() >= 0, "negative gate count");
                            length = source.ReadInt32();
                        }
                        else
                        {
                            source.ReadByte(); length = source.ReadInt32(); redacted = Boolean(source);
                        }
                        Require(length is > 0 and <= 1048576 && (budget += length + 32L) <= 268435456, "transport bound");
                        if (!redacted) input.ReadExactly(chunk.AsSpan(0, length));
                        if (!selected) continue;
                        Require(connected && !disconnected, "selected data outside connected interval");
                        // Transport outbound has no trustworthy local action/cause/schedule. It never enters the canonical stream.
                        if (kind == 3) continue;
                        Require(!compressed || compression, "unknown compression transition");
                        if (compression && !compressed) Require(packets.AtBoundary, "compression changed inside a packet");
                        compressed |= compression;
                        if (!compression) packets.Bytes(chunk.AsSpan(0, length));
                        else
                            for (int i = 0; i < length; i++)
                            {
                                int count = decoder.Decode(chunk[i], decoded);
                                Require(count is >= 0 and <= 8, "decoder output bound");
                                packets.Bytes(decoded[..count]);
                            }
                    }
                }
                Require(connected && disconnected && packets.AtBoundary && packets.Count > 0 &&
                    (!compressed || decoder.Complete), "incomplete selected transport prefix/Huffman stream");
                packets.Complete();
            }
            finally { chunk.AsSpan().Clear(); BufferPool.Return(chunk); }
        }
        catch (EndOfStreamException e) { throw new InvalidDataException("INVALID_INPUT: truncated transport", e); }
    }

    private static bool Boolean(BinaryReader reader)
    {
        byte value = reader.ReadByte(); Require(value <= 1, "unknown compression/redaction flag"); return value != 0;
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException("INVALID_INPUT: " + message);
    }
}

// A canonical packet ordinal supplies time and update cadence; historical socket frames/ticks are intentionally not claimed.
internal sealed class ReplayNormalizedPacketSource : IDisposable
{
    internal static ReplayHeader Metadata(ReplayHeader header) => header with
    {
        UpdatePolicy = "normalized-16000us-v1", DrawPolicy = "none", InputPolicy = "normalized-decoded-prefix-v1"
    };
    private readonly ReplayRecordingSink _sink;
    private readonly int[] _lengths = new int[256];
    private readonly bool _coldDrain;
    private readonly Func<byte, int> _prefixLengths;
    private byte[] _packet;
    private int _used, _wanted;
    private bool _discardPrefix;
    internal ulong Count { get; private set; }
    internal bool AtBoundary => _used == 0;
    internal ReplayNormalizedPacketSource(ReplayRecordingSink sink, bool coldDrain = false, Func<byte, int> prefixLengths = null)
    {
        _sink = sink; _coldDrain = coldDrain; _prefixLengths = prefixLengths; Array.Fill(_lengths, int.MinValue);
        foreach (var row in sink.Header.PacketTable)
            if (row.Direction == ReplayPacketDirection.Server) _lengths[row.Id] = row.Length;
        _packet = BufferPool.Rent<byte>(65536);
    }
    internal void Bytes(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            if (_used == 0)
            {
                _wanted = _lengths[value];
                // The selected game connection still includes character selection/version traffic. Frame only
                // these known pre-world families with the production table; never put their bytes in the sink.
                _discardPrefix = Count == 0 && _prefixLengths != null && value is 0xA9 or 0x86 or 0xBD or 0xB9;
                if (_discardPrefix) _wanted = _prefixLengths(value);
                if (_wanted == int.MinValue || _wanted is 0 or < -1 or > 65535)
                    _sink.Invalidate("unknown/forbidden imported packet");
            }
            if (_used >= 65536) _sink.Invalidate("imported packet exceeds protocol bound");
            _packet[_used++] = value;
            if (_wanted == -1 && _used == 3)
            {
                _wanted = BinaryPrimitives.ReadUInt16BigEndian(_packet.AsSpan(1));
                if (_wanted < 3) _sink.Invalidate("invalid variable packet length");
            }
            if (_used == _wanted)
            {
                if (!_discardPrefix) Packet(_packet.AsSpan(0, _used));
                _packet.AsSpan(0, _used).Clear(); _used = 0;
            }
        }
    }
    internal void Packet(ReadOnlySpan<byte> packet)
    {
        if (Count > 0) _sink.EndFrame(checked(_sink.Header.InitialTimeUs + (Count - 1) * 16000), Count);
        if (_coldDrain) _sink.Drain();
        ulong time = checked(_sink.Header.InitialTimeUs + Count * 16000), frame = Count + 1;
        _sink.Schedule(ReplayEventKind.Update, new(time, Count == 0 ? 0UL : 16000UL, frame, 0, 0, false), frame);
        _sink.Server(packet, time, time, frame); Count++;
    }
    internal void Complete()
    {
        if (!AtBoundary || Count == 0) _sink.Invalidate("incomplete normalized source");
        _sink.EndFrame(checked(_sink.Header.InitialTimeUs + (Count - 1) * 16000), Count);
        _sink.Complete(checked(_sink.Header.InitialTimeUs + (Count - 1) * 16000));
    }
    public void Dispose()
    {
        if (_packet != null) { _packet.AsSpan().Clear(); BufferPool.Return(_packet); _packet = null; }
    }
}
#endif
