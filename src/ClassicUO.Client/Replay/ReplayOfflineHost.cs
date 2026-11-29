// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Network;
using ClassicUO.Utility;
using Uo.Replay;

namespace ClassicUO.Replay;

// ReplaySession owns the asset context and world; this scope owns dispatch and external services.
internal sealed class ReplayOfflineHost : IDisposable
{
    internal static ReplayOfflineHost Active { get; private set; }
    private World _world, _previousWorld;
    private GameCursor _previousCursor;
    private ReplayStaticModels _staticModels;
    private Action _restoreMapCache, _restoreClilocCache;
    private ClassicUO.Utility.Collections.Deque<JournalEntry> _previousJournal;
    private float _previousContainerScale;
    private bool _worldInstalled;
    private readonly Profile _profile;
    private readonly int _maxOutgoing, _maxOutgoingBytes;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private ReplayPacketPolicy _policy;
    private PacketsTable _previousPackets;
    private Profile _previousProfile;
    private GlobalProfile _previousGlobal;
    private string _previousPath;
    private bool _ended, _faulted;
    internal bool IsEnding { get; private set; }
    private ulong _sequence;
    private ulong _targetCause;
    private uint _targetCursor;
    private PendingCallback[] _callbacks;
    private int _callbackSlots;
    private readonly record struct PendingCallback(ReplayCallbackId Kind, uint Subject, ulong Cause);
    private uint _bootstrapSerial;
    internal byte InitialFacet { get; private set; }
    public ReplaySideEffects Effects { get; private set; }
    public World World => _world;
    internal byte PacketId { get; private set; }
    public bool LoginCompleted { get; private set; }
    public int PacketCount { get; private set; }
    public int CallbackCount { get; private set; }

    public ReplayOfflineHost(World world = null, Profile profile = null, int maxOutgoing = 4096, int maxOutgoingBytes = 1048576)
    {
        _world = world;
        _profile = profile ?? new Profile();
        _maxOutgoing = maxOutgoing;
        _maxOutgoingBytes = maxOutgoingBytes;
    }

    public void Begin(ReplayHeader header)
    {
        RequireThread();
        if (UIManager.Gumps.Count != 0 || UIManager.SystemChat != null || UIManager.PopupMenu != null ||
            UIManager.ContextMenu != null || UIManager.KeyboardFocusControl != null ||
            UIManager.MouseOverControl != null || UIManager.DraggingControl != null)
            throw new InvalidOperationException("Replay requires an empty UI model context");
        if ((_world != null && ReferenceEquals(_world, Client.Game?.UO?.World)) ||
            ReferenceEquals(_profile, ProfileManager.CurrentProfile))
            throw new InvalidOperationException("Replay requires independently owned world and profile models");
        if (Active != null || _policy != null || _ended || Client.Game == null || Client.Game.Scene != null ||
            _world?.Player != null || _world?.Items.Count > 0 || _world?.Mobiles.Count > 0 ||
            Client.Game.UO.World?.Player != null || Client.Game.UO.World?.Items.Count > 0 || Client.Game.UO.World?.Mobiles.Count > 0 ||
            _world?.UoAssist.HasExternalWindow == true || Client.Game.UO.World?.UoAssist.HasExternalWindow == true || NetClient.Socket.IsConnected)
            throw new InvalidOperationException("Replay requires one empty offline session and an initialized asset context");
        var version = header.WireVersion;
        if (version.Major > 255 || version.Minor > 255 || version.Build > 255 || version.Revision > 255 ||
            (uint)Client.Game.UO.Version != ((uint)version.Major << 24 | (uint)version.Minor << 16 | (uint)version.Build << 8 | version.Revision))
            throw new InvalidDataException("INVALID_INPUT: production wire version mismatch");
        var policy = new ReplayPacketPolicy(header, new PacketsTable(Client.Game.UO.Version));
        ReplayRngStream rng = null;
        foreach (var stream in header.RngStreams ?? Array.Empty<ReplayRngStream>())
        {
            if (stream.Id != 0) continue;
            if (rng != null) throw new InvalidDataException("INVALID_INPUT: duplicate main RNG stream");
            rng = stream;
        }
        if (rng == null || rng.Algorithm != "xoshiro256ss" || rng.Version != 1 || (rng.S0 | rng.S1 | rng.S2 | rng.S3) == 0)
            throw new InvalidDataException("UNSUPPORTED_INPUT: main RNG stream 0 requires xoshiro256ss version 1 and nonzero state");
        var effects = new ReplaySideEffects(_maxOutgoing, _maxOutgoingBytes);
        _previousPackets = NetClient.Socket.PacketsTable;
        _previousProfile = ProfileManager.CurrentProfile;
        _previousGlobal = ProfileManager.GlobalProfile;
        _previousPath = ProfileManager.ProfilePath;
        _previousContainerScale = Game.Managers.UIManager.ContainerScale;
        _bootstrapSerial = header.Bootstrap.PlayerSerial;
        InitialFacet = header.Bootstrap.Facet;
        _policy = policy;
        Effects = effects;
        _callbacks = new PendingCallback[1024];
        Active = this;
        try
        {
            _restoreMapCache = Client.Game.UO.FileManager.Maps.IsolateRuntimeCaches();
            _restoreClilocCache = Client.Game.UO.FileManager.Clilocs.IsolateRuntimeCaches();
            _staticModels = new ReplayStaticModels(rng);
            _previousJournal = JournalManager.SwapReplayEntries(
                new ClassicUO.Utility.Collections.Deque<JournalEntry>(Constants.MAX_JOURNAL_HISTORY_COUNT));
            ProfileManager.InstallReplayProfile(_profile, new GlobalProfile(), null);
            _previousPackets = NetClient.Socket.SetReplayPacketTable(new PacketsTable(Client.Game.UO.Version));
            _world ??= new World();
            _world.ContainerManager.BuildContainerFile(false);
            (_previousWorld, _previousCursor) = Client.Game.UO.SwapReplayContext(_world, new GameCursor(_world));
            _worldInstalled = true;
            Game.Managers.UIManager.ContainerScale = _profile.ContainersScale / 100f;
            PacketHandlers.Handler.ResetReplayState();
            var scene = new GameScene(_world);
            Client.Game.SetScene(scene);
            scene.Camera.Bounds = new Microsoft.Xna.Framework.Rectangle(0, 0,
                checked((int)header.Geometry.Width), checked((int)header.Geometry.Height));
            scene.Camera.Zoom = BitConverter.UInt32BitsToSingle(header.Geometry.ZoomBits);
        }
        catch
        {
            End();
            throw;
        }
    }

    public void Dispatch(ReadOnlySpan<byte> packet, ulong sequence)
    {
        RequireActive();
        _policy.Validate(packet);
        if (packet[0] == 0x24 && _profile.GridLootType is 1 or 2 &&
            _world.FindItem(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(1, 4)))?.IsCorpse == true)
            throw new InvalidDataException("UNSUPPORTED_INPUT: packet 0x24/grid-loot");
        if (sequence <= _sequence) throw new InvalidDataException("INVALID_INPUT: replay sequence regression");
        if (packet[0] == 0x1B && (_world.Player != null || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(1, 4)) != _bootstrapSerial))
            throw new InvalidDataException("INVALID_INPUT: entry/bootstrap identity");
        _sequence = sequence;
        Effects.CauseSequence = sequence;
        PacketId = packet[0];
        try
        {
            PacketHandlers.Handler.DispatchDecoded(_world, packet, _policy.HeaderOffset(packet[0]));
            if (packet[0] == 0x6C)
            {
                _targetCause = _world.TargetManager.IsTargeting ? sequence : 0;
                _targetCursor = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(2, 4));
            }
            PacketCount++;
        }
        catch (Exception ex)
        {
            _faulted = true;
            if (ex is InvalidDataException && (ex.Message.StartsWith("UNSUPPORTED_INPUT:", StringComparison.Ordinal) ||
                ex.Message.StartsWith("INCOMPLETE:", StringComparison.Ordinal)))
                throw new InvalidDataException($"{ex.Message}; packet 0x{packet[0]:X2}, sequence {sequence}", ex);
            throw new InvalidDataException($"INVALID_INPUT: handler 0x{packet[0]:X2} failed at sequence {sequence}", ex);
        }
    }

    internal void CompleteLogin(World world)
    {
        RequireActive();
        if (world != _world || !world.InGame || LoginCompleted)
            throw new InvalidDataException("INVALID_INPUT: 0x55 outside clean world entry");
        GameActions.RequestMobileStatus(world, world.Player);
        NetClient.Socket.Send_OpenChat("");
        NetClient.Socket.Send_SkillsRequest(world.Player);
        if (Client.Game.UO.Version >= ClientVersion.CV_306E) NetClient.Socket.Send_ClientType();
        if (Client.Game.UO.Version >= ClientVersion.CV_305D) NetClient.Socket.Send_ClientViewRange(world.ClientViewRange);
        RegisterAutomatic(ReplayCallbackId.LoginDoubleClick, world.Player.Serial);
        Client.Game.GetScene<GameScene>().AttachReplayMessages();
        LoginCompleted = true;
    }

    public void ApplyAutomatic(in ReplayAction action, ulong sequence, ReadOnlySpan<byte> data = default)
    {
        RequireActive();
        if (sequence <= _sequence || action.Kind != ReplayActionKind.AutomaticCallback || action.Origin != ReplayActionOrigin.Automatic ||
            action.CauseSequence == 0 || action.CauseSequence >= sequence)
            throw new InvalidDataException("UNSUPPORTED_INPUT: unregistered or consumed automatic callback/cause");
        if (action.Callback == ReplayCallbackId.TargetResponse)
        {
            if (_targetCause != action.CauseSequence || !_world.TargetManager.IsTargeting || action.A != _targetCursor ||
                action.Flags > 2 || data.Length != 4 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data) > ushort.MaxValue ||
                action.B is < int.MinValue or > int.MaxValue || action.C is < int.MinValue or > int.MaxValue || action.D is < int.MinValue or > int.MaxValue)
                throw new InvalidDataException("UNSUPPORTED_INPUT: target callback identity/cause");
            if (action.Flags == 1 && (action.B is < 0 or > ushort.MaxValue || action.C is < 0 or > ushort.MaxValue || action.D is < short.MinValue or > short.MaxValue))
                throw new InvalidDataException("UNSUPPORTED_INPUT: target coordinates");
            _targetCause = 0;
        }
        else if (action.Callback == ReplayCallbackId.GumpResponse)
        {
            Effects.ValidateGumpResponse(action, data);
        }
        else
        {
            if (action.Callback is not (ReplayCallbackId.LoginDoubleClick or ReplayCallbackId.AutoOpen) || !data.IsEmpty ||
                action.Flags != 0 || action.A != 0 || action.B != 0 || action.C != 0 || action.D != 0)
                throw new InvalidDataException("UNSUPPORTED_INPUT: automatic callback schema");
            int slot = 0;
            for (; slot < _callbackSlots; slot++)
                if (_callbacks[slot] == new PendingCallback(action.Callback, action.Subject, action.CauseSequence)) break;
            if (slot == _callbackSlots) throw new InvalidDataException("UNSUPPORTED_INPUT: unregistered or consumed automatic callback/cause");
            _callbacks[slot] = default;
        }
        _sequence = sequence;
        Effects.CauseSequence = sequence;
        try
        {
            if (action.Callback == ReplayCallbackId.GumpResponse) Effects.RespondGump(action, data);
            else if (action.Callback == ReplayCallbackId.TargetResponse)
            {
                if (action.Flags == 0) _world.TargetManager.Target(action.Subject);
                else if (action.Flags == 1) _world.TargetManager.Target((ushort)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data),
                    (ushort)action.B, (ushort)action.C, (short)action.D);
                else _world.TargetManager.CancelTarget();
            }
            else if (_world.Get(action.Subject) != null)
            {
                // UseItemQueue marks mobile uses with the paperdoll bit; execute its action without the live timer.
                uint serial = SerialHelper.IsMobile(action.Subject) ? action.Subject | 0x80000000 : action.Subject;
                GameActions.DoubleClick(_world, serial);
            }
            CallbackCount++;
        }
        catch
        {
            _faulted = true;
            throw;
        }
    }

    internal void RegisterAutomatic(ReplayCallbackId kind, uint subject)
    {
        RequireActive();
        if (_world.Get(subject) == null || Effects.CauseSequence == 0)
            throw new InvalidDataException("UNSUPPORTED_INPUT: automatic callback without live subject/cause");
        int empty = -1;
        for (int i = 0; i < _callbackSlots; i++)
        {
            if (_callbacks[i].Kind == kind && _callbacks[i].Subject == subject) return;
            if (_callbacks[i].Kind == ReplayCallbackId.None) empty = i;
        }
        if (empty < 0)
        {
            if (_callbackSlots == 1024) throw new InvalidDataException("INCOMPLETE: automatic callback capacity");
            empty = _callbackSlots++;
        }
        _callbacks[empty] = new PendingCallback(kind, subject, Effects.CauseSequence);
    }

    public void BeginClientAction(ulong sequence)
    {
        RequireActive();
        if (sequence <= _sequence) throw new InvalidDataException("INVALID_INPUT: replay client-action sequence regression");
        _sequence = sequence;
        Effects.CauseSequence = sequence;
    }

    internal void WriteReplayState(ReplayCanonicalBuffer bytes)
    {
        RequireActive();
        bytes.Value(_sequence); bytes.Value(_targetCause); bytes.Value(_targetCursor); bytes.Value(LoginCompleted);
        int count = 0;
        for (int i = 0; i < _callbackSlots; i++) if (_callbacks[i].Kind != ReplayCallbackId.None) count++;
        bytes.Value(count);
        for (int i = 0; i < _callbackSlots; i++)
        {
            var callback = _callbacks[i];
            if (callback.Kind == ReplayCallbackId.None) continue;
            bytes.Value((uint)callback.Kind); bytes.Value(callback.Subject); bytes.Value(callback.Cause);
        }
        Effects.WriteReplayState(bytes);
    }

    internal void RequireActive()
    {
        RequireThread();
        if (Active != this || _ended || _faulted && !IsEnding) throw new InvalidDataException("INVALID_INPUT: inactive or failed offline session");
    }

    private void RequireThread()
    {
        if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Replay services require the mutation thread");
    }

    internal void BlockExternal(string service)
    {
        RequireActive();
        throw new InvalidDataException($"UNSUPPORTED_INPUT: external {service} at sequence {_sequence}");
    }

    public void End()
    {
        RequireThread();
        if (_ended) return;
        List<Exception> failures = null;
        void Attempt(Action step)
        {
            try { step(); }
            catch (Exception ex) { (failures ??= new()).Add(ex); }
        }
        if (Active == this)
        {
            try
            {
                IsEnding = true;
                if (_worldInstalled)
                {
                    Attempt(() => _world?.Clear());
                    Attempt(() => Client.Game.SetScene(null));
                    Attempt(() => _world?.ReleasePools());
                }
                if (_staticModels != null) Attempt(() => PacketHandlers.Handler.ResetReplayState());
                if (_previousJournal != null) Attempt(() => JournalManager.SwapReplayEntries(_previousJournal));
                _previousJournal = null;
                Attempt(() => _restoreMapCache?.Invoke());
                Attempt(() => _restoreClilocCache?.Invoke());
                _restoreMapCache = _restoreClilocCache = null;
                Attempt(() => _staticModels?.Dispose());
                _staticModels = null;
                // Detach and reset while the offline interception still owns all globals.
                Attempt(() => ProfileManager.InstallReplayProfile(_previousProfile, _previousGlobal, _previousPath));
                Attempt(() => NetClient.Socket.SetReplayPacketTable(_previousPackets));
                if (_worldInstalled) Attempt(() => Client.Game.UO.SwapReplayContext(_previousWorld, _previousCursor));
                Attempt(() => UIManager.ContainerScale = _previousContainerScale);
            }
            finally
            {
                Active = null;
                _callbacks = null;
                _ended = true;
            }
        }
        _ended = true;
        if (failures?.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures != null) throw new AggregateException("Replay teardown failed", failures);
    }

    public void Dispose()
    {
        RequireThread();
        try { End(); }
        finally { Effects?.Dispose(); }
    }
}
#endif
