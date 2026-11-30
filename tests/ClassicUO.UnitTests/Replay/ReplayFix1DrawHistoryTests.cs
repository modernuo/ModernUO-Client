#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ClassicUO.Game;
using ClassicUO.Game.Scenes;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.Utility;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplaySessionTests
{
    // Expected execution is driven directly, without ReplaySession.Apply or its skipped-draw/fade hooks.
    internal static void CheckDeltaAndDrawHistory()
    {
        using var fixture = new SessionFixture(); fixture.InstallFootprint();
        var recording = DrawHistoryRecording();
        var expected = new List<HistoryState>();
        using (var clock = new ReplayClock(recording.Header, ReplayClockMode.Capture))
        using (var host = new ReplayOfflineHost(new World { WarmupDone = true }, ReplayRuntimeSettings.Profile(recording.Header.Profile)))
        {
            host.Begin(recording.Header);
            using var publications = new ReplayMapSchedule(recording.Options(1).Manifest, host.World);
            publications.SetBoundary(1);
            host.World.MapIndex = 0;
            InitializeWeather(host.World);
            clock.Latch(1000);
            host.Dispatch(DrawHistoryEntryPacket(), 2);
            ulong lastUpdate = 0, skipped = 0;
            int updates = 0;
            foreach (var boundary in HistorySchedule())
            {
                if (boundary.UpdateUs != 0)
                {
                    // Set the independent source callback values explicitly; no scheduler helper supplies this oracle.
                    clock.Latch(boundary.UpdateUs);
                    Time.Delta = (boundary.UpdateUs - lastUpdate) / 1000000f;
                    Time.Frame = (uint)++updates;
                    lastUpdate = boundary.UpdateUs;
                    Client.Game.GetScene<GameScene>().ReplayUpdate();
                }
                clock.Latch(boundary.DrawUs);
                if (boundary.Skipped)
                {
                    skipped += boundary.ElapsedUs;
                    host.World.Weather.SimulateSkippedDraw();
                }
                else DrawHistoryWorld(host.World);
                float fade = (float)Math.Clamp((boundary.DrawUs - 1000L - (double)skipped) / 300000.0, 0, 1);
                expected.Add(ReadHistory(host.World, fade));
            }
        }
        using var session = new ReplaySession();
        session.Reset(recording.Header, recording.Options(1) with
        {
            Participant = new WeatherHistoryParticipant(), Prepare = (_, _) => true,
            Draw = (owner, _) => DrawHistoryWorld(owner.World)
        });
        using var input = new MemoryStream(recording.Bytes, false); using var reader = ReplayReader.Open(input, new());
        int frame = 0;
        while (reader.ReadNext(out var e))
        {
            if (e.Kind == ReplayEventKind.EndWorld) break;
            session.Apply(e);
            if (e.Kind != ReplayEventKind.FrameEnd) continue;
            var actual = ReadHistory(session.World, session.Visuals.FadeAt(session.Clock.TimeUs));
            Assert.Equal(expected[frame].Weather, actual.Weather);
            Assert.Equal(expected[frame].DeleteTimer, actual.DeleteTimer);
            Assert.Equal(expected[frame].AlphaTimer, actual.AlphaTimer);
            Assert.Equal(expected[frame].Rng, actual.Rng);
            Assert.Equal(expected[frame].Delta, actual.Delta);
            Assert.Equal(expected[frame].Frame, actual.Frame);
            Assert.Equal(expected[frame].Fade, actual.Fade);
            frame++;
        }
        Assert.Equal(5, frame);
        Assert.Equal(2UL, session.Clock.UpdateCount); Assert.Equal(5UL, session.Clock.DrawCount);
        Assert.Equal(2UL, session.Clock.SkippedDrawCount);
        Assert.NotEqual(expected[0].DeleteTimer, expected[4].DeleteTimer);
        Assert.NotEqual(expected[0].Weather, expected[1].Weather);
        Assert.NotEqual(expected[0].Fade, expected[4].Fade);
    }

    private sealed record HistoryState(byte[] Weather, long DeleteTimer, long AlphaTimer, RandomHelper.State Rng, float Delta, uint Frame, float Fade);
    private static HistoryState ReadHistory(World world, float fade)
    {
        var bytes = new ReplayCanonicalBuffer(8192); world.Weather.WriteReplayState(bytes);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        return new(bytes.Written.ToArray(), Convert.ToInt64(typeof(World).GetField("_timeToDelete", flags).GetValue(world)),
            (long)typeof(GameScene).GetField("_alphaTimer", flags).GetValue(Client.Game.GetScene<GameScene>()), RandomHelper.Save(), Time.Delta, Time.Frame, fade);
    }

    private sealed class WeatherHistoryParticipant : IReplayArmParticipant
    {
        internal RandomHelper.State InitialRng;
        public void Begin(ReplaySession session, ReplayEpochLease lease)
        {
            InitialRng = RandomHelper.Save();
            InitializeWeather(session.World);
        }
        public void Retire() { }
    }

    private static void InitializeWeather(World world) => world.Weather.Generate(WeatherType.WT_RAIN, 0, 20);

    private static void DrawHistoryWorld(World world)
    {
        world.Weather.Draw(null, 0, 0, 0); // zero particles: real weather clock/wind code, no native batcher required.
        var timer = typeof(GameScene).GetField("_alphaTimer", BindingFlags.Instance | BindingFlags.NonPublic);
        var scene = Client.Game.GetScene<GameScene>();
        long next = (long)timer.GetValue(scene);
        GameScene.FadeSteps(Time.Ticks, ref next, true);
        timer.SetValue(scene, next);
    }

    private static (ulong UpdateUs, ulong DrawUs, ulong ElapsedUs, bool Skipped)[] HistorySchedule() =>
        new[] { (0UL, 10000UL, 10000UL, false), (47000UL, 50000UL, 40000UL, true),
            (0UL, 90000UL, 40000UL, false), (147000UL, 150000UL, 60000UL, true), (0UL, 200000UL, 50000UL, false) };

    private static byte[] DrawHistoryEntryPacket() => new PacketBuilder(0x1B, false).U32(1).U32(0).U16(0x190)
        .U16(100).U16(120).U16(0).U8(3).Zero(19).Build();

    private static SessionRecording DrawHistoryRecording()
    {
        var source = Recording(normalized: true);
        var header = source.Header with { Settings = source.Header.Settings.Select(v => v.Key == "fade_time_based" ? v with { Value = "true" } : v).ToArray() };
        using var input = new MemoryStream(source.Bytes, false); using var reader = ReplayReader.Open(input, new());
        using var output = new MemoryStream();
        var timeline = new List<ReplayTimelineEntry>();
        ulong sequence = 0, frame = 1, updates = 0, draws = 0, lastUpdate = 0;
        byte[] payload = new byte[128];
        using (var writer = new ReplayWriter(output, header, new()))
        {
            while (reader.ReadNext(out var e))
            {
                if (e.Kind == ReplayEventKind.PresentationDecision) break;
                writer.Append(e); timeline.Add(ReplayTimelineEntry.Observe(e)); sequence = e.Sequence;
            }
            void Add(ReplayEventKind kind, ReplayPhase phase, int size, ulong time)
            {
                var e = new ReplayEvent(kind, ++sequence, time, frame, phase, payload.AsSpan(0, size));
                writer.Append(e); timeline.Add(ReplayTimelineEntry.Observe(e));
            }
            Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw, ReplayPayloads.Presentation(payload, ReplayPresentationKind.FadeStart, 0, 0, 300000), 1000);
            foreach (var boundary in HistorySchedule())
            {
                if (boundary.UpdateUs != 0)
                {
                    Add(ReplayEventKind.Update, ReplayPhase.BeforeUpdate, ReplayPayloads.Schedule(payload,
                        new(boundary.UpdateUs, boundary.UpdateUs - lastUpdate, ++updates, draws, boundary.UpdateUs - lastUpdate, false)), boundary.UpdateUs);
                    lastUpdate = boundary.UpdateUs;
                }
                Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw, ReplayPayloads.Presentation(payload, ReplayPresentationKind.SemanticReady, 0, 0, 0), boundary.DrawUs);
                if (boundary.Skipped) Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw, ReplayPayloads.Presentation(payload, ReplayPresentationKind.SkippedDraw, 0, 0, 0), boundary.DrawUs);
                Add(ReplayEventKind.DrawBoundary, ReplayPhase.Draw, ReplayPayloads.Schedule(payload,
                    new(boundary.DrawUs, boundary.ElapsedUs, updates, ++draws, boundary.ElapsedUs, boundary.Skipped)), boundary.DrawUs);
                Add(ReplayEventKind.FrameEnd, ReplayPhase.FrameEnd, 0, boundary.DrawUs);
                frame++;
            }
            frame--;
            ulong endSequence = sequence;
            Add(ReplayEventKind.EndWorld, ReplayPhase.FrameEnd, ReplayPayloads.World(payload, 1, 0, 0), 200000);
            writer.Complete();
            byte[] bytes = output.ToArray();
            return new(header, bytes, timeline.ToArray(), source.Selector with { RecordingSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), FrameId = frame, LastSequence = endSequence });
        }
    }
}
#endif
