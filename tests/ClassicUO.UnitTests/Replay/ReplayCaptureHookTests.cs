#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed class ReplayCaptureHookTests
{
    private sealed class SendSocket : ClassicUO.Network.Socket.SocketWrapper
    {
        public override bool IsConnected => true;
        public override EndPoint LocalEndPoint => null;
        public override void Connect(Uri uri) => throw new InvalidOperationException("No connection in recorder tests");
        public override void Send(byte[] buffer, int offset, int count) { }
        public override int Read(byte[] buffer) => 0;
        public override void Disconnect() { }
        public override void Dispose() { }
    }

    [Fact]
    public void DefaultOffSwitchRefusesCaptureActivation()
    {
        using var seam = new GameSeam();
        bool before = Settings.GlobalSettings.ReplaySchedule;
        try
        {
            Settings.GlobalSettings.ReplaySchedule = false;
            var header = ReplayCaptureTests.Header() with { Clocks = ReplayClock.Inventory() };
            using var output = new MemoryStream();
            using var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length);
            using var clock = new ReplayClock(header, ReplayClockMode.Capture);
            Assert.Throws<InvalidOperationException>(() => { using var scope = new ReplayCaptureScope(sink); });
            Assert.False(ReplayCaptureScope.On);
            Settings.GlobalSettings.ReplaySchedule = true;
            using var enabled = new ReplayCaptureScope(sink);
            Assert.True(ReplayCaptureScope.On);
        }
        finally { Settings.GlobalSettings.ReplaySchedule = before; }
    }

    [Fact]
    public void FullTimelineRecordedAtDispatch()
    {
        using var seam = new GameSeam();
        bool before = Settings.GlobalSettings.ReplaySchedule;
        Settings.GlobalSettings.ReplaySchedule = true;
        try
        {
            var header = ReplayCaptureTests.Header() with { Clocks = ReplayClock.Inventory() };
            using var output = new MemoryStream();
            using var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length);
            using var clock = new ReplayClock(header, ReplayClockMode.Capture);
            using var scope = new ReplayCaptureScope(sink);
            ReplayClock.BeforeClientUpdate(new GameTime(TimeSpan.Zero, TimeSpan.Zero));
            sink.Server(ReplayCaptureTests.Entry(), 0, 0, 1);
            ReplayClock.BeforeClientDraw(new GameTime(TimeSpan.FromMilliseconds(2), TimeSpan.FromMilliseconds(2)), skipped: true);
            scope.Complete();
            output.Position = 0;
            using var reader = ReplayReader.Open(output, new());
            int update = 0, draw = 0, end = 0;
            while (reader.ReadNext(out var e))
            {
                if (e.Kind == ReplayEventKind.Update) { update++; Assert.Equal(1UL, e.Schedule.UpdateCount); }
                if (e.Kind == ReplayEventKind.DrawBoundary) { draw++; Assert.True(e.Schedule.Skipped); Assert.Equal(2000UL, e.TimeUs); }
                if (e.Kind == ReplayEventKind.FrameEnd) end++;
            }
            Assert.Equal(1, update); Assert.Equal(1, draw); Assert.Equal(1, end);
        }
        finally { Settings.GlobalSettings.ReplaySchedule = before; }
    }

    [Theory]
    [InlineData(PipeRead.Byte, false)] [InlineData(PipeRead.Max, true)]
    [InlineData(PipeRead.RingByte, true)] [InlineData(PipeRead.RingMax, false)]
    public void RealReceiveAndCommonDispatchAreCaptured(PipeRead read, bool compressed)
    {
        using var seam = new GameSeam(mapBlocks: 16);
        var world = new World { WarmupDone = true };
        bool before = Settings.GlobalSettings.ReplaySchedule;
        Settings.GlobalSettings.ReplaySchedule = true;
        try
        {
            var production = new PacketsTable(PacketPipe.Version);
            var rows = new[] { new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x1B, 37) }
                .Concat(new byte[] { 0xBF, 0xBD, 9, 0x34 }.Select(id => new ReplayPacketDefinition(
                    ReplayPacketDirection.Client, id, production.GetPacketLength(id),
                    (byte)(production.GetPacketLength(id) == -1 ? 1 : 0)))).ToArray();
            var header = ReplayCaptureTests.Header() with
            {
                PacketTable = rows, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(rows),
                Clocks = ReplayClock.Inventory(), WireVersion = new(7, 0, 13, 0)
            };
            using var host = new ReplayOfflineHost(world);
            host.Begin(header); world.MapIndex = 0; world.Map.LoadEmptyChunkForTest(12, 15);
            var entry = new PacketBuilder(0x1B, false).U32(1).U32(0).U16(0x190)
                .U16(100).U16(120).U16(0).U8(3).Zero(19).Build();
            using var output = new MemoryStream();
            using var sink = new ReplayRecordingSink(output, header, id => production.GetPacketLength(id));
            using var clock = new ReplayClock(header, ReplayClockMode.Capture);
            using var scope = new ReplayCaptureScope(sink);
            clock.Latch(123);
            var delivered = PacketPipe.Deliver(world, SpanBufferMode.New, read, compressed, entry);
            Assert.Equal(1, delivered.Packets); Assert.Equal(0, delivered.Disconnects); Assert.NotNull(world.Player);
            Assert.Equal((ushort)100, world.Player.X);
            scope.Complete(); output.Position = 0;
            using var reader = ReplayReader.Open(output, new());
            int count = 0, outgoing = 0;
            ulong cause = 0;
            while (reader.ReadNext(out var e))
            {
                if (e.Kind == ReplayEventKind.ServerPacket)
                {
                    cause = e.Sequence;
                    Assert.Equal(123UL, e.ServerPacket.ReceivedUs); Assert.Equal(123UL, e.TimeUs);
                    Assert.Equal(entry, e.ServerPacket.Bytes.ToArray()); count++;
                }
                if (e.Kind == ReplayEventKind.OutgoingPacket)
                {
                    Assert.Equal(cause, e.OutgoingPacket.CauseSequence);
                    Assert.Equal(host.Effects.Outgoing(outgoing++).ToArray(), e.OutgoingPacket.Bytes.ToArray());
                    Assert.Equal(ReplayOutgoingDisposition.Suppressed, e.OutgoingPacket.Disposition);
                }
            }
            Assert.Equal(1, count);
            Assert.Equal(host.Effects.OutgoingCount, outgoing); Assert.True(outgoing >= 4);
        }
        finally { world.Clear(); world.ReleasePools(); Settings.GlobalSettings.ReplaySchedule = before; }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TimerAndPostDrawOutgoingHaveValidNormalizedPhases(bool afterDraw)
    {
        using var seam = new GameSeam();
        bool before = Settings.GlobalSettings.ReplaySchedule;
        Settings.GlobalSettings.ReplaySchedule = true;
        try
        {
            var header = ReplayCaptureTests.Header() with { Clocks = ReplayClock.Inventory() };
            using var output = new MemoryStream();
            using var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length);
            using var clock = new ReplayClock(header, ReplayClockMode.Capture);
            using var scope = new ReplayCaptureScope(sink);
            var entry = ReplayCaptureTests.Entry(); ReplayCaptureScope.Received(entry.Length); ReplayCaptureScope.Dispatch(entry);
            var time = new GameTime(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));
            if (afterDraw) ReplayClock.BeforeClientDraw(time, skipped: true); else ReplayClock.BeforeClientUpdate(time);
            ReplayCaptureScope.Outgoing(new byte[] { 0x73, 19 }, ReplayOutgoingDisposition.Suppressed);
            scope.Complete(); output.Position = 0;
            using var reader = ReplayReader.Open(output, new());
            int count = 0;
            while (reader.ReadNext(out var e))
                if (e.Kind == ReplayEventKind.OutgoingPacket)
                {
                    Assert.Equal(ReplayPhase.AfterUpdate, e.Phase); Assert.Equal(2UL, e.FrameId);
                    Assert.Equal(1000UL, e.TimeUs); Assert.Equal(2UL, e.OutgoingPacket.CauseSequence); count++;
                }
            Assert.Equal(1, count);
        }
        finally { Settings.GlobalSettings.ReplaySchedule = before; }
    }

    [Fact]
    public void FailedSendRingAdmissionCannotFinalizeEnqueuedAudit()
    {
        using var seam = new GameSeam();
        bool before = Settings.GlobalSettings.ReplaySchedule;
        bool? rings = NetRings.OnOverride;
        NetClient client = null;
        try
        {
            Settings.GlobalSettings.ReplaySchedule = true; NetRings.OnOverride = true;
            client = new NetClient(); client.Load(PacketPipe.Version, ClassicUO.Network.Encryption.EncryptionType.NONE);
            client.AttachSocket(new SendSocket());
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            Assert.NotNull(typeof(NetClient).GetField("_sendRing", flags).GetValue(client));
            typeof(NetClient).GetField("_sendExhausted", flags).SetValue(client, true);
            var header = ReplayCaptureTests.Header() with { Clocks = ReplayClock.Inventory() };
            using var output = new MemoryStream();
            using var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length);
            using var clock = new ReplayClock(header, ReplayClockMode.Capture);
            using var scope = new ReplayCaptureScope(sink);
            var entry = ReplayCaptureTests.Entry(); ReplayCaptureScope.Received(entry.Length); ReplayCaptureScope.Dispatch(entry);
            client.Send(new byte[] { 0x73, 19 });
            Assert.Throws<InvalidDataException>(() => scope.Complete());
            output.Position = 0; Assert.Throws<InvalidDataException>(() => ReplayReader.Open(output, new()));
        }
        finally
        {
            client?.Disconnect();
            if (client != null)
            {
                client.ReceiveRing?.Dispose();
                ((NetRing)typeof(NetClient).GetField("_sendRing", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(client))?.Dispose();
            }
            NetRings.OnOverride = rings; Settings.GlobalSettings.ReplaySchedule = before;
        }
    }

    [Fact]
    public void CompletionDetachesCaptureHooks()
    {
        using var seam = new GameSeam();
        bool before = Settings.GlobalSettings.ReplaySchedule;
        Settings.GlobalSettings.ReplaySchedule = true;
        try
        {
            var header = ReplayCaptureTests.Header() with { Clocks = ReplayClock.Inventory() };
            using var output = new MemoryStream();
            using var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length);
            using var clock = new ReplayClock(header, ReplayClockMode.Capture);
            using var scope = new ReplayCaptureScope(sink);
            var entry = ReplayCaptureTests.Entry(); ReplayCaptureScope.Received(entry.Length); ReplayCaptureScope.Dispatch(entry);
            scope.Complete();
            Assert.False(ReplayCaptureScope.On);
        }
        finally { Settings.GlobalSettings.ReplaySchedule = before; }
    }

    [Fact]
    public void ActiveReceiveDispatchAndScheduleHooksAllocateNothing()
    {
        using var seam = new GameSeam();
        bool before = Settings.GlobalSettings.ReplaySchedule;
        Settings.GlobalSettings.ReplaySchedule = true;
        try
        {
            var header = ReplayCaptureTests.Header() with { Clocks = ReplayClock.Inventory() };
            using var output = new MemoryStream();
            using var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length, maxEvents: 16384);
            using var clock = new ReplayClock(header, ReplayClockMode.Capture);
            using var scope = new ReplayCaptureScope(sink);
            var entry = ReplayCaptureTests.Entry(); ReplayCaptureScope.Received(entry.Length); ReplayCaptureScope.Dispatch(entry);
            byte[] ping = new byte[] { 0x73, 9 }; var time = new GameTime(TimeSpan.Zero, TimeSpan.Zero);
            AllocationAssert.Zero(() =>
            {
                ReplayClock.BeforeClientUpdate(time);
                ReplayCaptureScope.Received(ping.Length); ReplayCaptureScope.Dispatch(ping);
                ReplayClock.BeforeClientDraw(time);
            });
            scope.Complete();
        }
        finally { Settings.GlobalSettings.ReplaySchedule = before; }
    }
}
#endif
