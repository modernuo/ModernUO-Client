#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Text;
using ClassicUO.Network.Harness;
using ClassicUO.Replay;
using Uo.Net.Cli;
using Uo.Replay;
using Xunit;
namespace ClassicUO.UnitTests.Replay;
[Collection(nameof(ClassicUO.UnitTests.Network.SpanBuffersCollection))]
public class ReplayT10Fix1RegressionTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void RealSuccessfulEnqueueMustBeCaptured(bool useRing)
    {
        using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
        bool previous = ClassicUO.Configuration.Settings.GlobalSettings.ReplaySchedule;
        var rings = ClassicUO.Network.NetRings.OnOverride;
        ClassicUO.Configuration.Settings.GlobalSettings.ReplaySchedule = true;
        ClassicUO.Network.NetRings.OnOverride = useRing;
        var pair = ClassicUO.UnitTests.Network.Packets.OutgoingPacketTests.Connected();
        try
        {
            var header = ReplayCaptureTests.Header() with { Clocks = ReplayClock.Inventory() };
            using var output = new MemoryStream();
            using var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length);
            using var clock = new ReplayClock(header, ReplayClockMode.Capture);
            using var scope = new ReplayCaptureScope(sink);
            byte[] entry = ReplayCaptureTests.Entry();
            ReplayCaptureScope.Received(entry.Length); ReplayCaptureScope.Dispatch(entry);
            byte[] ping = new byte[] { 0x73, 19 };
            pair.client.Send(ping); pair.client.Flush();
            Assert.Equal(ping, pair.socket.Bytes.ToArray());
            scope.Complete(); output.Position = 0;
            using var reader = ReplayReader.Open(output, new());
            int count = 0;
            ulong cause = 0;
            while (reader.ReadNext(out var e))
            {
                if (e.Kind == ReplayEventKind.ServerPacket) cause = e.Sequence;
                if (e.Kind == ReplayEventKind.OutgoingPacket)
                {
                    Assert.NotEqual(0UL, cause);
                    Assert.Equal(cause, e.OutgoingPacket.CauseSequence);
                    Assert.Equal(ReplayOutgoingDisposition.Enqueued, e.OutgoingPacket.Disposition);
                    Assert.Equal(pair.socket.Bytes.ToArray(), e.OutgoingPacket.Bytes.ToArray());
                    Assert.Equal(ReplayPhase.Packet, e.Phase);
                    count++;
                }
            }
            Assert.Equal(1, count);
        }
        finally
        {
            pair.client.Disconnect();
            pair.client.ReceiveRing?.Dispose();
            ((ClassicUO.Network.NetRing)typeof(ClassicUO.Network.NetClient).GetField("_sendRing",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(pair.client))?.Dispose();
            ClassicUO.Configuration.Settings.GlobalSettings.ReplaySchedule = previous;
            ClassicUO.Network.NetRings.OnOverride = rings;
        }
    }
    public static System.Collections.Generic.IEnumerable<object[]> MetadataCanaries()
    {
        foreach (int mode in new[] { 0, 1, 2 })
        foreach (string key in new[] { "connection", "relay_token", "profilespath", "future_unknown_inventory" })
        foreach (bool profile in new[] { false, true })
            yield return new object[] { mode, key, profile };
    }

    [Theory]
    [MemberData(nameof(MetadataCanaries))]
    public void SensitiveMetadataRejectedBeforeAnyHeader(int mode, string key, bool profile)
    {
        const string canary = "synthetic_account_secret_endpoint_canary";
        string value = key == "connection" ? $"uo://{canary}:synthetic_password@login.example.invalid:2593"
            : key == "profilespath" ? $"C:/synthetic-profiles/{canary}/synthetic-shard" : canary;
        var header = Header(mode);
        var setting = new ReplaySetting(key, ReplayValueType.Text, value);
        header = profile ? header with { Profile = header.Profile.Append(setting).ToArray() }
            : header with { Settings = header.Settings.Append(setting).ToArray() };
        Refuse(mode, header);
    }

    [Theory]
    [InlineData("renderer", ReplayValueType.Text, "synthetic_account_secret_endpoint_canary", false)]
    [InlineData("renderer", ReplayValueType.Text, "Legacy/synthetic_account", false)]
    [InlineData("renderer", ReplayValueType.Boolean, "true", false)]
    [InlineData("shadows", ReplayValueType.Text, "synthetic_account_secret_endpoint_canary", true)]
    [InlineData("fps", ReplayValueType.Text, "synthetic_account_secret_endpoint_canary", false)]
    [InlineData("fps", ReplayValueType.Int64, "-1", false)]
    [InlineData("fps", ReplayValueType.Int64, "060", false)]
    [InlineData("screen_scale", ReplayValueType.FloatBits, "7fc00000", false)]
    [InlineData("window_size", ReplayValueType.Text, "[800,600,42]", false)]
    [InlineData("window_size", ReplayValueType.Text, "[800,\"synthetic_account\"]", false)]
    public void SupportedInventoryNameCannotCarryArbitraryValue(string key, ReplayValueType type, string value, bool profile)
    {
        for (int mode = 0; mode < 3; mode++)
        {
            var header = Header(mode);
            var entry = new ReplaySetting(key, type, value);
            header = profile ? header with { Profile = new[] { entry } }
                : header with { Settings = new[] { entry } };
            Refuse(mode, header);
        }
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void SupportedNumericAndEnumInventoryRoundTrips(int mode)
    {
        var header = Header(mode) with
        {
            Settings = new[] { new ReplaySetting("world_renderer", ReplayValueType.Text, "gpu"),
                new ReplaySetting("fps", ReplayValueType.Int64, "60"),
                new ReplaySetting("window_size", ReplayValueType.Text, "[800,600]"),
                new ReplaySetting("screen_scale", ReplayValueType.FloatBits, "3f800000") }
        };
        using var output = new MemoryStream();
        Record(mode, output, header);
        output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        Assert.Equal(header.Settings, reader.Header.Settings);
        reader.ValidateComplete();
    }

    private static ReplayHeader Header(int mode) => ReplayCaptureTests.Header(mode == 0
        ? ReplayCaptureMode.FullClient : mode == 1 ? ReplayCaptureMode.Headless : ReplayCaptureMode.Imported);

    private static void Refuse(int mode, ReplayHeader header)
    {
        using var output = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => Record(mode, output, header));
        Assert.Equal(0, output.Length);
    }

    private static void Record(int mode, Stream output, ReplayHeader header)
    {
        if (mode == 0)
        {
            using var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length);
            sink.Server(ReplayCaptureTests.Entry(), 0, 0, 1); sink.EndFrame(0, 1); sink.Complete(0);
        }
        else if (mode == 1)
        {
            using var adapter = new ReplayHeadlessTapAdapter(output, header);
            adapter.Observe(false, ReplayCaptureTests.Entry(), true); adapter.Complete();
        }
        else
        {
            using var input = new MemoryStream(ReplayImportTests.Transport(1));
            ReplayTransportImporter.Import(input, output, header, ReplayCaptureTests.Length, new ReplayClientTransportDecoder(), 1);
        }
    }

    private static byte[] RawTransport(Action<BinaryWriter> records)
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8, true);
        writer.Write("CUONETC1"u8); writer.Write(1); writer.Write(0x07006700u);
        Record(writer, 1); records(writer); Record(writer, 4); return data.ToArray();
    }
    private static void Record(BinaryWriter writer, byte kind)
    { writer.Write(kind); writer.Write(1); writer.Write(0u); writer.Write(0u); }
    private static void Inbound(BinaryWriter writer, byte flag, byte[] bytes)
    { Record(writer, 2); writer.Write(flag); writer.Write(0); writer.Write(bytes.Length); writer.Write(bytes); }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void InvalidCompressionOrPartialPacketRejects(int variant)
    {
        byte[] data = RawTransport(writer =>
        {
            var entry = ReplayCaptureTests.Entry();
            if (variant == 0) Inbound(writer, 2, entry);
            else if (variant == 1)
            {
                Inbound(writer, 1, ClassicUO.UnitTests.Network.NetDrainTests.HuffmanEncode(entry));
                Inbound(writer, 0, new byte[] { 0x55 });
            }
            else if (variant == 2)
            {
                Inbound(writer, 0, entry[..10]);
                Inbound(writer, 1, ClassicUO.UnitTests.Network.NetDrainTests.HuffmanEncode(entry[10..]));
            }
            else
            {
                Inbound(writer, 0, entry);
                Inbound(writer, 0, new byte[] { 0xD8, 0 });
            }
        });
        Assert.Throws<InvalidDataException>(() => ReplayImportTests.Import(data));
    }
}
#endif
