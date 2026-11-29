#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Reflection;
using System.Linq;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplaySessionTests
{
    [Fact]
    public void SameFramePacketsPrecedeSimulationAsInTheProductionController()
    {
        using var fixture = new SessionFixture();
        byte[] lightning = new PacketBuilder(0x70, false).U8(1).U32(1).U32(0).U16(0)
            .U16(100).U16(120).I8(0).U16(100).U16(120).I8(0).U8(0).U8(0).Zero(4).Build();
        var source = Recording(update: true, frame2Packet: lightning);
        Assert.Equal(1, source.ExpectedEffectFrame); // Real source dispatcher followed by its production effect stage.
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); session.Reach(source.Selector);
        Assert.Equal(source.ExpectedEffectFrame, ClassicUO.Ecs.EcsRead.Get<ClassicUO.Ecs.EffectState>(session.World.Effects.Items.EcsEntity).AnimIndex);
    }

    [Fact]
    public void SelectedFrameMustValidateItsPostFrameEndCheckpoint()
    {
        using var fixture = new SessionFixture(); var source = Recording(badPostFrameCheckpoint: true);
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1));
        var error = Assert.Throws<InvalidDataException>(() => session.Reach(source.Selector));
        Assert.Contains("checkpoint differs", error.Message); Assert.Null(ReplaySession.Active);
    }

    [Fact]
    public void UnknownOptionalDiagnosticsRemainSkippableAfterFullAdmission()
    {
        using var fixture = new SessionFixture(); var source = Recording(optionalDiagnostic: true);
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); session.Reach(source.Selector);
        Assert.Equal((ushort)100, session.World.Player.X);
    }

    [Fact]
    public void PinnedHeaderLanguageDrivesTheActualOutgoingEntryAudit()
    {
        using var fixture = new SessionFixture(); var source = Recording(language: "ENU");
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); session.Reach(source.Selector);
        Assert.Equal("ENU", ClassicUO.Configuration.Settings.GlobalSettings.Language);
    }

    [Fact]
    public void PhaseBOffOnOffRetainsEqualComputedInputAndSeparateRawArmValues()
    {
        using var fixture = new SessionFixture(); fixture.InstallFootprint(); var source = Recording(normalized: true);
        using var session = new ReplaySession(); ReplayInputDigest? first = null; ReplayArmSettings firstArm = null; ulong generation = 0;
        foreach (bool enabled in new[] { false, true, false })
        {
            var options = source.Options(++generation);
            session.Reset(source.Header, options with { Policy = options.Policy with { Mode = ReplayPlaybackMode.Parity, Renderer = ReplayRenderer.Legacy, PhaseB = enabled } });
            session.Reach(source.Selector);
            Assert.Equal(enabled ? "true" : "false", session.Arm.Get("legacy_chunk_items"));
            var digest = session.CaptureInput();
            if (first.HasValue)
            {
                ReplayAdmission.ValidatePair(firstArm, session.Arm, phaseBBracket: true);
                Assert.True(first.Value.SameSemanticInput(digest));
            }
            else { first = digest; firstArm = session.Arm; }
        }
    }

    [Fact]
    public void RealDrawStaticsAreResetAndExactPriorValuesAreRestored()
    {
        using var fixture = new SessionFixture(); var source = Recording();
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var snap = typeof(GameScene).GetField("_snapAlphas", flags);
        var step = typeof(GameScene).GetField("_alphaStepSize", flags);
        var moved = typeof(GameScene).GetField("_alphaMoved", flags);
        object oldSnap = snap.GetValue(null), oldStep = step.GetValue(null), oldMoved = moved.GetValue(null);
        bool oldGpu = AnimFrameCount.GpuWorld;
        try
        {
            ReplayInputDigest first;
            using (var clean = new ReplaySession()) { clean.Reset(source.Header, source.Options(1)); clean.Reach(source.Selector); first = clean.CaptureInput(); }
            snap.SetValue(null, true); step.SetValue(null, 200); moved.SetValue(null, true); AnimFrameCount.GpuWorld = true;
            using (var next = new ReplaySession())
            {
                next.Reset(source.Header, source.Options(1)); next.Reach(source.Selector);
                Assert.True(first.SameSemanticInput(next.CaptureInput())); Assert.False(AnimFrameCount.GpuWorld);
            }
            Assert.Equal(true, snap.GetValue(null)); Assert.Equal(200, step.GetValue(null)); Assert.Equal(true, moved.GetValue(null)); Assert.True(AnimFrameCount.GpuWorld);
        }
        finally { snap.SetValue(null, oldSnap); step.SetValue(null, oldStep); moved.SetValue(null, oldMoved); AnimFrameCount.GpuWorld = oldGpu; }
    }
    [Fact]
    public void ExactEntryActivatesTheMapAtItsRealPacketBoundary()
    {
        using var fixture = new SessionFixture(); var source = Recording();
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); session.Reach(source.Selector);
        Assert.Equal(2UL, session.Maps.ActivationSequence);
    }

    [Fact]
    public void HeldItemGeometryIsPartOfComputedSemanticInput()
    {
        using var fixture = new SessionFixture(); var source = Recording();
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); session.Reach(source.Selector);
        var first = session.CaptureInput(); Client.Game.UO.GameCursor.ItemHold.FixedX = 42;
        Assert.NotEqual(first.SemanticWorld, session.CaptureInput().SemanticWorld);
    }

    [Fact]
    public void UnsupportedHeldItemLocalHistoryFailsClosed()
    {
        using var fixture = new SessionFixture(); var source = Recording();
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); session.Reach(source.Selector);
        Client.Game.UO.GameCursor.ItemHold.Enabled = true;
        Assert.Throws<InvalidDataException>(() => session.CaptureInput()); Assert.Null(ReplaySession.Active);
    }

    [Fact]
    public void SkippedLogicalFrameCannotBeUsedAsScoringAnchor()
    {
        using var fixture = new SessionFixture(); var source = Recording();
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); var token = session.Reach(source.Selector);
        session.RequireFrame(token);
        Assert.Throws<InvalidDataException>(() => session.RequireScoredFrame(token));
    }

    [Fact]
    public void PrefixCanReachLaterWorldEpochAndRevokeTheEarlierLease()
    {
        using var fixture = new SessionFixture(); fixture.InstallFootprint(); var first = Recording(normalized: true);
        using var bytes = new MemoryStream(); var timeline = new System.Collections.Generic.List<ReplayTimelineEntry>();
        ulong sequence = 0, endSequence = 0, outgoingOffset = 0;
        using (var writer = new ReplayWriter(bytes, first.Header, new()))
        for (ulong epoch = 1; epoch <= 2; epoch++)
        {
            using var input = new MemoryStream(first.Bytes, false); using var reader = ReplayReader.Open(input, new());
            byte[] scratch = new byte[1024]; ulong localOutgoing = 0, cause = 0;
            while (reader.ReadNext(out var old))
            {
                int length = old.Payload.Length; old.Payload.CopyTo(scratch);
                if (old.Kind == ReplayEventKind.BeginWorld) length = ReplayPayloads.World(scratch, epoch, 0, 0);
                if (old.Kind == ReplayEventKind.EndWorld) length = ReplayPayloads.World(scratch, epoch, 0, 0);
                if (old.Kind == ReplayEventKind.ServerPacket)
                {
                    cause = sequence + 1; length = ReplayPayloads.ServerPacket(scratch, epoch, 1000, old.ServerPacket.Bytes);
                }
                if (old.Kind == ReplayEventKind.OutgoingPacket)
                {
                    localOutgoing++;
                    length = ReplayPayloads.OutgoingPacket(scratch, outgoingOffset + localOutgoing, 1000, 0, cause, ReplayOutgoingDisposition.Suppressed, old.OutgoingPacket.Bytes);
                }
                if (old.Kind == ReplayEventKind.DrawBoundary)
                    length = ReplayPayloads.Schedule(scratch, new(1000, epoch == 1 ? 1000UL : 0UL, 0, epoch, epoch == 1 ? 1000UL : 0UL, true));
                var e = new ReplayEvent(old.Kind, ++sequence, epoch == 2 ? 1000UL : old.TimeUs, epoch, old.Phase, scratch.AsSpan(0, length));
                writer.Append(e); timeline.Add(ReplayTimelineEntry.Observe(e));
                if (old.Kind == ReplayEventKind.FrameEnd) endSequence = sequence;
            }
            outgoingOffset += localOutgoing;
            if (epoch == 2) writer.Complete();
        }
        byte[] recording = bytes.ToArray();
        var selector = first.Selector with { RecordingSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(recording)), Epoch = 2, FrameId = 2, LastSequence = endSequence };
        var options = first.Options(1) with { Selector = selector, Manifest = new(first.Header, selector.RecordingSha256, new[] { new ReplayMapBlock(0,12,15) }), OpenSource = () => new MemoryStream(recording, false), RequiredTimeline = timeline };
        var probe = new EpochStateProbe();
        using var session = new ReplaySession(); session.Reset(first.Header, options with { Participant = probe }); var earlier = session.Lease;
        using (var prefixBytes = new MemoryStream(recording, false))
        using (var prefix = ReplayReader.Open(prefixBytes, new()))
            while (prefix.ReadNext(out var e)) { session.Apply(e); if (e.Kind == ReplayEventKind.FrameEnd) break; }
        ulong firstTileSequence = ClassicUO.Game.Map.TileOrder.NextSeq;
        Assert.True(firstTileSequence >= 65);
        _ = ClassicUO.Utility.RandomHelper.GetValue();
        byte[] expectedRng = new byte[32]; ClassicUO.Utility.RandomHelper.ExportState(expectedRng);
        var token = session.Reach(selector); session.RequireFrame(token); Assert.Equal(2UL, token.Epoch);
        Assert.Equal(firstTileSequence * 2, ClassicUO.Game.Map.TileOrder.NextSeq);
        Assert.NotNull(probe.SecondBeginRng);
        Assert.Throws<ObjectDisposedException>(() => earlier.Publish(() => throw new Exception("earlier epoch publication ran")));
        Assert.Equal((ushort)100, session.World.Player.X);
        session.Dispose();
        // Independent production host initialization legitimately consumes RNG. Compare against that same source stage,
        // seeded from the first epoch's actual final words, rather than expecting the stream never to advance.
        var streams = first.Header.RngStreams.Select(r => r.Id != 0 ? r : r with {
            S0 = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(expectedRng),
            S1 = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(expectedRng.AsSpan(8)),
            S2 = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(expectedRng.AsSpan(16)),
            S3 = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(expectedRng.AsSpan(24)) }).ToArray();
        using var sourceClock = new ReplayClock(first.Header, ReplayClockMode.Capture);
        using var sourceHost = new ReplayOfflineHost(new World { WarmupDone = true }); sourceHost.Begin(first.Header with { RngStreams = streams });
        byte[] expectedAfterBegin = new byte[32]; ClassicUO.Utility.RandomHelper.ExportState(expectedAfterBegin);
        Assert.Equal(expectedAfterBegin, probe.SecondBeginRng);
    }

    [Fact]
    public void ExactDrawRejectsUnpinnedDisplayDependentAlphaCadence()
    {
        using var fixture = new SessionFixture(); var source = Recording(skipped: false, timeBasedFade: false);
        using var session = new ReplaySession(); int draws = 0;
        session.Reset(source.Header, source.Options(1) with { Prepare = (_, _) => true, Draw = (_, _) => draws++ });
        var error = Assert.Throws<InvalidDataException>(() => session.Reach(source.Selector));
        Assert.Contains("alpha cadence", error.Message); Assert.Equal(0, draws);
    }

    [Fact]
    public void HoverCannotFollowAPooledObjectIntoAnotherIncarnation()
    {
        using var fixture = new SessionFixture(); var source = Recording();
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); session.Reach(source.Selector);
        var item = session.World.Writer.UpsertWorldItem(0x40000200, 1, 0, 1, 100, 120, 0, Direction.North, 0, Flags.None, 0, out _, out _);
        session.Actions.ObserveWorld();
        ApplyAction(session.Actions, 100, new(ReplayActionKind.Selection, 0, 0, 0, item.Serial, 0, 1, 0, 0, 0));
        Assert.Same(item, session.Actions.Hover);
        session.World.Writer.RemoveWorldItem(item, out _);
        session.World.ItemPool.Commit(Time.Ticks); session.Clock.Latch(3001000);
        var replacement = session.World.Writer.UpsertWorldItem(0x40000201, 1, 0, 1, 100, 120, 0, Direction.North, 0, Flags.None, 0, out _, out _);
        session.Actions.ObserveWorld(); Assert.Same(item, replacement); Assert.Null(session.Actions.Hover);
    }

    private sealed class EpochStateProbe : IReplayArmParticipant
    {
        private int _begins;
        internal byte[] SecondBeginRng;
        public void Begin(ReplaySession session, ReplayEpochLease lease)
        {
            if (++_begins == 2) { SecondBeginRng = new byte[32]; ClassicUO.Utility.RandomHelper.ExportState(SecondBeginRng); }
        }
        public void Retire() { }
    }

    [Fact]
    public void ProvisionalDrawTokenCannotScoreBeforeReachValidatesTheBoundary()
    {
        using var fixture = new SessionFixture(); var source = Recording(skipped: false);
        using var session = new ReplaySession(); bool drew = false;
        session.Reset(source.Header, source.Options(1) with { Prepare = (_, _) => true, Draw = (owner, _) =>
        {
            drew = true; var provisional = owner.FrameToken; owner.RequireFrame(provisional);
            Assert.Throws<InvalidDataException>(() => owner.RequireScoredFrame(provisional));
        } });
        var verified = session.Reach(source.Selector); Assert.True(drew); session.RequireScoredFrame(verified);
    }

}
#endif
