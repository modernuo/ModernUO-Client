#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Uo.Net;
using Uo.Net.Cli;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class ReplayHeadlessCaptureTests
{
    private sealed class Sink : WorldSinkBase { }
    private delegate void DecodedDispatch(ReadOnlySpan<byte> packet);

    [Fact]
    public void TapCapturesUnhandledPackets()
    {
        var table = new[] { new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x1B, 37),
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x54, 12) };
        var header = ReplayCaptureTests.Header(ReplayCaptureMode.Headless) with
        { PacketTable = table, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(table) };
        using var output = new MemoryStream();
        using var adapter = new ReplayHeadlessTapAdapter(output, header);
        using var client = new ClassicClient(new Sink());
        client.Tap = adapter.Observe;
        var sound = new byte[12]; sound[0] = 0x54; sound[5] = 23;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var dispatch = typeof(ClassicClient).GetMethod("Dispatch", flags).CreateDelegate<DecodedDispatch>(client);
        dispatch(ReplayCaptureTests.Entry()); dispatch(sound);
        adapter.Complete(); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        Assert.Equal("normalized-16000us-v1", reader.Header.UpdatePolicy);
        Assert.Equal("none", reader.Header.DrawPolicy);
        Assert.Equal("normalized-decoded-prefix-v1", reader.Header.InputPolicy);
        int count = 0;
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.ServerPacket && e.ServerPacket.Bytes[0] == 0x54)
            { Assert.Equal(sound, e.ServerPacket.Bytes.ToArray()); count++; }
        Assert.Equal(1, count);
    }

    [Fact]
    public void UnsupportedEncryptedHeadlessConnectionsRejectBeforeHeader()
    {
        using var output = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => new ReplayHeadlessTapAdapter(output,
            ReplayCaptureTests.Header(ReplayCaptureMode.Headless), encrypted: true));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void OfflineCommandRejectsPacketsMissingFromMetadata()
    {
        string directory = Path.Combine(Path.GetTempPath(), "replay-t10-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string metadata = Path.Combine(directory, "metadata.cuoreplay"), input = Path.Combine(directory, "decoded.bin"),
                output = Path.Combine(directory, "output.cuoreplay");
            var table = new[] { new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x55, 1) };
            var header = ReplayCaptureTests.Header(ReplayCaptureMode.Headless) with
            { PacketTable = table, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(table) };
            using (var file = File.Create(metadata))
            using (var writer = new ReplayWriter(file, header, new()))
            {
                byte[] payload = new byte[24]; ReplayPayloads.World(payload, 1, 0, 0);
                writer.Append(new(ReplayEventKind.BeginWorld, 1, 0, 1, ReplayPhase.BeforeUpdate, payload));
                writer.Append(new(ReplayEventKind.ServerPacket, 2, 0, 1, ReplayPhase.Packet,
                    new byte[] { 1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0x55 }));
                writer.Append(new(ReplayEventKind.FrameEnd, 3, 0, 1, ReplayPhase.FrameEnd, default));
                writer.Append(new(ReplayEventKind.EndWorld, 4, 0, 1, ReplayPhase.FrameEnd, payload)); writer.Complete();
            }
            using (var file = File.Create(input))
            using (var writer = new BinaryWriter(file)) { var p = ReplayCaptureTests.Entry(); writer.Write(p.Length); writer.Write(p); }
            // The metadata template's allowed packet subset must explicitly contain the decoded source's ids.
            Assert.Equal(1, ReplayRecordCommand.Run(new[] { "replay-record", "--metadata", metadata, "--input", input, "--output", output }));
            Assert.True(File.Exists(output));
            using var failed = File.OpenRead(output);
            Assert.Throws<InvalidDataException>(() => ReplayReader.Open(failed, new()));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void ExplicitLocalActionOwnsSubsequentOutgoing()
    {
        using var output = new MemoryStream();
        using var adapter = new ReplayHeadlessTapAdapter(output, ReplayCaptureTests.Header(ReplayCaptureMode.Headless));
        adapter.Observe(false, ReplayCaptureTests.Entry(), true);
        adapter.Action(new(ReplayActionKind.Turn, ReplayActionOrigin.User, 0, 0, 1, 0, 2, 0, 0, 0));
        adapter.Observe(true, new byte[] { 2, 2, 1, 0, 0, 0, 0 }, true);
        adapter.Complete(); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        ulong action = 0; int count = 0;
        while (reader.ReadNext(out var e))
        {
            if (e.Kind == ReplayEventKind.ClientAction) action = e.Sequence;
            if (e.Kind == ReplayEventKind.OutgoingPacket)
            { Assert.Equal(action, e.OutgoingPacket.CauseSequence); Assert.Equal(ReplayPhase.LocalInput, e.Phase); count++; }
        }
        Assert.Equal(1, count);
    }

    [Fact]
    public void OfflineCommandCreatesNormalizedRecordingWithoutCredentials()
    {
        string directory = Path.Combine(Path.GetTempPath(), "replay-t10-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string metadata = Path.Combine(directory, "metadata.cuoreplay"), input = Path.Combine(directory, "decoded.bin"),
                output = Path.Combine(directory, "output.cuoreplay");
            using (var file = File.Create(metadata))
            using (var sink = new ClassicUO.Replay.ReplayRecordingSink(file,
                ReplayCaptureTests.Header(ReplayCaptureMode.Headless), ReplayCaptureTests.Length))
            { sink.Server(ReplayCaptureTests.Entry(), 0, 0, 1); sink.EndFrame(0, 1); sink.Complete(0); }
            using (var file = File.Create(input))
            using (var writer = new BinaryWriter(file)) { var p = ReplayCaptureTests.Entry(); writer.Write(p.Length); writer.Write(p); }
            Assert.Equal(0, ReplayRecordCommand.Run(new[] { "replay-record", "--metadata", metadata, "--input", input, "--output", output }));
            using var result = File.OpenRead(output);
            using var reader = ReplayReader.Open(result, new());
            Assert.Equal(ReplayProvenance.Normalized, reader.Header.Provenance);
            Assert.Equal(ReplayCaptureMode.Headless, reader.Header.CaptureMode);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
#endif
