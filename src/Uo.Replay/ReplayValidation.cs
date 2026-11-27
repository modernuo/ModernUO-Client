using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Uo.Replay;

internal sealed class ReplayValidation(ReplayHeader header, ReplayLimits limits) : IDisposable
{
    internal readonly ReplayIndex Index = new();
    internal ulong Events, Frames, Epoch, Sequence;
    private ulong _time = header.InitialTimeUs, _frame, _inboundOrdinal, _outboundOrdinal, _updates, _draws, _lastUpdateTime, _frameEndSequence;
    private ulong _nextSequence, _nextFrame;
    private ReplayPhase _phase;
    private bool _active, _closed, _haveFrame, _ended, _updated, _drawn;
    private ReplayCheckpointBegin? _checkpoint;
    private uint _partCount, _partBytes, _sections;
    private ushort _lastSection;
    private ReplayIndexEntry _checkpointEntry;
    private readonly IncrementalHash _checkpointHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly HashSet<string> _markerNames = new(StringComparer.Ordinal);
    private readonly HashSet<ulong> _causes = new();

    internal void Accept(in ReplayEvent e, long blockOffset, uint eventOffset)
    {
        ReplayFormat.Require(e.Sequence > Sequence && e.TimeUs >= _time && e.Schema == 1 && Enum.IsDefined(e.Phase), "event sequence/time/schema/phase");
        bool known = Enum.IsDefined(e.Kind);
        ReplayFormat.Require((known && e.Kind != ReplayEventKind.OptionalDiagnostic && !e.Optional) ||
            ((ushort)e.Kind >= 32768 && e.Optional), "unknown required event/optional semantic event");
        ReplayFormat.Require(e.Payload.Length + 40 <= limits.MaxEventBytes && e.Payload.Length + 40 <= limits.MaxBlockBytes, "event limit");
        if (_nextSequence != 0)
        {
            ReplayFormat.Require(e.Sequence == _nextSequence && e.FrameId == _nextFrame, "checkpoint next cursor differs from stream");
            _nextSequence = 0;
        }
        if (_haveFrame && e.FrameId != _frame)
        {
            ReplayFormat.Require(e.FrameId > _frame && _closed && _checkpoint == null, "frame transition/missing frame end");
            _closed = false; _updated = false; _drawn = false; _phase = ReplayPhase.BeforeUpdate;
        }
        else if (!_haveFrame) ReplayFormat.Require(e.Phase == ReplayPhase.BeforeUpdate, "first phase");
        ReplayFormat.Require(e.Phase >= _phase, "reordered phases");
        if (_closed) ReplayFormat.Require(e.Phase == ReplayPhase.FrameEnd && e.Kind is ReplayEventKind.SnapshotMarker or ReplayEventKind.StateCheckpointHash
            or ReplayEventKind.CheckpointBegin or ReplayEventKind.CheckpointPart or ReplayEventKind.CheckpointEnd or ReplayEventKind.EndWorld, "event after frame end");
        if (_checkpoint != null) ReplayFormat.Require(e.Kind is ReplayEventKind.CheckpointPart or ReplayEventKind.CheckpointEnd, "interrupted checkpoint bundle");
        var p = e.Payload;
        if (e.Kind != ReplayEventKind.BeginWorld) ReplayFormat.Require(_active, "event outside world epoch");
        switch (e.Kind)
        {
            case ReplayEventKind.BeginWorld:
                Size(p, 24); Phase(e, ReplayPhase.BeforeUpdate);
                ReplayFormat.Require(!_active && !_closed && ReplayFormat.U64(p) > Epoch && ReplayFormat.U64(p, 8) == header.Bootstrap.Features &&
                    p[16] == header.Bootstrap.Facet && ReplayFormat.U16(p, 17) == 0 && p[19] == 0 && ReplayFormat.U32(p, 20) == 0, "world bootstrap");
                Epoch = ReplayFormat.U64(p); _active = true; _ended = false; _causes.Clear(); break;
            case ReplayEventKind.EndWorld:
                Size(p, 24); Phase(e, ReplayPhase.FrameEnd);
                ReplayFormat.Require(_closed && _checkpoint == null && ReplayFormat.U64(p) == Epoch && ReplayFormat.U64(p, 8) == 0 &&
                    ReplayFormat.U32(p, 16) == 0 && ReplayFormat.U32(p, 20) <= 3, "world end");
                _active = false; _ended = true; break;
            case ReplayEventKind.ServerPacket:
                ReplayFormat.Require(p.Length >= 17, "server packet length"); Phase(e, ReplayPhase.Packet);
                var packet = e.ServerPacket;
                ReplayFormat.Require(packet.Ordinal > _inboundOrdinal && packet.ReceivedUs <= e.TimeUs, "packet ordinal/receive time");
                Packet(packet.Bytes, ReplayPacketDirection.Server); _inboundOrdinal = packet.Ordinal; _causes.Add(e.Sequence); break;
            case ReplayEventKind.OutgoingPacket:
                ReplayFormat.Require(p.Length >= 37, "outgoing packet length");
                ReplayFormat.Require(e.Phase is ReplayPhase.Packet or ReplayPhase.LocalInput or ReplayPhase.AfterUpdate, "outgoing phase");
                var outgoing = e.OutgoingPacket;
                ReplayFormat.Require(outgoing.Ordinal > _outboundOrdinal && _causes.Contains(outgoing.CauseSequence) && outgoing.CauseSequence < e.Sequence &&
                    outgoing.EnqueuedUs == e.TimeUs && Enum.IsDefined(outgoing.Disposition) &&
                    (outgoing.SentUs == 0 || outgoing.SentUs >= outgoing.EnqueuedUs), "outgoing cause/time/disposition");
                Packet(outgoing.Bytes, ReplayPacketDirection.Client); _outboundOrdinal = outgoing.Ordinal; break;
            case ReplayEventKind.ClientAction:
                ReplayFormat.Require(p.Length >= 56, "client action size"); Phase(e, ReplayPhase.LocalInput);
                var a = e.ClientAction;
                ReplayFormat.Require(p[3] == 0 && Enum.IsDefined(a.Kind) && Enum.IsDefined(a.Origin) && Enum.IsDefined(a.Callback) &&
                    a.CauseSequence < e.Sequence && (a.CauseSequence == 0 || _causes.Contains(a.CauseSequence)), "client action registry/cause");
                ReplayFormat.Require(a.Kind == ReplayActionKind.AutomaticCallback
                    ? a.Origin == ReplayActionOrigin.Automatic && a.Callback != ReplayCallbackId.None && a.CauseSequence > 0
                    : a.Callback == ReplayCallbackId.None && a.Origin != ReplayActionOrigin.Automatic, "automatic callback registry");
                if (a.Kind == ReplayActionKind.Renderer) ReplayFormat.Require(a.A is 0 or 1, "renderer");
                if (a.Kind == ReplayActionKind.Tier) ReplayFormat.Require(a.A is >= 0 and <= 2, "tier");
                if (a.Kind is ReplayActionKind.Setting or ReplayActionKind.Profile)
                {
                    ReplayFormat.Require(a.Subject < (a.Kind == ReplayActionKind.Setting ? header.Settings.Length : header.Profile.Length), "setting index");
                    var setting = a.Kind == ReplayActionKind.Setting ? header.Settings[a.Subject] : header.Profile[a.Subject];
                    ReplayFormat.Require(setting.Type is ReplayValueType.Text or ReplayValueType.Sha256 ? p.Length > 56 : p.Length == 56, "setting payload type");
                    if (setting.Type == ReplayValueType.Text) ValidateUtf8(p[56..]);
                    if (setting.Type == ReplayValueType.Sha256) ReplayFormat.Require(p.Length == 88, "setting hash size");
                    if (setting.Type == ReplayValueType.Boolean) ReplayFormat.Require(a.A is 0 or 1, "boolean setting");
                    if (setting.Type == ReplayValueType.FloatBits) ReplayFormat.Require(a.A is >= 0 and <= uint.MaxValue, "float bit width");
                    if (setting.Type is ReplayValueType.Text or ReplayValueType.Sha256) ReplayFormat.Require(a.A == 0, "setting reserved value");
                }
                else ReplayFormat.Require(p.Length == 56 || a.Kind is ReplayActionKind.Window or ReplayActionKind.AutomaticCallback or ReplayActionKind.LocalEffect,
                    "unexpected action data");
                ReplayActionSchema.Validate(a, p[56..]); _causes.Add(e.Sequence); break;
            case ReplayEventKind.Update:
            case ReplayEventKind.DrawBoundary:
                Size(p, 48); Phase(e, e.Kind == ReplayEventKind.Update ? ReplayPhase.BeforeUpdate : ReplayPhase.Draw);
                var s = e.Schedule;
                ReplayFormat.Require(s.TicksUs == e.TimeUs && s.ElapsedUs <= s.DeltaUs && ReplayFormat.U32(p, 40) <= 1 && ReplayFormat.U32(p, 44) == 0, "schedule clock/reserved");
                if (e.Kind == ReplayEventKind.Update)
                {
                    ReplayFormat.Require(!_updated && !s.Skipped && s.UpdateCount == _updates + 1 && s.DrawCount == _draws &&
                        s.DeltaUs == e.TimeUs - (_updates == 0 ? header.InitialTimeUs : _lastUpdateTime), "update schedule");
                    _updates = s.UpdateCount; _lastUpdateTime = e.TimeUs; _updated = true;
                }
                else
                {
                    ReplayFormat.Require(!_drawn && s.UpdateCount == _updates && s.DrawCount == _draws + 1, "draw schedule");
                    _draws = s.DrawCount; _drawn = true;
                }
                break;
            case ReplayEventKind.FrameEnd:
                Size(p, 0); Phase(e, ReplayPhase.FrameEnd); ReplayFormat.Require(!_closed, "duplicate frame end");
                _closed = true; _frameEndSequence = e.Sequence; Frames++;
                Index.Add(new(ReplayIndexKind.Frame, Epoch, e.FrameId, e.Sequence, blockOffset, eventOffset), limits); break;
            case ReplayEventKind.SnapshotMarker:
                ReplayFormat.Require(_closed && p.Length is >= 107 and <= 1130 && ReplayFormat.U16(p, 104) == p.Length - 106, "marker length/boundary");
                ReplayFormat.Require(e.Marker.LastSequence == _frameEndSequence, "marker cursor");
                string name;
                try { name = new UTF8Encoding(false, true).GetString(e.Marker.NameUtf8); }
                catch (DecoderFallbackException ex) { throw new InvalidDataException("INVALID_INPUT: marker UTF-8", ex); }
                ReplayHeader.Text(name); ReplayFormat.Require(_markerNames.Add(Epoch + ":" + name), "duplicate marker");
                Index.Add(new(ReplayIndexKind.Marker, Epoch, e.FrameId, e.Sequence, blockOffset, eventOffset, name), limits); break;
            case ReplayEventKind.SyntheticFixture:
                Size(p, 36); Phase(e, ReplayPhase.LocalInput);
                ReplayFormat.Require(header.Provenance is ReplayProvenance.Synthetic or ReplayProvenance.Hybrid, "fixture provenance"); break;
            case ReplayEventKind.VisualControl:
                Size(p, 32); Phase(e, ReplayPhase.LocalInput);
                ReplayFormat.Require(Enum.IsDefined((ReplayVisualKind)ReplayFormat.U32(p)), "visual registry"); break;
            case ReplayEventKind.SemanticPublication:
                Size(p, 64);
                ReplayFormat.Require(e.Phase is ReplayPhase.BeforeUpdate or ReplayPhase.Packet or ReplayPhase.LocalInput &&
                    ReplayFormat.U64(p) <= e.Sequence && HasFacet(ReplayFormat.U32(p, 12)), "publication boundary");
                ReplayFormat.Require(Enum.IsDefined((ReplayPublicationKind)ReplayFormat.U32(p, 28)), "publication registry"); break;
            case ReplayEventKind.PresentationDecision:
                Size(p, 24); ReplayFormat.Require(Enum.IsDefined((ReplayPresentationKind)ReplayFormat.U32(p)) && ReplayFormat.U64(p, 8) < e.Sequence, "presentation registry/cause"); break;
            case ReplayEventKind.StateCheckpointHash:
                Size(p, 328); ReplayFormat.Require(ReplayFormat.U64(p) == e.FrameId && e.Phase is ReplayPhase.Draw or ReplayPhase.FrameEnd, "state hash frame"); break;
            case ReplayEventKind.CheckpointBegin:
                Size(p, 40); ReplayFormat.Require(_closed && _checkpoint == null, "checkpoint boundary");
                var begin = e.CheckpointBegin;
                ReplayFormat.Require(begin.Id > 0 && begin.NextSequence > e.Sequence && begin.NextFrameId >= e.FrameId && begin.SemanticSchema == 1 &&
                    begin.PartCount >= 10 && begin.PartCount <= limits.MaxCheckpointBytes && begin.TotalBytes > 0 && begin.TotalBytes <= limits.MaxCheckpointBytes &&
                    ReplayFormat.U16(p, 34) == 0 && ReplayFormat.U32(p, 36) == 0, "checkpoint schema/limits/cursor");
                _checkpoint = begin; _partCount = _partBytes = _sections = 0; _lastSection = 0;
                _checkpointEntry = new(ReplayIndexKind.Checkpoint, Epoch, e.FrameId, e.Sequence, blockOffset, eventOffset);
                _checkpointHash.GetHashAndReset(); break;
            case ReplayEventKind.CheckpointPart:
                ReplayFormat.Require(_checkpoint != null && p.Length > 16, "orphan/empty checkpoint part");
                var part = e.CheckpointPart;
                ReplayFormat.Require(part.Id == _checkpoint!.Value.Id && part.Ordinal == _partCount && _partCount < _checkpoint.Value.PartCount &&
                    Enum.IsDefined(part.Section) && part.SectionSchema == 1 && (ushort)part.Section >= _lastSection &&
                    part.Data.Length <= _checkpoint.Value.TotalBytes - _partBytes, "checkpoint part schema/order/size");
                _checkpointHash.AppendData(p); _partBytes += (uint)part.Data.Length; _partCount++;
                _lastSection = (ushort)part.Section; _sections |= 1u << ((int)part.Section - 1); break;
            case ReplayEventKind.CheckpointEnd:
                Size(p, 40); ReplayFormat.Require(_checkpoint != null, "orphan checkpoint end");
                Span<byte> hash = stackalloc byte[32]; _checkpointHash.GetHashAndReset(hash);
                ReplayFormat.Require(e.CheckpointEnd.Id == _checkpoint!.Value.Id && _partCount == _checkpoint.Value.PartCount &&
                    _partBytes == _checkpoint.Value.TotalBytes && _sections == 1023 && e.Sequence < ulong.MaxValue &&
                    _checkpoint.Value.NextSequence > e.Sequence && hash.SequenceEqual(e.CheckpointEnd.Sha256), "checkpoint aggregate/count/coverage/cursor");
                Index.Add(_checkpointEntry, limits); _nextSequence = _checkpoint.Value.NextSequence; _nextFrame = _checkpoint.Value.NextFrameId; _checkpoint = null; break;
            case ReplayEventKind.RngReset:
                Size(p, 48); Phase(e, ReplayPhase.LocalInput);
                ReplayFormat.Require(ReplayFormat.U16(p, 2) == 1 && ReplayFormat.U32(p, 4) == 0 &&
                    HasRng(ReplayFormat.U16(p)) &&
                    (ReplayFormat.U64(p, 16) | ReplayFormat.U64(p, 24) | ReplayFormat.U64(p, 32) | ReplayFormat.U64(p, 40)) != 0, "RNG reset"); break;
            case ReplayEventKind.ClockBoundary:
                Size(p, 16);
                ReplayFormat.Require(ReplayFormat.U16(p, 2) == 1 && ReplayFormat.U32(p, 4) == 0 && HasClock(ReplayFormat.U16(p)), "clock registry"); break;
        }
        Events++; Sequence = e.Sequence; _time = e.TimeUs; _frame = e.FrameId; _phase = e.Phase; _haveFrame = true;
    }
    private bool HasFacet(uint id) { foreach (var f in header.Facets) if (f.Id == id) return true; return false; }
    private bool HasRng(ushort id) { foreach (var r in header.RngStreams) if (r.Id == id) return true; return false; }
    private bool HasClock(ushort id) { foreach (var c in header.Clocks) if (c.Id == id) return true; return false; }
    private void Packet(ReadOnlySpan<byte> bytes, ReplayPacketDirection direction)
    {
        ReplayFormat.Require(bytes.Length > 0 && !ReplayHeader.SecretPacket(bytes[0]) && bytes[0] != 0x8C, "credential/relay packet");
        ReplayPacketDefinition? definition = null;
        foreach (var entry in header.PacketTable) if (entry.Direction == direction && entry.Id == bytes[0]) { definition = entry; break; }
        ReplayFormat.Require(definition != null, "unknown packet table entry");
        ReplayFormat.Require(definition!.Length == -1 ? bytes.Length >= 3 && bytes.Length <= ushort.MaxValue &&
            BinaryPrimitives.ReadUInt16BigEndian(bytes[1..]) == bytes.Length : bytes.Length == definition.Length, "packet framing");
    }
    internal void Complete() => ReplayFormat.Require(Events > 0 && Frames > 0 && _ended && !_active && _closed && _checkpoint == null && _nextSequence == 0, "unfinished world/frame/checkpoint");
    private static void ValidateUtf8(ReadOnlySpan<byte> bytes)
    {
        ReplayFormat.Require(bytes.Length <= 4096, "action text limit");
        try
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                var status = Rune.DecodeFromUtf8(bytes[offset..], out var rune, out int consumed);
                ReplayFormat.Require(status == System.Buffers.OperationStatus.Done && !Rune.IsControl(rune), "action UTF-8"); offset += consumed;
            }
        }
        catch (ArgumentException ex) { throw new InvalidDataException("INVALID_INPUT: action text", ex); }
    }
    private static void Size(ReadOnlySpan<byte> p, int length) => ReplayFormat.Require(p.Length == length, "typed payload size");
    private static void Phase(in ReplayEvent e, ReplayPhase phase) => ReplayFormat.Require(e.Phase == phase, "event phase");
    public void Dispose() => _checkpointHash.Dispose();
}
