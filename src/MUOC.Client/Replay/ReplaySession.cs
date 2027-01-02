#if MUOC_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Threading;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using Uo.Replay;

namespace MUOC.Replay;

// Device resources may persist, but every world reference must be retired after its lease is revoked.
internal interface IReplayArmParticipant
{
    void Begin(ReplaySession session, ReplayEpochLease lease);
    void Retire();
}

internal sealed record ReplayArmOptions(ReplaySceneManifest Manifest, ReplayVariantPolicy Policy,
    SnapshotSelector Selector, ulong SessionGeneration, Func<Stream> OpenSource,
    IReadOnlyList<ReplayTimelineEntry> RequiredTimeline)
{
    // T6 supplies actual historical draw execution. A missing driver is an error, never a fabricated draw.
    internal Action<ReplaySession, ReplaySchedule> Draw { get; init; }
    internal Func<ReplaySession, ReplaySchedule, bool> Prepare { get; init; }
    internal bool CaptureSourceCheckpoints { get; init; }
    internal IReplayArmParticipant Participant { get; init; }
    // Parity references belong to the reviewed transformed lineage, never to a digest computed during this replay.
    internal IReadOnlyDictionary<ulong, ReplayInputDigest> CheckpointExpectations { get; init; }
}

internal sealed class ReplaySession : IDisposable
{
    private static long _nextIdentity;
    internal static ReplaySession Active { get; private set; }
    private readonly ulong _identity = checked((ulong)Interlocked.Increment(ref _nextIdentity));
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private ReplayArmOptions _options;
    private ReplayHeader _header;
    private ReplayHeader _recorded; // _header with the settings as they are in the recording: a setting action names its place there
    private ReplayOfflineHost _host;
    private ReplayClock _clock;
    private ReplayMapSchedule _maps;
    private ReplayResetAudit _reset;
    private ReplayOutgoingAudit _outgoing;
    private ReplayClientActions _actions;
    private ReplaySemanticState _semantic;
    private ReplayVisualControls _visual;
    private ReplayScheduleCheck _checker;
    private ReplayEpoch _epoch;
    private ReplayReader _reader;
    private MemoryStream _source;
    private ReplayTimelineEntry[] _timeline;
    private ReplayHash[] _payloadHashes;
    private byte[] _scratch, _inputPayload;
    private int _cursor, _readerCursor;
    private IReplayArmParticipant _participant;
    private Dictionary<ulong, (SnapshotSelector Selector, ulong TimeUs)> _frameSelectors;
    private bool _drawing, _pendingUpdate, _selectionVerified;
    private ulong _generation, _cameraGeneration, _sequence, _frame, _time;
    private bool _begun, _drawn, _closed, _disposed;
    internal World World => _host?.World;
    internal ReplayEpochLease Lease { get { RequireActive(); return _epoch.Acquire(); } }
    internal ReplayArmSettings Arm { get; private set; }
    internal ReplayFrameToken FrameToken { get; private set; }
    internal ReplayMapSchedule Maps => _maps;
    internal ReplayClock Clock => _clock;
    internal ReplayClientActions Actions => _actions;
    internal ReplaySetting[] RecordedSettings => _recorded.Settings;
    internal ReplaySceneManifest Manifest => _options.Manifest;
    internal ReplayVisualControls Visuals => _visual;

    internal void Reset(ReplayHeader header, ReplayArmOptions options)
    {
        RequireThread();
        if (_disposed) throw new ObjectDisposedException(nameof(ReplaySession));
        if (Settings.GlobalSettings?.ReplaySchedule != true)
            throw new InvalidOperationException("ReplaySession requires replay_schedule=true");
        ReplayAdmission.Require(options != null && options.SessionGeneration > _generation && options.SessionGeneration <= uint.MaxValue &&
            _identity <= uint.MaxValue, "fresh session generation required");
        Retire();
        try
        {
            ReplayResetAudit.RequireDetached();
            ReplayAdmission.Require(Active == null && options.OpenSource != null && options.Manifest != null, "session/source ownership");
            _generation = options.SessionGeneration;
            _header = ReplayAdmission.CopyHeader(header);
            ReplayAdmission.ValidateIdentity(_header, options.Manifest.Header);
            _options = options;
            _timeline = options.RequiredTimeline?.ToArray();
            ReplayAdmission.Require(_timeline?.Length > 0, "missing timeline declaration");
            using (var input = options.OpenSource())
            {
                ReplayAdmission.Require(input != null && input.CanRead && input.CanSeek && input.Position == 0 && input.Length <= 268435456,
                    "bounded immutable source required");
                _source = new MemoryStream(checked((int)input.Length));
                input.CopyTo(_source);
            }
            _source.Position = 0;
            ReplayAdmission.ValidateSource(_source, options.Selector, _header, _timeline, Generation, 1, options.Manifest);
            _source.Position = 0;
            _reader = ReplayReader.Open(_source, new());
            _recorded = _header with { Settings = _reader.Header.Settings };
            var overrides = ReplayAdmission.CaptureEnvironmentOverrides();
            // This checker observes scalar clock writes; every other environment override still reaches T2 admission.
            Arm = ReplayAdmission.Resolve(_header, options.Policy, options.Selector,
                inheritedOverrides: overrides.Where(v => v.Key != "MUOC_REPLAY_SCHEDULE_CHECK").ToArray());
            var settings = ReplayRuntimeSettings.Settings(Arm.Settings);
            settings.Language = _header.Language;
            string loadedLanguage = Client.Game.UO.FileManager.Clilocs.Language;
            ReplayAdmission.Require(string.IsNullOrEmpty(loadedLanguage) || string.Equals(loadedLanguage, _header.Language, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(loadedLanguage, "enu", StringComparison.OrdinalIgnoreCase), "loaded cliloc language differs from source");
            var profile = ReplayRuntimeSettings.Profile(Arm.Profile);
            Arm.ValidateObserved(ReplayAdmission.CaptureSettings(settings), ReplayAdmission.CaptureProfile(profile));
            _payloadHashes = new ReplayHash[_timeline.Length];
            for (int i = 0; i < _timeline.Length; i++)
            {
                byte[] hash = Convert.FromHexString(_timeline[i].PayloadSha256);
                ReplayAdmission.Require(hash.Length == 32, "timeline hash");
                _payloadHashes[i] = ReplayHash.Read(hash);
            }
            _frameSelectors = new Dictionary<ulong, (SnapshotSelector, ulong)>();
            foreach (var boundary in _timeline)
                if (boundary.Kind == ReplayEventKind.FrameEnd)
                    _frameSelectors.Add(boundary.FrameId, (options.Selector with { Epoch = _reader.Index.Entries.First(v => v.Kind == ReplayIndexKind.Frame && v.Sequence == boundary.Sequence).Epoch, FrameId = boundary.FrameId, LastSequence = boundary.Sequence }, boundary.TimeUs));
            _scratch = new byte[1048576]; _inputPayload = new byte[1048576];
            _cursor = _readerCursor = 0; _sequence = _frame = 0; _time = _header.InitialTimeUs; _cameraGeneration = 1;
            _begun = _drawn = _closed = _pendingUpdate = _selectionVerified = false;
            FrameToken = default;
            _reset = new ReplayResetAudit(settings, profile);
            _clock = new ReplayClock(_header, ReplayClockMode.Replay);
            _host = new ReplayOfflineHost(new World { WarmupDone = true }, profile);
            _host.Begin(_header);
            _actions = new ReplayClientActions(_host, _recorded, Arm.Policy.Geometry, Arm.Policy.Tier);
            _visual = new ReplayVisualControls(World, _actions, Arm.Policy.Mode == ReplayPlaybackMode.Parity ? Arm.Policy.FreezePolicy : ReplayFreezePolicy.None);
            _checker = new ReplayScheduleCheck(_header.InitialTimeUs, Environment.GetEnvironmentVariable("MUOC_REPLAY_SCHEDULE_CHECK") == "1", true);
            _epoch = new ReplayEpoch(_reader.Index.Entries.First(v => v.Kind == ReplayIndexKind.Frame).Epoch, Generation);
            _outgoing = new ReplayOutgoingAudit(_host, _epoch.Acquire());
            _maps = new ReplayMapSchedule(options.Manifest, World);
            Active = this;
            _semantic = new ReplaySemanticState(this, options.CaptureSourceCheckpoints || _timeline.Any(e => e.Kind == ReplayEventKind.StateCheckpointHash));
            _participant = options.Participant;
            _participant?.Begin(this, _epoch.Acquire());
            _actions.ObserveWorld(); _semantic.ObserveEffects();
        }
        catch (Exception error) { Fail(error); }
    }

    private ulong Generation => (_identity << 32) | _generation;

    internal void Apply(in ReplayEvent source)
    {
        RequireActive();
        try
        {
            ReplayAdmission.Require(source.Payload.Length <= _inputPayload.Length, "event payload capacity");
            source.Payload.CopyTo(_inputPayload);
            var committed = new ReplayEvent(source.Kind, source.Sequence, source.TimeUs, source.FrameId, source.Phase,
                _inputPayload.AsSpan(0, source.Payload.Length), source.Schema, source.Optional);
            ValidateNext(committed);
            var e = Arm.Policy.Transform(committed, _scratch, _recorded.Settings);
            if (_pendingUpdate && e.Phase >= ReplayPhase.LocalInput) FlushUpdate();
            _selectionVerified = false;
            _clock.Latch(e.TimeUs);
            _maps.SetBoundary(e.Sequence);
            if (!_begun || e.FrameId != _frame)
            {
                _closed = _drawn = false; _frame = e.FrameId;
                _visual.BeginFrame(e.FrameId);
            }
            _sequence = e.Sequence; _time = e.TimeUs;
            switch (e.Kind)
            {
                case ReplayEventKind.BeginWorld:
                    ReplayAdmission.Require(!_begun && e.World.Epoch == _epoch.Id, "world epoch boundary");
                    ReplayAdmission.Require(e.World.Features <= uint.MaxValue && _header.ServerFeatures <= uint.MaxValue && _header.Bootstrap.Season <= 5 && _header.Bootstrap.Light <= 31,
                        "unsupported bootstrap features/season/light");
                    _begun = true;
                    World.ClientLockedFeatures.SetFlags((LockedFeatureFlags)e.World.Features);
                    // 0 in a recording from before the field was used: the flags stay as a new world has them
                    if (_header.ServerFeatures != 0) World.ClientFeatures.SetFlags((CharacterListFlags)_header.ServerFeatures);
                    if (_header.Provenance == ReplayProvenance.Normalized) World.MapIndex = _header.Bootstrap.Facet;
                    World.UpdateSeasonGraphics((Season)_header.Bootstrap.Season);
                    World.Light.RealOverall = World.Light.Overall = _header.Bootstrap.Light;
                    break;
                case ReplayEventKind.ServerPacket:
                    _host.Dispatch(e.ServerPacket.Bytes, e.Sequence);
                    break;
                case ReplayEventKind.OutgoingPacket: _outgoing.Match(e); break;
                case ReplayEventKind.SemanticPublication: _maps.Apply(e); break;
                case ReplayEventKind.Update:
                    _clock.Schedule(e.Kind, e.Schedule);
                    ReplayAdmission.Require(!_pendingUpdate, "uncompleted previous update");
                    _pendingUpdate = true;
                    break;
                case ReplayEventKind.DrawBoundary:
                    _visual.RequireDraw(e.Schedule, _header.Provenance == ReplayProvenance.Exact);
                    _clock.Schedule(e.Kind, e.Schedule);
                    if (e.Schedule.Skipped)
                    {
                        _visual.SkipDraw(e.Schedule.ElapsedUs);
                        Client.Game.GetScene<GameScene>().OnDrawSkipped(e.Schedule.ElapsedUs / 1000.0);
                    }
                    else
                    {
                        ReplayAdmission.Require(_header.Provenance != ReplayProvenance.Exact || Settings.GlobalSettings.FadeTimeBased,
                            "UNSUPPORTED_INPUT: exact alpha cadence requires a pinned time-based policy; source display pacing is not recorded");
                        ReplayAdmission.Require(_options.Draw != null && _options.Prepare != null, "historical draw requires a render host and resource preparer");
                        ReplayAdmission.Require(_frameSelectors.TryGetValue(e.FrameId, out var declaration), "draw without an admitted FrameEnd");
                        FrameToken = ReplayFrameToken.From(declaration.Selector, declaration.TimeUs, Generation, _cameraGeneration);
                        _drawing = true;
                        try
                        {
                            var before = _semantic.Capture();
                            if (!_options.Prepare(this, e.Schedule)) throw new InvalidDataException("INCOMPLETE: historical draw resources are not ready");
                            ReplayAdmission.Require(before == _semantic.Capture(), "resource preparation advanced semantic state");
                            _options.Draw(this, e.Schedule);
                        }
                        finally { _drawing = false; }
                    }
                    _drawn = true;
                    break;
                case ReplayEventKind.PresentationDecision:
                    ReplayAdmission.Require(!_drawn, "late presentation decision");
                    _visual.Observe(e);
                    break;
                case ReplayEventKind.VisualControl:
                    _visual.Apply(e.VisualControl);
                    break;
                case ReplayEventKind.FrameEnd:
                    _outgoing.RequireComplete(); _closed = true;
                    break;
                case ReplayEventKind.EndWorld:
                    _outgoing.RequireComplete();
                    if (_cursor + 1 < _timeline.Length && _timeline[_cursor + 1].Kind == ReplayEventKind.BeginWorld)
                    {
                        BeginNextEpoch();
                        break;
                    }
                    Retire();
                    return;
                case ReplayEventKind.ClientAction:
                    _actions.Apply(e);
                    _cameraGeneration = _actions.CameraGeneration;
                    break;
                case ReplayEventKind.RngReset:
                    var rng = e.RngReset;
                    ReplayAdmission.Require(rng.StreamId == 0 && rng.Schema == 1, "unregistered RNG reset stream");
                    Span<byte> state = stackalloc byte[32];
                    BinaryPrimitives.WriteUInt64LittleEndian(state, rng.S0); BinaryPrimitives.WriteUInt64LittleEndian(state[8..], rng.S1);
                    BinaryPrimitives.WriteUInt64LittleEndian(state[16..], rng.S2); BinaryPrimitives.WriteUInt64LittleEndian(state[24..], rng.S3);
                    MUOC.Utility.RandomHelper.ImportState(state);
                    break;
                case ReplayEventKind.ClockBoundary:
                    ulong value = e.Clock.DomainId == 1 ? _time / 1000 : _time;
                    ReplayAdmission.Require(e.Clock.Value == value, "clock sample differs from latched boundary"); break;
                case ReplayEventKind.StateCheckpointHash:
                    var actual = _semantic.CaptureSourceCheckpoint();
                    if (Arm.Policy.Mode == ReplayPlaybackMode.Exact) ReplayCheckpointHashes.Require(e.StateHash, _frame, actual);
                    else
                    {
                        ReplayAdmission.Require(_options.CheckpointExpectations != null &&
                            _options.CheckpointExpectations.TryGetValue(e.Sequence, out _), "missing transformed checkpoint reference");
                        ReplayCheckpointHashes.Require(_options.CheckpointExpectations[e.Sequence], actual);
                    }
                    break;
                case ReplayEventKind.OptionalDiagnostic: break;
                case ReplayEventKind.SnapshotMarker: break;
                case ReplayEventKind.CheckpointBegin:
                case ReplayEventKind.CheckpointPart:
                case ReplayEventKind.CheckpointEnd: break; // T1 validated the bundle; T13 may later accelerate this prefix.
                default:
                    if (e.Optional && (ushort)e.Kind >= 32768) break;
                    throw new InvalidDataException("UNSUPPORTED_INPUT: event requires its semantic owner: " + e.Kind);
            }
            _actions.ObserveWorld();
            _semantic.ObserveEffects();
            _checker.Observe(e); _checker.RequireConsistent();
            _cursor++;
        }
        catch (Exception error) { Fail(error); }
    }

    private void FlushUpdate()
    {
        Client.Game.GetScene<GameScene>().ReplayUpdate();
        _pendingUpdate = false;
        _actions.ObserveWorld(); _semantic.ObserveEffects();
    }

    private static bool AttachedMetadata(ReplayEventKind kind) => kind is ReplayEventKind.StateCheckpointHash or
        ReplayEventKind.SnapshotMarker or ReplayEventKind.CheckpointBegin or ReplayEventKind.CheckpointPart or ReplayEventKind.CheckpointEnd;

    private void BeginNextEpoch()
    {
        var profile = ProfileManager.CurrentProfile;
        var geometry = _actions.Geometry;
        var tier = _actions.Tier;
        var freeze = _visual.Freeze;
        ulong tileSequence = MUOC.Game.Map.TileOrder.NextSeq;
        Span<byte> state = stackalloc byte[32]; MUOC.Utility.RandomHelper.ExportState(state);
        var streams = (ReplayRngStream[])_header.RngStreams.Clone();
        // Preserve replay words before host teardown restores the exact prior live thread state.
        for (int i = 0; i < streams.Length; i++)
            if (streams[i].Id == 0) streams[i] = streams[i] with
            {
                S0 = BinaryPrimitives.ReadUInt64LittleEndian(state), S1 = BinaryPrimitives.ReadUInt64LittleEndian(state[8..]),
                S2 = BinaryPrimitives.ReadUInt64LittleEndian(state[16..]), S3 = BinaryPrimitives.ReadUInt64LittleEndian(state[24..])
            };
        ulong nextEpoch = _reader.Index.Entries.First(v => v.Kind == ReplayIndexKind.Frame && v.Sequence > _sequence).Epoch;
        RetireWorld();
        _host = new ReplayOfflineHost(new World { WarmupDone = true }, profile);
        _host.Begin(_header with { RngStreams = streams });
        MUOC.Game.Map.TileOrder.NextSeq = tileSequence;
        _actions = new ReplayClientActions(_host, _recorded, new(geometry.CameraX, geometry.CameraY, geometry.CameraZ,
            geometry.Width, geometry.Height, geometry.ZoomBits, geometry.DpiBits), tier);
        _visual = new ReplayVisualControls(World, _actions, freeze);
        _epoch = new ReplayEpoch(nextEpoch, Generation);
        _outgoing = new ReplayOutgoingAudit(_host, _epoch.Acquire());
        _maps = new ReplayMapSchedule(_options.Manifest, World);
        _semantic = new ReplaySemanticState(this, _options.CaptureSourceCheckpoints || _timeline.Any(e => e.Kind == ReplayEventKind.StateCheckpointHash));
        _begun = _drawn = _closed = _pendingUpdate = _selectionVerified = false;
        _cameraGeneration = _actions.CameraGeneration;
        FrameToken = default;
        _participant = _options.Participant; _participant?.Begin(this, _epoch.Acquire());
    }

    private void RetireWorld()
    {
        List<Exception> errors = null;
        void Attempt(Action action) { try { action(); } catch (Exception error) { (errors ??= new()).Add(error); } }
        Attempt(() => _epoch?.Dispose()); _epoch = null;
        Attempt(() => _participant?.Retire()); _participant = null;
        Attempt(() => _outgoing?.Dispose()); _outgoing = null;
        Attempt(() => _semantic?.Dispose()); _semantic = null;
        Attempt(() => _visual?.Dispose()); _visual = null;
        Attempt(() => _maps?.Dispose()); _maps = null;
        Attempt(() => _host?.Dispose()); _host = null;
        _actions = null;
        if (errors?.Count == 1) ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors != null) throw new AggregateException("World epoch teardown failed", errors);
    }

    private void ValidateNext(in ReplayEvent e)
    {
        ReplayAdmission.Require(_cursor < _timeline.Length, "event outside admitted transcript");
        var expected = _timeline[_cursor];
        Span<byte> hash = stackalloc byte[32]; SHA256.HashData(e.Payload, hash);
        ReplayAdmission.Require(expected.Sequence == e.Sequence && expected.TimeUs == e.TimeUs && expected.FrameId == e.FrameId &&
            expected.Kind == e.Kind && expected.Schema == e.Schema && expected.Optional == e.Optional && expected.Phase == e.Phase &&
            _payloadHashes[_cursor] == ReplayHash.Read(hash), "event differs from admitted timeline");
    }

    internal ReplayFrameToken Reach(in SnapshotSelector selector)
    {
        RequireActive();
        try
        {
            ReplayAdmission.Require(selector == _options.Selector, "selector differs from admitted source boundary");
            if (_selectionVerified) return FrameToken;
            // Apply accepts caller-owned event views. Advance the immutable source reader past that verified prefix.
            while (_readerCursor < _cursor)
            {
                ReplayAdmission.Require(_reader.ReadNext(out _), "prefix reader synchronization");
                _readerCursor++;
            }
            ReplayAdmission.Require(_sequence <= selector.LastSequence || _frame == selector.FrameId && _closed, "selector precedes applied prefix");
            while (!_closed || _sequence < selector.LastSequence)
            {
                ReplayAdmission.Require(_reader.ReadNext(out var e), "prefix ended before selector");
                _readerCursor++;
                Apply(e);
            }
            ReplayAdmission.Require(_begun && _drawn && _frame == selector.FrameId && _epoch.Id == selector.Epoch,
                "selector is not a completed drawn frame");
            while (_cursor < _timeline.Length && _timeline[_cursor].FrameId == selector.FrameId && AttachedMetadata(_timeline[_cursor].Kind))
            {
                ReplayAdmission.Require(_reader.ReadNext(out var attached), "missing attached frame metadata");
                _readerCursor++; Apply(attached);
            }
            _selectionVerified = true;
            FrameToken = ReplayFrameToken.From(selector, _frameSelectors[selector.FrameId].TimeUs, Generation, _cameraGeneration);
            return FrameToken;
        }
        catch (Exception error) { Fail(error); return default; }
    }

    internal void RequireFrame(in ReplayFrameToken token)
    {
        RequireActive();
        ReplayAdmission.Require((_drawing || _selectionVerified) && token == FrameToken && token.SessionGeneration == Generation &&
            token.CameraGeneration == _cameraGeneration && token.LastSequence == _frameSelectors[_frame].Selector.LastSequence, "stale frame token");
    }

    // A logical frame token alone is not proof of a submitted device target. T6 also supplies its native receipt.
    internal void RequireScoredFrame(in ReplayFrameToken token)
    {
        RequireFrame(token);
        ReplayAdmission.Require(_selectionVerified && !_visual.Skipped && !_visual.Held && _visual.Ready, "provisional/skipped/held/unready frame is not a scoring anchor");
    }

    internal ReplayInputDigest CaptureInput()
    {
        RequireActive();
        try { return _semantic.Capture(); }
        catch (Exception error) { Fail(error); return default; }
    }

    internal ReplayInputDigest CaptureSourceCheckpoint()
    {
        RequireActive();
        try { return _semantic.CaptureSourceCheckpoint(); }
        catch (Exception error) { Fail(error); return default; }
    }

    internal void WriteVisualHistory(ReplayCanonicalBuffer bytes)
    {
        bytes.Value(_pendingUpdate);
        _visual.WriteReplayState(bytes);
    }

    internal void WriteHostState(ReplayCanonicalBuffer bytes) => _host.WriteReplayState(bytes);

    private void RequireThread()
    {
        if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("ReplaySession requires the mutation thread");
    }

    private void RequireActive()
    {
        RequireThread();
        if (_disposed || Active != this || _epoch == null) throw new ObjectDisposedException(nameof(ReplaySession));
        _epoch.RequireCurrent(); _maps.RequireValid();
    }

    private void Fail(Exception original)
    {
        try { Retire(); }
        catch (Exception cleanup) { throw new AggregateException("Replay failed and teardown reported errors", original, cleanup); }
        ExceptionDispatchInfo.Capture(original).Throw();
    }

    private void Retire()
    {
        RequireThread();
        List<Exception> errors = null;
        void Attempt(Action action) { try { action(); } catch (Exception error) { (errors ??= new()).Add(error); } }
        // Retire worker authority before any owner is detached or returned to a pool.
        if (Active == this) Active = null;
        Attempt(RetireWorld);
        Attempt(() => _checker?.Summary()); _checker = null;
        Attempt(() => _clock?.Dispose()); _clock = null;
        Attempt(() => _reset?.Dispose()); _reset = null;
        Attempt(() => _reader?.Dispose()); _reader = null;
        Attempt(() => _source?.Dispose()); _source = null;
        _drawing = false; _frameSelectors = null;
        _scratch = _inputPayload = null; _payloadHashes = null; _timeline = null; _options = null; _header = _recorded = null; Arm = null; FrameToken = default;
        if (errors?.Count == 1) ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors != null) throw new AggregateException("Replay teardown failed", errors);
    }

    public void Dispose()
    {
        RequireThread();
        if (_disposed) return;
        try { Retire(); }
        finally { _disposed = true; }
    }
}
#endif
