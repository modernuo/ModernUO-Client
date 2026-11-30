#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using ClassicUO.Network.Harness;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class ReplayImportTests
{
    internal static byte[] Transport(int chunk, bool compressed = true, bool close = true)
    {
        using var data = new MemoryStream();
        using (var writer = new CaptureWriter(data, 0x07006700))
        {
            writer.Connect(0);
            writer.Outbound(0, 0, 0, new byte[] { 0x80, 0xAB, 0xAB });
            writer.Inbound(0, 0, 0, false, 1, new byte[] { 0x8C, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });
            writer.Disconnect(0, 0, 0);
            writer.Connect(1);
            writer.Inbound(1, 1, 0, false, 0, ReplayCaptureTests.Entry());
            var house = new byte[] { 0xD8, 0, 8, 0x78, 0x9C, 0xAB, 0xCD, 0xEF };
            var bytes = new byte[] { 0x55, 0x73, 9 }.Concat(house).ToArray();
            if (compressed) bytes = NetDrainTests.HuffmanEncode(bytes);
            for (int i = 0; i < bytes.Length; i += chunk)
                writer.Inbound(1, 2, 999999, compressed, 99, bytes.AsSpan(i, Math.Min(chunk, bytes.Length - i)));
            if (close) writer.Disconnect(1, 3, 1000000);
        }
        return data.ToArray();
    }

    internal static byte[] Import(byte[] transport)
    {
        using var input = new MemoryStream(transport);
        using var output = new MemoryStream();
        var production = new ClassicUO.Network.PacketsTable((ClassicUO.Utility.ClientVersion)0x07006700);
        ReplayTransportImporter.Import(input, output, ReplayCaptureTests.Header(ReplayCaptureMode.Imported),
            id => production.GetPacketLength(id), new ReplayClientTransportDecoder(), 1);
        return output.ToArray();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TransportChunkingNormalizesSamePacketSequence(bool compressed)
    {
        var whole = Import(Transport(1024, compressed));
        Assert.Equal(whole, Import(Transport(1, compressed)));
        Assert.Equal(whole, Import(Transport(2, compressed)));
        using var input = new MemoryStream(whole);
        using var reader = ReplayReader.Open(input, new());
        Assert.Equal(ReplayProvenance.Normalized, reader.Header.Provenance);
        Assert.Equal(ReplayCaptureMode.Imported, reader.Header.CaptureMode);
        Assert.Equal("normalized-16000us-v1", reader.Header.UpdatePolicy);
        Assert.Equal("none", reader.Header.DrawPolicy);
        Assert.Equal("normalized-decoded-prefix-v1", reader.Header.InputPolicy);
        int packets = 0;
        while (reader.ReadNext(out var e))
        {
            Assert.NotEqual(ReplayEventKind.OutgoingPacket, e.Kind);
            if (e.Kind != ReplayEventKind.ServerPacket) continue;
            Assert.Equal((ulong)packets * 16000, e.TimeUs);
            Assert.Equal(e.TimeUs, e.ServerPacket.ReceivedUs);
            if (packets == 3) Assert.Equal(new byte[] { 0xD8, 0, 8, 0x78, 0x9C, 0xAB, 0xCD, 0xEF }, e.ServerPacket.Bytes.ToArray());
            packets++;
        }
        Assert.Equal(4, packets);
    }

    [Fact]
    public void IncompleteStreamRejectsInsteadOfFinalizingPrefix()
    {
        Assert.Throws<InvalidDataException>(() => Import(Transport(1, close: false)));
        var bytes = Transport(1024);
        for (int i = 1; i <= 13; i++)
            Assert.Throws<InvalidDataException>(() => Import(bytes[..^i]));
    }

    [Fact]
    public void UnknownDialectAndExactProvenanceRejectBeforeOutput()
    {
        foreach (var header in new[]
        {
            ReplayCaptureTests.Header(ReplayCaptureMode.Imported) with { ProtocolDialect = "guess" },
            ReplayCaptureTests.Header() with { Provenance = ReplayProvenance.Exact }
        })
        {
            using var input = new MemoryStream(Transport(1));
            using var output = new MemoryStream();
            Assert.Throws<InvalidDataException>(() => ReplayTransportImporter.Import(input, output, header,
                ReplayCaptureTests.Length, new ReplayClientTransportDecoder(), 1));
            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void CompressedSymbolAtByteBoundaryStillRequiresTerminal()
    {
        var decoder = new ReplayClientTransportDecoder();
        Span<byte> output = stackalloc byte[8];
        // Four zero symbols are 00 00 00 00; this byte has no Huffman terminal.
        Assert.Equal(4, decoder.Decode(0, output));
        Assert.False(decoder.Complete);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void GameConnectionLoginPrefixNeverEntersCanonicalOutput(bool compressed)
    {
        byte[] canary = System.Text.Encoding.ASCII.GetBytes("t10_account_password_prefix_canary");
        byte[] Recording(bool prefix)
        {
            using var stream = new MemoryStream();
            using (var writer = new CaptureWriter(stream, 0x07006700))
            {
                writer.Connect(1);
                var packets = ReplayCaptureTests.Entry();
                if (prefix)
                {
                    var list = new byte[3 + canary.Length]; list[0] = 0xA9;
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(1), (ushort)list.Length);
                    canary.CopyTo(list, 3);
                    packets = list.Concat(new byte[] { 0xBD, 0, 3, 0xB9, 0, 0, 0, 0 }).Concat(packets).ToArray();
                }
                if (compressed) packets = NetDrainTests.HuffmanEncode(packets);
                for (int i = 0; i < packets.Length; i++) writer.Inbound(1, 99, 12345, compressed, 3, packets.AsSpan(i, 1));
                writer.Disconnect(1, 100, 12346);
            }
            return stream.ToArray();
        }
        byte[] clean = Import(Recording(false));
        byte[] imported = Import(Recording(true));
        Assert.Equal(clean, imported);
        using var result = new MemoryStream(imported);
        using var reader = ReplayReader.Open(result, new());
        int count = 0;
        while (reader.ReadNext(out var e))
        {
            Assert.True(e.Payload.IndexOf(canary) < 0);
            if (e.Kind == ReplayEventKind.ServerPacket) { Assert.Equal(0x1B, e.ServerPacket.Bytes[0]); count++; }
        }
        Assert.Equal(1, count);
    }
}
#endif
