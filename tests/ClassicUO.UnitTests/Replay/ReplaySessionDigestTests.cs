#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Threading;
using ClassicUO.Renderer;
using ClassicUO.Utility;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.TestSupport;
using Friflo.Engine.ECS;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplaySessionTests
{
    [Fact]
    public void ResetReversedArmOrder()
    {
        using var fixture = new SessionFixture();
        fixture.InstallFootprint();
        var recording = DrawHistoryRecording();
        ReplayInputDigest? first = null;
        using var session = new ReplaySession();
        ulong generation = 0;
        ReplayEpochLease previousLease = default;
        FirstSightDecoder previousDecoder = null;
        List<IThreadPoolWorkItem> pending = null;
        List<uint> decoded = null;
        foreach (var renderer in new[] { ReplayRenderer.Legacy, ReplayRenderer.Gpu, ReplayRenderer.Gpu, ReplayRenderer.Legacy })
        {
            var options = recording.Options(++generation);
            var history = new WeatherHistoryParticipant();
            session.Reset(recording.Header, options with
            {
                Policy = options.Policy with { Mode = ReplayPlaybackMode.Parity, Renderer = renderer },
                Participant = history, Prepare = (_, _) => true,
                Draw = (owner, _) => DrawHistoryWorld(owner.World)
            });
            var main = Assert.Single(recording.Header.RngStreams, v => v.Id == 0);
            Assert.Equal(new RandomHelper.State(main.S0, main.S1, main.S2, main.S3), history.InitialRng);
            if (previousDecoder != null)
            {
                // Complete real decoder jobs from the retired arm in a different order on alternating arms.
                if ((generation & 1) == 0) pending.Reverse();
                foreach (var work in pending) work.Execute();
                Assert.Equal((generation & 1) == 0 ? new uint[] { 2, 1 } : new uint[] { 1, 2 }, decoded);
                Console.WriteLine($"arm={generation} renderer={renderer} retired decoder completion order={string.Join(',', decoded)}");
                var retired = previousLease;
                Assert.Throws<ObjectDisposedException>(() => previousDecoder.Drain(long.MaxValue));
                Assert.Throws<ObjectDisposedException>(() => retired.Publish(() => session.World.Player.Walker.LastStepRequestTime++));
                previousDecoder.Cancel();
            }
            session.Reach(recording.Selector);
            Assert.NotNull(session.World.Player.TileChunk);
            Assert.True(ClassicUO.Game.Map.TileOrder.NextSeq >= 65);
            // Private renderer demand repeats after canonical publication and must never reinsert a tile.
            ulong sequence = ClassicUO.Game.Map.TileOrder.NextSeq;
            for (int demand = 0; demand < (renderer == ReplayRenderer.Gpu ? 3 : 1); demand++)
                Assert.Null(session.World.Map.GetChunkForDraw(12, 15)); // CPU resident; art is intentionally pending until T6 prepares it.
            Assert.Equal(sequence, ClassicUO.Game.Map.TileOrder.NextSeq);
            var digest = Capture(session);
            if (first.HasValue) Assert.True(first.Value.SameSemanticInput(digest));
            else first = digest;

            // Dirty all reviewed histories before the next Reset, after saving the pre-draw comparison.
            session.World.Writer.SetMobileBody(session.World.Player, 0x191, 7, Flags.None, true, true, Direction.East);
            session.Clock.Latch(session.Clock.TimeUs + 100000);
            session.World.Player.Walker.LastStepRequestTime += 17;
            var cache = session.World.Player.FrameCache ??= ClassicUO.Game.MobileFrameCache.Rent();
            cache.HoldSince = cache.FirstSightSince = Time.Ticks;
            cache.HoldCapped = cache.FirstSightCapped = cache.EverComplete = true;
            session.World.Weather.SimulateSkippedDraw();
            session.Visuals.SkipDraw(100000);
            for (int i = 0; i < (int)generation * 7; i++) RandomHelper.GetValue();
            Assert.NotEqual(digest, session.CaptureInput());

            previousLease = session.Lease;
            var lease = previousLease;
            pending = new List<IThreadPoolWorkItem>();
            decoded = new List<uint>();
            var completions = decoded;
            previousDecoder = new FirstSightDecoder("replay-reset", 4, job =>
            {
                completions.Add(job.Index);
                job.Width = job.Height = 1;
                job.Pixels = Uo.Buffers.BufferPool.RentShared<uint>(1); job.Pixels[0] = job.Index;
                return true;
            }, job => lease.Publish(() => session.World.Player.Walker.LastStepRequestTime += job.Pixels[0]),
                budget: new DecodeBudget(0, pending.Add));
            previousDecoder.Request(1); previousDecoder.Request(2);
            Assert.Equal(2, pending.Count);
        }
        session.Dispose();
        foreach (var work in pending) work.Execute();
        Assert.Throws<ObjectDisposedException>(() => previousDecoder.Drain(long.MaxValue));
        previousDecoder.Cancel();
    }

    [Fact]
    public void PoseAndPredictionAffectInputDigest()
    {
        using var fixture = new SessionFixture();
        var recording = Recording();
        using var session = new ReplaySession();
        session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        var first = Capture(session);
        session.World.Writer.SetMobileBody(session.World.Player, 0x191, 7, Flags.None, true, true, Direction.East);
        var pose = Capture(session);
        Assert.NotEqual(first.SemanticWorld, pose.SemanticWorld);
        Assert.NotEqual(first.PoseVisual, pose.PoseVisual);
        session.World.Player.Walker.LastStepRequestTime++;
        var prediction = Capture(session);
        Assert.NotEqual(pose.SemanticWorld, prediction.SemanticWorld);
    }

    private struct UnregisteredReplayComponent : IComponent { public long Timer; }

    [Fact]
    public void UnknownRequiredSemanticComponentRejected()
    {
        using var fixture = new SessionFixture();
        var recording = Recording();
        using var session = new ReplaySession();
        session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        Assert.True(session.World.Player.TryRecord(out var entity));
        entity.AddComponent(new UnregisteredReplayComponent { Timer = 19 });
        Assert.Throws<InvalidDataException>(() => Capture(session));
    }

    private static ReplayInputDigest Capture(ReplaySession session)
    {
        return session.CaptureInput();
    }

    [Fact]
    public void CapturingRetiredTextOwnerDoesNotAdvanceSpawnGenerations()
    {
        using var fixture = new SessionFixture(); var recording = Recording();
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        var first = session.World.Writer.UpsertWorldItem(0x40000200, 1, 0, 1, 100, 120, 0, Direction.North, 0, Flags.None, 0, out _, out _);
        session.Actions.ObserveWorld();
        uint firstIncarnation = first.Incarnation;
        session.World.WorldTextManager.AddMessage(new TextObject(session.World) { Owner = first, OwnerIncarnation = first.Incarnation, Time = 12345 });
        session.World.Writer.RemoveWorldItem(first, out _);
        var second = session.World.Writer.UpsertWorldItem(0x40000200, 1, 0, 1, 100, 120, 0, Direction.North, 0, Flags.None, 0, out _, out _);
        session.Actions.ObserveWorld();
        uint generation = session.Actions.GenerationOf(second);
        Assert.Equal(1u, session.Actions.GenerationOf(first, firstIncarnation));
        var a = session.CaptureInput(); var b = session.CaptureInput();
        Assert.Equal(a, b); Assert.Equal(generation, session.Actions.GenerationOf(second));
        Assert.Throws<InvalidDataException>(() => session.Actions.GenerationOf(second, uint.MaxValue));
    }

    [Fact]
    public void CaptureInputAllocatesNothingAfterWarmup()
    {
        using var fixture = new SessionFixture();
        var recording = Recording();
        using var session = new ReplaySession();
        session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        ReplayInputDigest result = default;
        AllocationAssert.Zero(() => result = session.CaptureInput(), operationsPerBatch: 1);
        Assert.NotEqual(default, result);
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("house")]
    [InlineData("requests")]
    [InlineData("settings")]
    [InlineData("profile")]
    [InlineData("target-buffer")]
    [InlineData("boat-order")]
    [InlineData("idle-history")]
    [InlineData("reentry-history")]
    [InlineData("spell-icons")]
    [InlineData("world-text")]
    [InlineData("parked-order")]
    public void CompleteInputIncludesNonEntityState(string domain)
    {
        using var fixture = new SessionFixture(); var recording = Recording();
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        if (domain == "parked-order")
        {
            for (uint serial = 0x40000200; serial < 0x40000202; serial++)
            {
                session.World.Writer.UpsertWorldItem(serial, 1, 0, 1, 100, 120, 0, Direction.North, 0, Flags.None, 0, out _, out var placement);
                session.World.Writer.PlaceWorldItem(placement);
            }
            session.Actions.ObserveWorld();
        }
        var before = session.CaptureInput();
        switch (domain)
        {
            case "journal": session.World.Journal.Add("recorded semantic history", 0, "", null, TextType.SYSTEM); break;
            case "house": session.World.HouseManager.Add(0x40000200, new House(session.World, 0x40000200, 123, true)); break;
            case "requests": PacketHandlers.AddMegaClilocRequest(0x40000200); break;
            case "settings": ClassicUO.Configuration.Settings.GlobalSettings.MobileFadeIn = !ClassicUO.Configuration.Settings.GlobalSettings.MobileFadeIn; break;
            case "profile": ClassicUO.Configuration.ProfileManager.CurrentProfile.ShadowsEnabled = !ClassicUO.Configuration.ProfileManager.CurrentProfile.ShadowsEnabled; break;
            case "target-buffer": ((byte[])typeof(ClassicUO.Game.Managers.TargetManager).GetField("_lastDataBuffer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session.World.TargetManager))[7] = 17; break;
            case "boat-order": session.World.BoatMovingManager.Steps.Track(0x40000200); break;
            case "idle-history": session.World.IdleCadence.Save(0x200, 0x190, 12345, Time.Ticks); break;
            case "reentry-history": session.World.Reentry.Save(0x200, 0x190, 100, 120, 0, 0, default, Time.Ticks); break;
            case "spell-icons": session.World.ActiveSpellIcons.Add(7); break;
            case "world-text": session.World.WorldTextManager.AddMessage(new TextObject(session.World) { Time = 12345, Hue = 7, Owner = session.World.Player }); break;
            case "parked-order":
                var parked = (System.Collections.IDictionary)typeof(ClassicUO.Game.Map.Map).GetField("_parked", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session.World.Map);
                Assert.Single(parked.Keys);
                foreach (object value in parked.Values)
                {
                    Assert.True(((System.Collections.IList)value).Count >= 3);
                    value.GetType().GetMethod("Reverse", Type.EmptyTypes).Invoke(value, null);
                }
                break;
        }
        var after = session.CaptureInput();
        Assert.False(before.SameSemanticInput(after));
    }
}
#endif
