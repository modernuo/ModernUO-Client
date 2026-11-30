#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using ClassicUO.Replay;
using ClassicUO.UnitTests.TestSupport;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class ReplayCaptureTests
{
    internal static ReplayHeader Header(ReplayCaptureMode mode = ReplayCaptureMode.FullClient)
    {
        var table = new[]
        {
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x1B, 37),
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x55, 1),
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x73, 2),
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0xD8, -1, 1),
            new ReplayPacketDefinition(ReplayPacketDirection.Client, 0x02, 7),
            new ReplayPacketDefinition(ReplayPacketDirection.Client, 0x73, 2)
        };
        return ReplayFormatTests.Header() with
        {
            Provenance = ReplayProvenance.Normalized, CaptureMode = mode,
            WireVersion = new(7, 0, 103, 0), ProtocolDialect = "uo-classic",
            PacketTable = table, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(table)
        };
    }

    internal static byte[] Entry()
    {
        var p = new byte[37]; p[0] = 0x1B;
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(1), Header().Bootstrap.PlayerSerial);
        return p;
    }

    internal static int Length(byte id) => id switch { 0x1B => 37, 0x55 => 1, 0x73 => 2, 0xD8 => -1, 0x02 => 7, _ => -2 };

    [Fact]
    public void HeaderBeforeFirstWorldPacket()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        Assert.Equal("CUORPLY1"u8.ToArray(), output.ToArray()[..8]);
        sink.Server(Entry(), 0, 0, 1);
        sink.EndFrame(0, 1); sink.Complete(0);
        output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        Assert.True(reader.ReadNext(out var begin));
        Assert.Equal(ReplayEventKind.BeginWorld, begin.Kind);
        Assert.True(reader.ReadNext(out var packet));
        Assert.Equal(0x1B, packet.ServerPacket.Bytes[0]);
    }

    [Fact]
    public void DecodedReceiveAndDispatchTimesPreserved()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 120, 220, 1);
        sink.Server(new byte[] { 0x73, 19 }, 230, 500, 1);
        sink.EndFrame(500, 1); sink.Complete(500);
        output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        var seen = 0;
        while (reader.ReadNext(out var e))
        {
            if (e.Kind != ReplayEventKind.ServerPacket) continue;
            Assert.Equal(ReplayPhase.Packet, e.Phase);
            Assert.Equal(seen == 0 ? 120UL : 230UL, e.ServerPacket.ReceivedUs);
            Assert.Equal(seen++ == 0 ? 220UL : 500UL, e.TimeUs);
        }
        Assert.Equal(2, seen);
    }

    [Fact]
    public void SpanCopiedBeforeReuse()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        var entry = Entry(); sink.Server(entry, 0, 0, 1); entry.AsSpan().Fill(0xCC);
        sink.EndFrame(0, 1); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.ServerPacket) Assert.Equal(Entry(), e.ServerPacket.Bytes.ToArray());
    }

    [Theory]
    [InlineData(0x80)] [InlineData(0x91)] [InlineData(0x8C)] [InlineData(0xEF)]
    [InlineData(0xCF)] [InlineData(0xA9)] [InlineData(0xB3)] [InlineData(0x00)]
    public void OutboundSecretsNeverStored(int id)
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 0, 0, 1);
        var p = Enumerable.Repeat((byte)0xAB, 65).ToArray(); p[0] = (byte)id;
        Assert.Throws<InvalidDataException>(() => sink.Outgoing(p, 0, 1, ReplayPhase.Packet));
        Assert.Throws<InvalidDataException>(() => sink.Complete(0));
        Assert.DoesNotContain(Convert.ToHexString(p), Convert.ToHexString(output.ToArray()));
    }

    [Fact]
    public void AllInWorldOutgoingCapturedWithCause()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        ulong packetCause = sink.Server(Entry(), 0, 0, 1);
        sink.Outgoing(new byte[] { 0x73, 9 }, 0, 1, ReplayPhase.Packet);
        ulong actionCause = sink.Action(new(ReplayActionKind.Turn, ReplayActionOrigin.User, 0, 0, 1, 0, 2, 0, 0, 0), 0, 1);
        sink.Outgoing(new byte[] { 2, 2, 3, 0, 0, 0, 0 }, 0, 1, ReplayPhase.LocalInput);
        sink.EndFrame(0, 1); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        int count = 0;
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.OutgoingPacket)
            {
                Assert.Equal(count++ == 0 ? packetCause : actionCause, e.OutgoingPacket.CauseSequence);
                Assert.Equal(ReplayOutgoingDisposition.Enqueued, e.OutgoingPacket.Disposition);
            }
        Assert.Equal(2, count);
    }

    [Theory]
    [InlineData(ReplayActionKind.Renderer, 1)]
    [InlineData(ReplayActionKind.Tier, 2)]
    [InlineData(ReplayActionKind.Setting, 0)]
    [InlineData(ReplayActionKind.Profile, 0)]
    public void LocalRendererTierWindowSettingsRecorded(ReplayActionKind kind, long value)
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 0, 0, 1);
        var a = new ReplayAction(kind, ReplayActionOrigin.User, 0, 0, 0, 0, value, 0, 0, 0);
        sink.Action(a, 0, 1, kind == ReplayActionKind.Setting ? "Gpu"u8 : default);
        sink.EndFrame(0, 1); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        int count = 0;
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.ClientAction) { Assert.Equal(a, e.ClientAction); count++; }
        Assert.Equal(1, count);
    }

    [Fact]
    public void OverflowOrKillLeavesUnfinalizedFile()
    {
        using var output = new MemoryStream();
        using (var sink = new ReplayRecordingSink(output, Header(), Length, maxEvents: 2))
        {
            sink.Server(Entry(), 0, 0, 1);
            Assert.Throws<InvalidDataException>(() => sink.Server(new byte[] { 0x55 }, 0, 0, 1));
            Assert.Throws<InvalidDataException>(() => sink.Complete(0));
        }
        output.Position = 0;
        Assert.Throws<InvalidDataException>(() => ReplayReader.Open(output, new()));
    }

    [Fact]
    public void MissingPrefixCannotPretendSnapshot()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        Assert.Throws<InvalidDataException>(() => sink.Server(new byte[] { 0x55 }, 0, 0, 1));
        Assert.Throws<InvalidDataException>(() => sink.Complete(0));
    }

    [Fact]
    public void ExactLabelRefusedWithoutIndependentSourceObserver()
    {
        using var output = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => new ReplayRecordingSink(output,
            Header() with { Provenance = ReplayProvenance.Exact }, Length));
        Assert.Equal(0, output.Length);
    }
}
#endif
