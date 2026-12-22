#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Threading;
using ClassicUO.Game;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed partial class ReplaySessionTests
{
    [Fact]
    public void DisposedEpochCallbackRejected()
    {
        int publications = 0;
        using var first = new ReplayEpoch(1, 7);
        var lease = first.Acquire();
        lease.Publish(() => publications++);
        first.Dispose();
        using var next = new ReplayEpoch(1, 8);
        Assert.Throws<ObjectDisposedException>(() => lease.Publish(() => publications++));
        Assert.Throws<InvalidDataException>(() => next.Require(lease));
        Assert.Equal(1, publications);
        next.Acquire().Publish(() => publications++);
        Assert.Equal(2, publications);
    }

    [Fact]
    public void WorkerCannotPublishEvenWithCurrentEpoch()
    {
        using var epoch = new ReplayEpoch(1, 7);
        var lease = epoch.Acquire();
        int publications = 0;
        Exception error = null;
        var worker = new Thread(() => { error = Xunit.Record.Exception(() => lease.Publish(() => publications++)); });
        worker.Start(); worker.Join();
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, publications);
    }

    [Fact]
    public void OutgoingAuditIsNotSecondAction()
    {
        using var seam = new GameSeam(mapBlocks: 16);
        using var clock = new ReplayClock(ReplayClockTests.Header(), ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true });
        host.Begin(HostHeader());
        using var epoch = new ReplayEpoch(1, 7);
        using var audit = new ReplayOutgoingAudit(host, epoch.Acquire());
        clock.Latch(12345);
        host.BeginClientAction(1);
        NetClient.Socket.Send(new byte[] { 0x73, 0x22 });
        clock.Latch(99999);
        Match(audit, new byte[] { 0x73, 0x22 }, 1, 12345, 1);
        audit.RequireComplete();
        Assert.Equal(1, host.Effects.OutgoingCount);
        Assert.Throws<InvalidDataException>(() => Match(audit, new byte[] { 0x73, 0x22 }, 1, 12345, 1));
    }

    [Theory]
    [InlineData(0, 12345, 1, 0x22)]
    [InlineData(1, 12346, 1, 0x22)]
    [InlineData(1, 12345, 2, 0x22)]
    [InlineData(1, 12345, 1, 0x23)]
    public void OutgoingAuditRejectsOrdinalTimeCauseOrBytes(int ordinal, int time, int cause, int value)
    {
        using var seam = new GameSeam(mapBlocks: 16);
        using var clock = new ReplayClock(ReplayClockTests.Header(), ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true });
        host.Begin(HostHeader());
        using var epoch = new ReplayEpoch(1, 7);
        using var audit = new ReplayOutgoingAudit(host, epoch.Acquire());
        clock.Latch(12345); host.BeginClientAction(1);
        NetClient.Socket.Send(new byte[] { 0x73, 0x22 });
        Assert.Throws<InvalidDataException>(() => Match(audit, new byte[] { 0x73, (byte)value }, (ulong)ordinal, (ulong)time, (ulong)cause));
    }

    [Fact]
    public void UnmatchedOutgoingAndDisposedAuditFailClosed()
    {
        using var seam = new GameSeam(mapBlocks: 16);
        using var clock = new ReplayClock(ReplayClockTests.Header(), ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true });
        host.Begin(HostHeader());
        using var epoch = new ReplayEpoch(1, 7);
        using var audit = new ReplayOutgoingAudit(host, epoch.Acquire());
        host.BeginClientAction(1); NetClient.Socket.Send(new byte[] { 0x73, 0x22 });
        Assert.Throws<InvalidDataException>(audit.RequireComplete);
        epoch.Dispose();
        Assert.Throws<ObjectDisposedException>(() => Match(audit, new byte[] { 0x73, 0x22 }, 1, 0, 1));
    }

    private static ReplayHeader HostHeader()
    {
        var table = new PacketsTable(PacketPipe.Version);
        var rows = new[] { new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x1B, table.GetPacketLength(0x1B)) };
        return ReplayManifestTests.Header() with { WireVersion = new(7, 0, 13, 0), PacketTable = rows,
            PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(rows), Clocks = ReplayClock.Inventory(),
            Bootstrap = new(1, 0, 0, 0, 0, true) };
    }

    [Fact]
    public void OutgoingAuditPreservesPortableOrdinalsWithoutInventingOneBasedNumbering()
    {
        using var seam = new GameSeam(mapBlocks: 16);
        using var clock = new ReplayClock(ReplayClockTests.Header(), ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true }); host.Begin(HostHeader());
        using var epoch = new ReplayEpoch(1, 7); using var audit = new ReplayOutgoingAudit(host, epoch.Acquire());
        host.BeginClientAction(1); NetClient.Socket.Send(new byte[] { 0x73, 0x22 });
        Match(audit, new byte[] { 0x73, 0x22 }, 37, 0, 1);
        host.BeginClientAction(2); NetClient.Socket.Send(new byte[] { 0x73, 0x23 });
        Assert.Throws<InvalidDataException>(() => Match(audit, new byte[] { 0x73, 0x23 }, 36, 0, 2));
        Match(audit, new byte[] { 0x73, 0x23 }, 38, 0, 2); audit.RequireComplete();
    }

    private static void Match(ReplayOutgoingAudit audit, byte[] packet, ulong ordinal, ulong time, ulong cause)
    {
        Span<byte> bytes = stackalloc byte[256];
        int n = ReplayPayloads.OutgoingPacket(bytes, ordinal, time, 0, cause, ReplayOutgoingDisposition.Suppressed, packet);
        audit.Match(new ReplayEvent(ReplayEventKind.OutgoingPacket, 10, 99999, 0, ReplayPhase.AfterUpdate, bytes[..n]));
    }
}
#endif
