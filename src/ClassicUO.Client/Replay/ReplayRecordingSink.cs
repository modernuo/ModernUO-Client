// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS || CUO_REPLAY_TOOL
#nullable disable
using System;
using System.Buffers.Binary;
using System.IO;
using Uo.Buffers;
using Uo.Replay;

namespace ClassicUO.Replay;

internal sealed class ReplayRecordingSink : IDisposable
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly ReplayWriter _writer;
    private readonly ReplayHeader _header;
    private readonly int[] _server = new int[256], _client = new int[256];
    private readonly EventSlot[] _events;
    private byte[] _storage, _scratch;
    private int _count, _bytes, _drained;
    private ulong _sequence, _incoming, _outgoing, _cause, _frame = 1, _time;
    private ReplayPhase _phase;
    private bool _failed, _complete, _entered, _closed;

    private struct EventSlot
    {
        internal ReplayEventKind Kind;
        internal ulong Sequence, Time, Frame;
        internal ReplayPhase Phase;
        internal int Offset, Length;
    }

    internal ReplayRecordingSink(Stream output, ReplayHeader header, Func<byte, int> lengths,
        int maxEvents = 4096, int maxBytes = 4194304)
    {
        // No exact-source label until an independent live-world CUOCHK1 observer is coordinated with T4.
        if (header == null || header.Provenance != ReplayProvenance.Normalized ||
            header.CaptureMode is not (ReplayCaptureMode.FullClient or ReplayCaptureMode.Headless or ReplayCaptureMode.Imported))
            throw new InvalidDataException("UNSUPPORTED_INPUT: exact capture requires independent source-world observations");
        if (maxEvents is < 2 or > 1048576 || maxBytes is < 128 or > 268435456 || lengths == null)
            throw new ArgumentOutOfRangeException(nameof(maxEvents));
        ValidateMetadata(header.Settings); ValidateMetadata(header.Profile);
        Array.Fill(_server, int.MinValue); Array.Fill(_client, int.MinValue);
        foreach (var row in header.PacketTable)
        {
            if (Secret(row.Id) || row.Length != lengths(row.Id) ||
                row.VariableLengthOffset != (row.Length == -1 ? 1 : 0))
                throw new InvalidDataException("UNSUPPORTED_INPUT: recording packet table");
            (row.Direction == ReplayPacketDirection.Server ? _server : _client)[row.Id] = row.Length;
        }
        _writer = new ReplayWriter(output, header, new());
        _header = header with { PacketTable = (ReplayPacketDefinition[])header.PacketTable.Clone() };
        _events = new EventSlot[maxEvents]; _time = header.InitialTimeUs;
        try
        {
            _storage = BufferPool.Rent<byte>(maxBytes);
            _scratch = BufferPool.Rent<byte>(1048576);
            // The requested bound, rather than a pool bucket's larger length, governs capacity.
            _capacity = maxBytes;
            int n = ReplayPayloads.World(_scratch, 1, header.Bootstrap.Features, header.Bootstrap.Facet);
            Add(ReplayEventKind.BeginWorld, _time, 1, ReplayPhase.BeforeUpdate, _scratch.AsSpan(0, n));
        }
        catch { Dispose(); throw; }
    }

    private readonly int _capacity;
    internal ReplayHeader Header => _header;
    internal ulong LastSequence => _sequence;

    private static bool Secret(byte id) => id is 0x00 or 0x5D or 0x80 or 0x83 or 0x86 or 0x8C or 0x91 or
        0xA0 or 0xA4 or 0xA8 or 0xA9 or 0xB3 or 0xCF or 0xEF or 0xF8;

    private static void ValidateMetadata(ReplaySetting[] values)
    {
        if (values == null) throw new InvalidDataException("INVALID_INPUT: missing recording inventory");
        foreach (var value in values)
        {
            if (value?.Key == null) throw new InvalidDataException("INVALID_INPUT: missing recording inventory key");
            string key = value.Key.Replace("_", "").Replace("-", "").ToLowerInvariant();
            if (key is "username" or "user" or "account" or "accountname" or "accounts" or "password" or "pass" or
                "relaykey" or "authkey" or "sessionkey" or "encryptionkey" or "encryption" or "ip" or "port" or
                "hostname" or "host" or "serveraddress" or "serverip" or "servername" or "lastservername" or
                "lastservernum" or "saveaccount" or "autologin" or "ignorerelayip")
                throw new InvalidDataException("UNSUPPORTED_INPUT: credential or connection metadata refused");
        }
    }

    private void Require(bool condition, string message)
    {
        if (condition) return;
        _failed = true;
        throw new InvalidDataException("INCOMPLETE: " + message);
    }

    internal void Invalidate(string reason) { Require(false, reason); }
    internal void Abort() => _failed = true;

    private void Current()
    {
        if (_thread != Environment.CurrentManagedThreadId)
        {
            _failed = true;
            throw new InvalidOperationException("Recording requires the mutation thread");
        }
        Require(!_failed && !_complete && _storage != null, "recording is failed, finalized or disposed");
    }

    private void Packet(ReadOnlySpan<byte> packet, bool outgoing)
    {
        Current();
        Require(!packet.IsEmpty && packet.Length <= 1048500, "decoded packet size");
        byte id = packet[0];
        // Reject before any copy, including movement/extended fast-walk key material.
        Require(!Secret(id), "credential/account/relay packet refused");
        int length = (outgoing ? _client : _server)[id];
        Require(length != int.MinValue && (length == -1 ? packet.Length >= 3 &&
            BinaryPrimitives.ReadUInt16BigEndian(packet[1..]) == packet.Length : length == packet.Length),
            "unknown or malformed decoded packet");
        Require(id != 0xBF || packet.Length >= 5 && BinaryPrimitives.ReadUInt16BigEndian(packet[3..]) is not (1 or 2),
            "fast-walk keys refused");
        Require(!outgoing || id != 2 || packet.Length == 7 && BinaryPrimitives.ReadUInt32BigEndian(packet[3..]) == 0,
            "fast-walk key refused");
    }

    internal ulong Server(ReadOnlySpan<byte> packet, ulong receivedUs, ulong timeUs, ulong frame)
    {
        Packet(packet, false);
        Require(receivedUs <= timeUs, "receive timestamp follows dispatch");
        if (!_entered)
        {
            Require(packet[0] == 0x1B && packet.Length == 37 &&
                BinaryPrimitives.ReadUInt32BigEndian(packet[1..]) == _header.Bootstrap.PlayerSerial,
                "missing clean game-entry prefix");
            _entered = true;
        }
        int n = ReplayPayloads.ServerPacket(_scratch, ++_incoming, receivedUs, packet);
        return _cause = Add(ReplayEventKind.ServerPacket, timeUs, frame, ReplayPhase.Packet, _scratch.AsSpan(0, n));
    }

    internal ulong Action(in ReplayAction action, ulong timeUs, ulong frame, ReadOnlySpan<byte> data = default)
    {
        Current();
        Require(_entered && data.Length <= 1048472 && (action.Kind != ReplayActionKind.PredictMove || action.C == 0),
            "action before entry, oversize action or fast-walk key");
        int n = ReplayPayloads.ClientAction(_scratch, action, data);
        return _cause = Add(ReplayEventKind.ClientAction, timeUs, frame, ReplayPhase.LocalInput, _scratch.AsSpan(0, n));
    }

    internal void Outgoing(ReadOnlySpan<byte> packet, ulong timeUs, ulong frame, ReplayPhase phase,
        ReplayOutgoingDisposition disposition = ReplayOutgoingDisposition.Enqueued)
    {
        Packet(packet, true); Require(_entered && _cause != 0, "outgoing without causal input");
        int n = ReplayPayloads.OutgoingPacket(_scratch, ++_outgoing, timeUs, 0, _cause,
            disposition, packet);
        Add(ReplayEventKind.OutgoingPacket, timeUs, frame, phase, _scratch.AsSpan(0, n));
    }

    internal void Schedule(ReplayEventKind kind, in ReplaySchedule schedule, ulong frame)
    {
        Current(); Require(kind is ReplayEventKind.Update or ReplayEventKind.DrawBoundary, "schedule kind");
        int n = ReplayPayloads.Schedule(_scratch, schedule);
        Add(kind, schedule.TicksUs, frame, kind == ReplayEventKind.Update ? ReplayPhase.BeforeUpdate : ReplayPhase.Draw, _scratch.AsSpan(0, n));
    }

    // Only the closed T1 semantic vocabulary is accepted. No opaque diagnostics, raw scripts or state dumps.
    internal void Observation(ReplayEventKind kind, ulong timeUs, ulong frame, ReplayPhase phase, ReadOnlySpan<byte> payload)
    {
        Current(); Require(kind is ReplayEventKind.VisualControl or ReplayEventKind.SemanticPublication or
            ReplayEventKind.PresentationDecision or ReplayEventKind.StateCheckpointHash or ReplayEventKind.ClockBoundary or
            ReplayEventKind.RngReset or ReplayEventKind.SnapshotMarker, "unregistered observation kind");
        Add(kind, timeUs, frame, phase, payload);
    }

    internal void EndFrame(ulong timeUs, ulong frame)
    {
        Current(); Require(_entered && !_closed, "empty or duplicate completed frame");
        Add(ReplayEventKind.FrameEnd, timeUs, frame, ReplayPhase.FrameEnd, default); _closed = true;
    }

    private ulong Add(ReplayEventKind kind, ulong timeUs, ulong frame, ReplayPhase phase, ReadOnlySpan<byte> payload)
    {
        Current();
        Require(_count < _events.Length && payload.Length <= 1048536 && payload.Length <= _capacity - _bytes,
            "recording buffer overflow");
        Require(timeUs >= _time && frame >= _frame && frame > 0 && (frame == _frame ? phase >= _phase : _closed),
            "recording time/frame/phase regression");
        if (frame > _frame) _closed = false;
        var slot = new EventSlot { Kind = kind, Sequence = ++_sequence, Time = timeUs, Frame = frame, Phase = phase,
            Offset = _bytes, Length = payload.Length };
        payload.CopyTo(_storage.AsSpan(_bytes)); _bytes += payload.Length; _events[_count++] = slot;
        _frame = frame; _time = timeUs; _phase = phase;
        return slot.Sequence;
    }

    // Explicit cold boundary: file writes, encoding and Deflate never run from a dispatch/update/draw hook.
    internal void Drain()
    {
        Current();
        try
        {
            for (; _drained < _count; _drained++)
            {
                ref var s = ref _events[_drained];
                _writer.Append(new(s.Kind, s.Sequence, s.Time, s.Frame, s.Phase, _storage.AsSpan(s.Offset, s.Length)));
            }
            _count = _drained = _bytes = 0;
        }
        catch { _failed = true; throw; }
    }

    internal void Complete(ulong timeUs)
    {
        Current(); Require(_entered && _closed, "completion requires a clean prefix and completed frame");
        int n = ReplayPayloads.World(_scratch, 1, 0, 0);
        Add(ReplayEventKind.EndWorld, timeUs, _frame, ReplayPhase.FrameEnd, _scratch.AsSpan(0, n));
        Drain();
        try { _writer.Complete(); _complete = true; }
        catch { _failed = true; throw; }
    }

    public void Dispose()
    {
        if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Recording dispose thread");
        _writer?.Dispose();
        if (_storage != null) { _storage.AsSpan().Clear(); BufferPool.Return(_storage); _storage = null; }
        if (_scratch != null) { _scratch.AsSpan().Clear(); BufferPool.Return(_scratch); _scratch = null; }
    }
}
#endif
