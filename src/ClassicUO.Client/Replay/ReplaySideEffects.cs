// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.IO;
using Uo.Buffers;
using Uo.Replay;
using ClassicUO.Network;
using System.Buffers.Binary;
using System.Text;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Game.Managers;
using Microsoft.Xna.Framework;

namespace ClassicUO.Replay;

internal enum ReplayGumpKind : byte { Server, Container, Spellbook, Vendor }
internal readonly record struct ReplayGump(uint Sender, uint Id, int X, int Y, string Layout, string[] Lines, ulong Cause,
    ReplayGumpKind Kind, bool CanMove);

internal sealed class ReplaySideEffects : IDisposable
{
    private byte[] _bytes;
    private AuditEntry[] _entries;
    private ReplayGump[] _gumps;
    private ReplayPosition[] _positions;
    private readonly int _maxEntries, _maxBytes;
    private int _used, _gumpCount;
    private int _positionCount;
    private readonly record struct ReplayPosition(uint Id, Point Value);
    private readonly record struct AuditEntry(int Offset, int Length, ulong Cause);
    public int OutgoingCount { get; private set; }
    public int AudioCount { get; private set; }
    public int PersistenceCount { get; private set; }
    internal ulong CauseSequence;

    public ReplaySideEffects(int maxOutgoing = 4096, int maxOutgoingBytes = 1048576)
    {
        if (maxOutgoing is < 1 or > 1048576 || maxOutgoingBytes is < 1 or > 67108864) throw new ArgumentOutOfRangeException();
        _maxEntries = maxOutgoing;
        _maxBytes = maxOutgoingBytes;
        // Audit remains readable after End. Owned storage cannot leave replay rentals outstanding
        // at that boundary or become somebody else's scratch while consumers inspect the audit.
        _bytes = new byte[maxOutgoingBytes];
        _entries = new AuditEntry[maxOutgoing];
        _gumps = new ReplayGump[256];
        _positions = new ReplayPosition[1024];
    }

    internal void Send(ReadOnlySpan<byte> bytes)
    {
        if (ReplayOfflineHost.Active.IsEnding) return;
        ReplayOfflineHost.Active.RequireActive();
        if (bytes.IsEmpty) return;
        if (ReplayCaptureScope.On) ReplayCaptureScope.Outgoing(bytes, ReplayOutgoingDisposition.Suppressed);
        ReplayPacketPolicy.ValidateOutgoing(bytes);
        if (OutgoingCount == _maxEntries || bytes.Length > _maxBytes - _used)
            throw new InvalidDataException("INCOMPLETE: replay outgoing audit overflow");
        bytes.CopyTo(_bytes.AsSpan(_used));
        _entries[OutgoingCount++] = new AuditEntry(_used, bytes.Length, CauseSequence);
        _used += bytes.Length;
        ReplayOutgoingAudit.Observe(this);
    }

    public ReadOnlySpan<byte> Outgoing(int index)
    {
        if (_bytes == null || (uint)index >= (uint)OutgoingCount) throw new ArgumentOutOfRangeException(nameof(index));
        var entry = _entries[index];
        return _bytes.AsSpan(entry.Offset, entry.Length);
    }

    public ulong OutgoingCause(int index)
    {
        if (_entries == null || (uint)index >= (uint)OutgoingCount) throw new ArgumentOutOfRangeException(nameof(index));
        return _entries[index].Cause;
    }

    internal void Audio() { ReplayOfflineHost.Active.RequireActive(); AudioCount++; }
    internal void Persist() { ReplayOfflineHost.Active.RequireActive(); PersistenceCount++; }

    internal void WriteReplayState(ReplayCanonicalBuffer bytes)
    {
        bytes.Value(CauseSequence); bytes.Value(_gumpCount);
        for (int i = 0; i < _gumpCount; i++)
        {
            var gump = _gumps[i];
            bytes.Value(gump.Sender); bytes.Value(gump.Id); bytes.Value(gump.X); bytes.Value(gump.Y); bytes.Value(gump.Layout);
            bytes.Value(gump.Lines?.Length ?? -1); if (gump.Lines != null) foreach (string line in gump.Lines) bytes.Value(line);
            bytes.Value(gump.Cause); bytes.Value((byte)gump.Kind); bytes.Value(gump.CanMove);
        }
        bytes.Value(_positionCount);
        for (int i = 0; i < _positionCount; i++) { bytes.Value(_positions[i].Id); bytes.Value(_positions[i].Value); }
    }

    internal bool OpenGump(uint sender, uint id, int x, int y, string layout, string[] lines, ReplayGumpKind kind = ReplayGumpKind.Server)
    {
        ReplayOfflineHost.Active.RequireActive();
        bool canMove = true;
        if (kind == ReplayGumpKind.Server)
        {
            var parsed = GumpLayout.Parse(layout);
            if (parsed.Entries.Length == 0) return false;
            foreach (var entry in parsed.Entries)
            {
                if (entry.Kind is GumpEntryKind.ItemProperty or GumpEntryKind.Unknown)
                    throw new InvalidDataException($"UNSUPPORTED_INPUT: packet 0x{ReplayOfflineHost.Active.PacketId:X2}/" +
                        (entry.Kind == GumpEntryKind.ItemProperty ? "itemproperty" : "unknown-layout-command"));
                if (entry.Kind == GumpEntryKind.NoMove) canMove = false;
            }
        }
        int i = 0;
        for (; i < _gumpCount; i++)
            if (_gumps[i].Sender == sender && _gumps[i].Kind == kind && (kind != ReplayGumpKind.Server || _gumps[i].Id == id)) break;
        if (i == 256) throw new InvalidDataException("INCOMPLETE: replay UI capacity");
        bool created = i == _gumpCount;
        if (created) _gumpCount++;
        if (kind == ReplayGumpKind.Server)
        {
            bool cached = UIManager.GetGumpCachePosition(id, out var position);
            if (!created)
            {
                x = _gumps[i].X;
                y = _gumps[i].Y;
            }
            else if (cached) { x = position.X; y = position.Y; }
            if (!cached) UIManager.SavePosition(id, new Point(x, y));
        }
        _gumps[i] = new ReplayGump(sender, id, x, y, layout, lines, CauseSequence, kind, canMove);
        return created;
    }

    public ReplayGump FindGump(uint sender, uint id)
    {
        for (int i = 0; i < _gumpCount; i++)
            if (_gumps[i].Sender == sender && _gumps[i].Id == id && _gumps[i].Kind == ReplayGumpKind.Server) return _gumps[i];
        throw new InvalidDataException("UNSUPPORTED_INPUT: replay gump has no causal open");
    }

    internal bool OnContainedItem(Item item, uint container)
    {
        for (int i = 0; i < _gumpCount; i++)
        {
            if (_gumps[i].Sender != container) continue;
            if (_gumps[i].Kind == ReplayGumpKind.Container)
            {
                ushort graphic = (ushort)_gumps[i].Id;
                bool chess = graphic == 0x091A, backgammon = graphic == 0x092E;
                float scale = chess || backgammon ? 1f : UIManager.ContainerScale;
                ContainerGump.ClampItemControlPosition(ReplayOfflineHost.Active.World, item,
                    ReplayOfflineHost.Active.World.ContainerManager.Get(graphic), chess, backgammon, scale);
                return true;
            }
            if (_gumps[i].Kind == ReplayGumpKind.Spellbook) return true;
        }
        return false;
    }

    internal bool GetPosition(uint id, out Point value)
    {
        ReplayOfflineHost.Active.RequireActive();
        for (int i = 0; i < _positionCount; i++) if (_positions[i].Id == id) { value = _positions[i].Value; return true; }
        value = default;
        return false;
    }

    internal void SavePosition(uint id, Point value)
    {
        ReplayOfflineHost.Active.RequireActive();
        int i = 0;
        for (; i < _positionCount; i++) if (_positions[i].Id == id) break;
        if (i == 1024) throw new InvalidDataException("INCOMPLETE: replay UI position capacity");
        if (i == _positionCount) _positionCount++;
        _positions[i] = new ReplayPosition(id, value);
    }

    internal bool RemovePosition(uint id)
    {
        ReplayOfflineHost.Active.RequireActive();
        for (int i = 0; i < _positionCount; i++)
        {
            if (_positions[i].Id != id) continue;
            _positions[i] = _positions[--_positionCount];
            return true;
        }
        return false;
    }

    internal void ValidateGumpResponse(in ReplayAction action, ReadOnlySpan<byte> data)
    {
        if (action.A is <= 0 or > uint.MaxValue || action.B != 0 || action.C != 0 || action.D != 0 ||
            FindGump((uint)action.A, action.Subject).Cause != action.CauseSequence || data.Length < 4)
            throw new InvalidDataException("UNSUPPORTED_INPUT: gump callback identity/cause");
        int switches = BinaryPrimitives.ReadUInt16LittleEndian(data);
        int offset = 2 + switches * 4;
        if (switches > 4096 || offset > data.Length - 2) throw new InvalidDataException("INVALID_INPUT: gump switches");
        int entries = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset));
        offset += 2;
        if (entries > 4096) throw new InvalidDataException("INVALID_INPUT: gump entries");
        for (int i = 0; i < entries; i++)
        {
            if (offset > data.Length - 4) throw new InvalidDataException("INVALID_INPUT: gump entry header");
            int length = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 2));
            offset += 4;
            if (length > 4096 || length > data.Length - offset) throw new InvalidDataException("INVALID_INPUT: gump text");
            var text = data.Slice(offset, length);
            while (!text.IsEmpty)
            {
                if (Rune.DecodeFromUtf8(text, out var rune, out int consumed) != System.Buffers.OperationStatus.Done || Rune.IsControl(rune))
                    throw new InvalidDataException("INVALID_INPUT: gump UTF-8");
                text = text.Slice(consumed);
            }
            offset += length;
        }
        if (offset != data.Length) throw new InvalidDataException("INVALID_INPUT: gump extension tail");
    }

    internal void RespondGump(in ReplayAction action, ReadOnlySpan<byte> data)
    {
        int switchesCount = BinaryPrimitives.ReadUInt16LittleEndian(data);
        int offset = 2 + switchesCount * 4;
        int entriesCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset));
        offset += 2;
        uint[] switches = BufferPool.Rent<uint>(Math.Max(1, switchesCount));
        Tuple<ushort, string>[] entries = BufferPool.Rent<Tuple<ushort, string>>(Math.Max(1, entriesCount));
        try
        {
            for (int i = 0; i < switchesCount; i++) switches[i] = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(2 + i * 4));
            for (int i = 0; i < entriesCount; i++)
            {
                ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset));
                int length = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 2));
                offset += 4;
                entries[i] = Tuple.Create(id, Encoding.UTF8.GetString(data.Slice(offset, length)));
                offset += length;
            }
            NetClient.Socket.Send_GumpResponse((uint)action.A, action.Subject, unchecked((int)action.Flags),
                switches.AsSpan(0, switchesCount), entries.AsSpan(0, entriesCount));
            var gump = FindGump((uint)action.A, action.Subject);
            Gump.RememberResponsePosition(gump.Id, new Point(gump.X, gump.Y), gump.CanMove);
            Gump.CloseItemView(ReplayOfflineHost.Active.World, gump.Sender);
            for (int i = 0; i < _gumpCount; i++)
                if (_gumps[i].Sender == (uint)action.A && _gumps[i].Id == action.Subject && _gumps[i].Kind == ReplayGumpKind.Server)
                { _gumps[i] = _gumps[--_gumpCount]; _gumps[_gumpCount] = default; break; }
        }
        finally
        {
            BufferPool.Return(switches);
            BufferPool.Return(entries, true);
        }
    }

    public void Dispose()
    {
        if (_bytes != null) Array.Clear(_bytes);
        _bytes = null;
        _entries = null;
        _gumps = null;
        _positions = null;
    }
}
#endif
