#if MUOC_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Map;
using MUOC.Network;
using MUOC.Replay;
using MUOC.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;

namespace MUOC.UnitTests.Replay;

public sealed partial class ReplaySessionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScheduleActivationRequiresTheStartupSwitch(bool enabled)
    {
        using var fixture = new SessionFixture();
        var recording = Recording();
        Settings.GlobalSettings.ReplaySchedule = enabled;
        using var session = new ReplaySession();
        if (enabled)
        {
            session.Reset(recording.Header, recording.Options(1));
            var token = session.Reach(recording.Selector);
            Assert.Equal(1000UL, token.TimeUs);
            Assert.Equal((ushort)100, session.World.Player.X);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => session.Reset(recording.Header, recording.Options(1)));
            Assert.Null(ReplayOfflineHost.Active);
            Assert.Null(ReplayClock.Active);
        }
    }

    [Fact]
    public void MissingSemanticReadyObservationRejected()
    {
        using var fixture = new SessionFixture();
        var recording = Recording(ready: false);
        using var session = new ReplaySession();
        session.Reset(recording.Header, recording.Options(1));
        var error = Assert.Throws<InvalidDataException>(() => session.Reach(recording.Selector));
        Assert.Contains("semantic-ready", error.Message);
        Assert.Null(ReplayOfflineHost.Active);
        Assert.Null(ReplayClock.Active);
    }

    [Fact]
    public void PrefixReachRejectsChangedTranscriptBeforeInstallingWorld()
    {
        using var fixture = new SessionFixture();
        var recording = Recording();
        var required = recording.Timeline.ToArray();
        required[1] = required[1] with { PayloadSha256 = new string('0', 64) };
        using var session = new ReplaySession();
        Assert.Throws<InvalidDataException>(() => session.Reset(recording.Header, recording.Options(1) with { RequiredTimeline = required }));
        Assert.Null(ReplayOfflineHost.Active);
    }

    [Fact]
    public void RepeatedReachRetiresTokensAndEpochLeases()
    {
        using var fixture = new SessionFixture();
        var recording = Recording();
        using var session = new ReplaySession();
        session.Reset(recording.Header, recording.Options(1));
        var first = session.Reach(recording.Selector);
        var lease = session.Lease;
        session.Reset(recording.Header, recording.Options(2));
        var second = session.Reach(recording.Selector);
        Assert.NotEqual(first.SessionGeneration, second.SessionGeneration);
        Assert.Throws<InvalidDataException>(() => session.RequireFrame(first));
        Assert.Throws<ObjectDisposedException>(() => lease.Publish(() => throw new Exception("stale callback ran")));
        session.RequireFrame(second);
        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.RequireFrame(second));
    }

    [Fact]
    public void ResetRestoresExactPriorSettingsTimeRngAndStatics()
    {
        using var fixture = new SessionFixture();
        var recording = Recording();
        var settings = Settings.GlobalSettings;
        uint ticks = Time.Ticks, frame = Time.Frame;
        float delta = Time.Delta;
        ulong sequence = TileOrder.NextSeq;
        var rng = MUOC.Utility.RandomHelper.Save();
        using (var session = new ReplaySession())
        {
            session.Reset(recording.Header, recording.Options(1));
            session.Reach(recording.Selector);
            Assert.NotSame(settings, Settings.GlobalSettings);
        }
        Assert.Same(settings, Settings.GlobalSettings);
        Assert.Equal(ticks, Time.Ticks); Assert.Equal(frame, Time.Frame); Assert.Equal(delta, Time.Delta);
        Assert.Equal(sequence, TileOrder.NextSeq);
        Assert.Equal(rng, MUOC.Utility.RandomHelper.Save());
    }

    [Fact]
    public void RecordedVisualControlsReachTheProductionModels()
    {
        using var fixture = new SessionFixture();
        var recording = Recording(controls: true);
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1));
        session.Reach(recording.Selector);
        Assert.True(AnimFreeze.On); Assert.True(AnimFreeze.Effects);
        Assert.Equal(MUOC.Game.Managers.Season.Winter, session.World.Season);
        Assert.Equal(7, session.World.Light.RealOverall); Assert.Equal(9, session.World.Light.RealPersonal);
    }

    [Fact]
    public void BootstrapFeatureMaskIsInstalledBeforeEntryPlacement()
    {
        using var fixture = new SessionFixture(); var recording = Recording(initialFeatures: 42);
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        Assert.Equal(42u, (uint)session.World.ClientLockedFeatures.Flags);
    }

    // the character list packet is never recorded; its flags are in the header
    [Theory]
    [InlineData(0u)]
    [InlineData(0x10008u)]
    public void CharacterListFlagsComeFromTheHeader(uint flags)
    {
        using var fixture = new SessionFixture(); var recording = Recording(serverFeatures: flags);
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        Assert.Equal(flags, (uint)session.World.ClientFeatures.Flags);
        Assert.Equal(flags != 0, session.World.ClientFeatures.SeasonalGraphics);
        Assert.Equal(flags == 0, session.World.ClientFeatures.TooltipsEnabled); // 0: as a new world has them
    }

    [Fact]
    public void RecordedUpdateAdvancesWorldWithoutAttachingAnIndependentGpuOwner()
    {
        using var fixture = new SessionFixture();
        var recording = Recording(update: true);
        var failed = typeof(GameController).GetField("_gpuWorldFailed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        bool prior = (bool)failed.GetValue(Client.Game);
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1));
        session.Reach(recording.Selector);
        Assert.Equal(47000UL, session.Clock.TimeUs); Assert.Equal(.047f, Time.Delta); Assert.Equal(1UL, session.Clock.UpdateCount);
        session.Dispose(); Assert.Equal(prior, failed.GetValue(Client.Game));
    }

    [Fact]
    public void ApplyPrefixThenReachContinuesWithoutReapplyingPackets()
    {
        using var fixture = new SessionFixture(); var recording = Recording();
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1));
        using var source = new MemoryStream(recording.Bytes, false);
        using var reader = ReplayReader.Open(source, new());
        for (int i = 0; i < 3; i++) { Assert.True(reader.ReadNext(out var e)); session.Apply(e); }
        session.Reach(recording.Selector);
        Assert.Equal((ushort)100, session.World.Player.X);
    }

    [Fact]
    public void ForeignSessionFrameTokenRejectedEvenWithSameCallerGeneration()
    {
        using var fixture = new SessionFixture(); var recording = Recording();
        ReplayFrameToken first;
        using (var session = new ReplaySession())
        {
            session.Reset(recording.Header, recording.Options(1)); first = session.Reach(recording.Selector);
        }
        using var next = new ReplaySession(); next.Reset(recording.Header, recording.Options(1));
        var second = next.Reach(recording.Selector);
        Assert.NotEqual(first, second); Assert.Throws<InvalidDataException>(() => next.RequireFrame(first));
        next.RequireFrame(second);
    }

    private sealed class FaultingParticipant : IReplayArmParticipant
    {
        internal ReplayEpochLease Lease;
        internal bool Retired;
        public void Begin(ReplaySession session, ReplayEpochLease lease) { Lease = lease; throw new InvalidOperationException("prepare failed"); }
        public void Retire()
        {
            Assert.Throws<ObjectDisposedException>(() => Lease.Publish(() => throw new Exception("retired callback executed")));
            Retired = true;
            throw new InvalidOperationException("retire failed");
        }
    }

    [Fact]
    public void FailedRenderOwnerStillRetiresLeaseAndRestoresAllSessionOwners()
    {
        using var fixture = new SessionFixture(); var recording = Recording(); var settings = Settings.GlobalSettings;
        var participant = new FaultingParticipant(); using var session = new ReplaySession();
        Assert.Throws<AggregateException>(() => session.Reset(recording.Header, recording.Options(1) with { Participant = participant }));
        Assert.True(participant.Retired); Assert.Same(settings, Settings.GlobalSettings);
        ReplayResetAudit.RequireDetached(); Assert.Null(ReplaySession.Active);
    }

    [Theory]
    [InlineData(1000UL)]
    [InlineData(2000UL)]
    public void RecordedDrawProvidesCurrentTokenBeforeHistoricalRender(ulong frameEndTime)
    {
        using var fixture = new SessionFixture(); var recording = Recording(skipped: false, frameEndTime: frameEndTime);
        using var session = new ReplaySession(); int draws = 0; ReplayFrameToken inside = default;
        var options = recording.Options(1) with { Prepare = (_, _) => true, Draw = (owner, schedule) =>
        {
            draws++; inside = owner.FrameToken; owner.RequireFrame(inside);
            Assert.Equal(recording.Selector.FrameId, inside.FrameId);
            Assert.Equal(recording.Selector.LastSequence, inside.LastSequence);
            Assert.Equal(frameEndTime, inside.TimeUs);
            Assert.Equal(1000UL, owner.Clock.TimeUs);
        } };
        session.Reset(recording.Header, options); var result = session.Reach(recording.Selector);
        Assert.Equal(1, draws); Assert.Equal(result, inside); session.RequireFrame(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResourcePreparationCannotAdvanceSemanticStateOrClaimMissingReadiness(bool mutate)
    {
        using var fixture = new SessionFixture(); var recording = Recording(skipped: false);
        using var session = new ReplaySession(); int draws = 0, preparations = 0;
        var options = recording.Options(1) with
        {
            Prepare = (owner, _) =>
            {
                preparations++;
                if (mutate) owner.World.Writer.SetMobileBody(owner.World.Player, 0x191, 7, 0, true, true, MUOC.Game.Data.Direction.East);
                return mutate;
            },
            Draw = (_, _) => draws++
        };
        session.Reset(recording.Header, options);
        Assert.Throws<InvalidDataException>(() => session.Reach(recording.Selector));
        Assert.Equal(1, preparations); Assert.Equal(0, draws);
        Assert.Null(ReplaySession.Active); ReplayResetAudit.RequireDetached();
    }

    [Fact]
    public void EndWorldRevokesCallbacksBeforeReturning()
    {
        using var fixture = new SessionFixture(); var recording = Recording();
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1));
        var lease = session.Lease;
        using var source = new MemoryStream(recording.Bytes, false); using var reader = ReplayReader.Open(source, new());
        while (reader.ReadNext(out var e)) session.Apply(e);
        Assert.Throws<ObjectDisposedException>(() => lease.Publish(() => throw new Exception("ended epoch callback ran")));
        Assert.Null(ReplaySession.Active); ReplayResetAudit.RequireDetached();
    }

    [Fact]
    public void RecordedCameraAndSelectionSurviveDrawPreparation()
    {
        using var fixture = new SessionFixture(); var recording = Recording();
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        ApplyAction(session.Actions, 100, new(ReplayActionKind.Camera, 0, 0, 0, 0, 0, 101, 121, 3, 2));
        ApplyAction(session.Actions, 101, new(ReplayActionKind.Selection, 0, 0, 0, 1, 0, 1, 0, 0, 0));
        var scene = Client.Game.GetScene<MUOC.Game.Scenes.GameScene>();
        var camera = scene.GetType().GetMethod("ReplayCameraCenter", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var selection = scene.GetType().GetMethod("RestoreReplaySelection", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(camera); Assert.NotNull(selection);
        Assert.Equal((101, 121, 3), camera.Invoke(scene, null));
        SelectedObject.Object = null; selection.Invoke(scene, null); Assert.Same(session.World.Player, SelectedObject.Object);
    }

    // the slot of a recorded setting is its place in the header that was written, which had no device_recreate (and none of
    // graphics_backend before that)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOldRecording_ChangesTheSettingsItNamed(bool older)
    {
        using var fixture = new SessionFixture();
        ReplaySetting[] settings = Old(older);
        int slot = Array.FindIndex(settings, s => s.Key == "sdl_audio");
        Assert.True(slot > 0);
        var recording = Recording(settings: settings, action: new(ReplayActionKind.Setting, 0, 0, 0, (uint)slot, 0, 1, 0, 0, 0));
        using var session = new ReplaySession();
        session.Reset(recording.Header, recording.Options(1));
        session.Reach(recording.Selector);
        Assert.Equal((true, false), (Settings.GlobalSettings.SdlAudio, Settings.GlobalSettings.DeviceRecreate));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOldRecording_InAnotherVariant_KeepsItsRenderer(bool older)
    {
        using var fixture = new SessionFixture();
        ReplaySetting[] settings = Old(older);
        int slot = Array.FindIndex(settings, s => s.Key == "world_renderer_resolved");
        var recording = Recording(settings: settings, action: new(ReplayActionKind.Setting, 0, 0, 0, (uint)slot, 0, 0, 0, 0, 0), actionText: "legacy");
        ReplayArmOptions options = recording.Options(1);
        using var session = new ReplaySession();
        session.Reset(recording.Header, options with { Policy = options.Policy with { Mode = ReplayPlaybackMode.Parity } });
        session.Reach(recording.Selector);
        Assert.Equal("gpu", Settings.GlobalSettings.WorldRenderer);
        Assert.Equal(session.Arm.Settings, ReplayAdmission.CaptureSettings(Settings.GlobalSettings)); // and nothing else changed
    }

    [Fact]
    public void TheCheckpoints_HaveTheSettingsOfTheRecording()
    {
        using var fixture = new SessionFixture();
        ReplaySetting[] settings = ReplayCaptureTests.SettingsBeforeDeviceRecreate();
        ReplayHash[] hashes = new[] { Old(true), settings, ReplayAdmission.CopyHeader(HostHeader() with { Settings = settings }).Settings }.Select(s =>
        {
            var recording = Recording(settings: s);
            using var session = new ReplaySession();
            session.Reset(recording.Header, recording.Options(1) with { CaptureSourceCheckpoints = true });
            session.Reach(recording.Selector);

            return session.CaptureSourceCheckpoint().Get(ReplayDigestKind.DrawInput);
        }).ToArray();
        Assert.Equal(3, hashes.Distinct().Count());
    }

    private static ReplaySetting[] Old(bool beforeGraphicsBackend) =>
        ReplayCaptureTests.SettingsBeforeDeviceRecreate().Where(s => !beforeGraphicsBackend || s.Key != "graphics_backend").ToArray();

    private sealed class SessionFixture : IDisposable
    {
        private readonly GameSeam _seam = new(mapBlocks: 32);
        private readonly Settings _previous = Settings.GlobalSettings;
        private readonly MUOC.Assets.StaticTiles[] _statics = Chunk.StaticTileData;
        internal SessionFixture()
        {
            Settings.GlobalSettings = new Settings { ReplaySchedule = true };
            Chunk.StaticTileData = _seam.Game.UO.FileManager.TileData.StaticData;
        }
        internal void InstallFootprint()
        {
            var blocks = new Uo.Pack.BlockData[32 * 32];
            blocks[15 * 32 + 12] = new(new Uo.Pack.LandCell[64], Array.Empty<Uo.Pack.StaticCell>());
            string path = _seam.Game.UO.FileManager.Pack.PathOf("map/0/r_0_0.bin");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Uo.Pack.RegionFile.Write(path, new Uo.Pack.RegionHeader { Facet = 0, BlocksW = 32, BlocksH = 32 }, blocks);
        }
        public void Dispose()
        {
            Settings.GlobalSettings = _previous;
            Chunk.StaticTileData = _statics;
            _seam.Dispose();
        }
    }

    private sealed record SessionRecording(ReplayHeader Header, byte[] Bytes, ReplayTimelineEntry[] Timeline, SnapshotSelector Selector)
    {
        internal int ExpectedEffectFrame { get; init; }
        internal ReplayArmOptions Options(ulong generation) => new(
            new ReplaySceneManifest(Header, Selector.RecordingSha256, new[] { new ReplayMapBlock(0, 12, 15) }),
            new ReplayVariantPolicy("source", ReplayPlaybackMode.Exact, ReplayTier.Low, ReplayRenderer.Gpu,
                "source", ReplayFreezePolicy.None, null, null),
            Selector, generation, () => new MemoryStream(Bytes, false), Timeline);
    }

    // Independently capture a real T3 source world. The replay session never supplies its own expectations.
    private static SessionRecording Recording(bool ready = true, bool controls = false, bool update = false, bool skipped = true, bool normalized = false,
        ulong frameEndTime = 1000, ulong initialFeatures = 0, string language = null, bool optionalDiagnostic = false,
        bool badPostFrameCheckpoint = false, byte[] frame2Packet = null, bool timeBasedFade = true,
        ReplaySetting[] settings = null, ReplayAction? action = null, string actionText = "", uint serverFeatures = 0)
    {
        var header = HostHeader() with { Provenance = ReplayProvenance.Exact, CaptureMode = ReplayCaptureMode.FullClient };
        if (normalized) header = header with { Provenance = ReplayProvenance.Normalized, CaptureMode = ReplayCaptureMode.FullClient };
        header = header with { Bootstrap = header.Bootstrap with { Features = initialFeatures }, ServerFeatures = serverFeatures };
        if (language != null) header = header with { Language = language };
        if (settings != null) header = header with { Settings = settings };
        if (!skipped) header = header with { Settings = header.Settings.Select(v => v.Key == "fade_time_based" ? v with { Value = timeBasedFade ? "true" : "false" } : v).ToArray() };
        if (frame2Packet != null)
        {
            var definition = new ReplayPacketDefinition(ReplayPacketDirection.Server, frame2Packet[0], new PacketsTable(PacketPipe.Version).GetPacketLength(frame2Packet[0]));
            var definitions = header.PacketTable.Append(definition).ToArray();
            header = header with { PacketTable = definitions, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(definitions) };
        }
        string previousLanguage = Settings.GlobalSettings.Language;
        Settings.GlobalSettings.Language = header.Language;
        var outgoing = new List<byte[]>();
        int expectedEffectFrame = 0;
        byte[] entry = new PacketBuilder(0x1B, false).U32(1).U32(0).U16(0x190)
            .U16(100).U16(120).U16(0).U8(3).Zero(19).Build();
        using (var clock = new ReplayClock(header, ReplayClockMode.Capture))
        using (var host = new ReplayOfflineHost(new World { WarmupDone = true }))
        {
            host.Begin(header);
            host.World.ClientLockedFeatures.SetFlags((MUOC.Game.Data.LockedFeatureFlags)initialFeatures);
            if (serverFeatures != 0) host.World.ClientFeatures.SetFlags((MUOC.Game.Data.CharacterListFlags)serverFeatures);
            clock.Latch(1000);
            host.Dispatch(entry, 2);
            for (int i = 0; i < host.Effects.OutgoingCount; i++) outgoing.Add(host.Effects.Outgoing(i).ToArray());
            if (frame2Packet != null)
            {
                clock.Latch(47000); host.Dispatch(frame2Packet, 100);
                host.World.Effects.Update();
                expectedEffectFrame = Records.Get<MUOC.Ecs.EffectState>(host.World.Effects.Items.EcsEntity).AnimIndex;
            }
        }
        Settings.GlobalSettings.Language = previousLanguage;
        var table = new PacketsTable(PacketPipe.Version);
        var rows = header.PacketTable.Concat(outgoing.Select(p => p[0]).Distinct().Select(id =>
            new ReplayPacketDefinition(ReplayPacketDirection.Client, id, table.GetPacketLength(id), (byte)(table.GetPacketLength(id) < 0 ? 1 : 0)))).ToArray();
        header = header with { PacketTable = rows, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(rows) };
        using var stream = new MemoryStream();
        var timeline = new List<ReplayTimelineEntry>();
        ulong sequence = 0;
        ulong frame = 1;
        byte[] payload = new byte[1024];
        ulong endSequence;
        using (var writer = new ReplayWriter(stream, header, new()))
        {
            void Add(ReplayEventKind kind, ReplayPhase phase, int size, ulong time = 1000)
            {
                var e = new ReplayEvent(kind, ++sequence, time, frame, phase, payload.AsSpan(0, size), optional: (ushort)kind >= 32768);
                writer.Append(e); timeline.Add(ReplayTimelineEntry.Observe(e));
            }
            Add(ReplayEventKind.BeginWorld, ReplayPhase.BeforeUpdate, ReplayPayloads.World(payload, 1, initialFeatures, 0), 0);
            Add(ReplayEventKind.ServerPacket, ReplayPhase.Packet, ReplayPayloads.ServerPacket(payload, 1, 1000, entry));
            for (int i = 0; i < outgoing.Count; i++)
                Add(ReplayEventKind.OutgoingPacket, ReplayPhase.Packet, ReplayPayloads.OutgoingPacket(payload, (ulong)i + 1, 1000, 0, 2,
                    ReplayOutgoingDisposition.Suppressed, outgoing[i]));
            if (optionalDiagnostic) Add((ReplayEventKind)32769, ReplayPhase.LocalInput, 0);
            if (action is { } change) Add(ReplayEventKind.ClientAction, ReplayPhase.LocalInput, ReplayPayloads.ClientAction(payload, change, System.Text.Encoding.UTF8.GetBytes(actionText)));
            if (controls)
            {
                Add(ReplayEventKind.VisualControl, ReplayPhase.LocalInput, ReplayPayloads.VisualControl(payload, ReplayVisualKind.FreezeMobiles, 0, 0, 0, 1, 0));
                Add(ReplayEventKind.VisualControl, ReplayPhase.LocalInput, ReplayPayloads.VisualControl(payload, ReplayVisualKind.FreezeEffects, 0, 0, 0, 1, 0));
                Add(ReplayEventKind.VisualControl, ReplayPhase.LocalInput, ReplayPayloads.VisualControl(payload, ReplayVisualKind.Season, 0, 0, 0, 3, 0));
                Add(ReplayEventKind.VisualControl, ReplayPhase.LocalInput, ReplayPayloads.VisualControl(payload, ReplayVisualKind.Light, 0, 0, 0, 7, 9));
            }
            if (ready)
                Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw,
                    ReplayPayloads.Presentation(payload, ReplayPresentationKind.SemanticReady, 0, 0, 0));
            if (skipped) Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw,
                ReplayPayloads.Presentation(payload, ReplayPresentationKind.SkippedDraw, 0, 0, 0));
            Add(ReplayEventKind.DrawBoundary, ReplayPhase.Draw, ReplayPayloads.Schedule(payload, new(1000, 1000, 0, 1, 1000, skipped)));
            Add(ReplayEventKind.FrameEnd, ReplayPhase.FrameEnd, 0, frameEndTime);
            if (update)
            {
                frame = 2;
                Add(ReplayEventKind.Update, ReplayPhase.BeforeUpdate, ReplayPayloads.Schedule(payload, new(47000, 47000, 1, 1, 37000, false)), 47000);
                if (frame2Packet != null) Add(ReplayEventKind.ServerPacket, ReplayPhase.Packet, ReplayPayloads.ServerPacket(payload, 2, 47000, frame2Packet), 47000);
                Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw, ReplayPayloads.Presentation(payload, ReplayPresentationKind.SemanticReady, 0, 0, 0), 47000);
                Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw, ReplayPayloads.Presentation(payload, ReplayPresentationKind.SkippedDraw, 0, 0, 0), 47000);
                Add(ReplayEventKind.DrawBoundary, ReplayPhase.Draw, ReplayPayloads.Schedule(payload, new(47000, 46000, 1, 2, 46000, true)), 47000);
                Add(ReplayEventKind.FrameEnd, ReplayPhase.FrameEnd, 0, 47000);
            }
            endSequence = sequence;
            if (badPostFrameCheckpoint)
                Add(ReplayEventKind.StateCheckpointHash, ReplayPhase.FrameEnd, ReplayPayloads.StateHash(payload, frame, new byte[320]), update ? 47000UL : frameEndTime);
            Add(ReplayEventKind.EndWorld, ReplayPhase.FrameEnd, ReplayPayloads.World(payload, 1, 0, 0), update ? 47000UL : frameEndTime);
            writer.Complete();
        }
        byte[] bytes = stream.ToArray();
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return new(header, bytes, timeline.ToArray(), new(hash, 1, frame, endSequence, "source", ReplayTier.Low, "base", ReplayFreezePolicy.None)) { ExpectedEffectFrame = expectedEffectFrame };
    }
}
#endif
