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

    // whatever settings.json holds, the recording names the backend that was chosen from it
    [Theory]
    [InlineData("gles", "\"gles\"")]
    [InlineData("GLES", "\"gles\"")]
    [InlineData(" Fna ", "\"fna\"")]
    [InlineData("", "\"fna\"")]
    [InlineData(null, "\"fna\"")]
    [InlineData("vulkan", "\"fna\"")]
    [InlineData("SDLGPU", "\"sdlgpu\"")]
    [InlineData("auto", "\"auto\"")]
    public void GraphicsBackend_IsRecordedAsParsed(string setting, string recorded)
    {
        ReplaySetting entry = ReplayAdmission.CaptureSettings(new ClassicUO.Configuration.Settings { GraphicsBackend = setting })
            .Single(s => s.Key == "graphics_backend");
        Assert.Equal(recorded, entry.Value);
        using var sink = new ReplayRecordingSink(new MemoryStream(), Header() with { Settings = new[] { entry } }, Length);

        // the fingerprint too
        Assert.Equal(Fingerprint(recorded.Trim('"')), Fingerprint(setting));

        static byte[] Fingerprint(string backend)
        {
            var bytes = new ReplayCanonicalBuffer();
            ReplayConfigurationCodec.WriteCommon(bytes, new ClassicUO.Configuration.Settings { GraphicsBackend = backend }, new ClassicUO.Configuration.Profile());

            return bytes.Written.ToArray();
        }
    }

    // from before the setting, from when it was recorded as written, and with the first two backends
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("\"fna\"")]
    [InlineData("\"gles\"")]
    public void AnOldRecording_StillLoads(string recorded)
    {
        ReplaySetting[] settings = ReplayAdmission.CaptureSettings(new ClassicUO.Configuration.Settings { ForceDriver = 1 })
            .Where(s => s.Key is "force_driver" or "own_window").ToArray();

        if (recorded != null)
        {
            settings = settings.Append(new ReplaySetting("graphics_backend", ReplayValueType.Text, recorded)).ToArray();
        }

        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header() with { Settings = settings }, Length);
        sink.Server(Entry(), 0, 0, 1);
        sink.EndFrame(0, 1);
        sink.Complete(0);
        output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        Assert.True(reader.ReadNext(out var begin));
        Assert.Equal(ReplayEventKind.BeginWorld, begin.Kind);
    }

    [Fact]
    public void Compatibility_IsRecordedAsLegacy()
    {
        ReplaySetting[] settings = ReplayAdmission.CaptureSettings(new ClassicUO.Configuration.Settings { WorldRendererSetting = "compatibility", WorldRenderer = "legacy", GraphicsBackend = "sdlgpu" });
        Assert.Equal("legacy", settings.Single(s => s.Key == "world_renderer").Value);
        ReplayAdmission.ValidateInventories(Header() with { Settings = settings, Profile = ReplayAdmission.CaptureProfile(new ClassicUO.Configuration.Profile()) });
    }

    [Fact]
    public void AFullHeader_FromBeforeGraphicsBackend_IsThatOfFna()
    {
        ReplayHeader now = Header() with
        {
            Settings = ReplayAdmission.CaptureSettings(new ClassicUO.Configuration.Settings { GraphicsBackend = "fna" }),
            Profile = ReplayAdmission.CaptureProfile(new ClassicUO.Configuration.Profile())
        };
        ReplayHeader old = now with { Settings = now.Settings.Where(s => s.Key != "graphics_backend").ToArray() };
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidateIdentity(old, now));
        ReplayAdmission.ValidateIdentity(ReplayAdmission.CopyHeader(old), now);
        var manifest = new ReplaySceneManifest(old with { Facets = [new ReplayFacet(0, 64, 64)] }, new string('a', 64), [new ReplayMapBlock(0, 0, 0)]);
        Assert.Contains(manifest.Header.Settings, s => s.Key == "graphics_backend");
    }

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
        var packets = new System.Collections.Generic.List<byte[]>();
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.ServerPacket) packets.Add(e.ServerPacket.Bytes.ToArray());
        Assert.Equal(Entry(), Assert.Single(packets));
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

    [Fact]
    public void WindowViewportBytesAreCopied()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 0, 0, 1);
        byte[] viewport = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(viewport.AsSpan(8), 2048);
        BinaryPrimitives.WriteUInt32LittleEndian(viewport.AsSpan(12), 1536);
        sink.Action(new(ReplayActionKind.Window, ReplayActionOrigin.User, 0, 0, 0x3f800000, 0, 1024, 768, 2048, 1536), 0, 1, viewport);
        viewport.AsSpan().Fill(0xAA); sink.EndFrame(0, 1); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        int count = 0;
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.ClientAction)
            { Assert.Equal(2048u, BinaryPrimitives.ReadUInt32LittleEndian(e.ClientActionData[8..])); count++; }
        Assert.Equal(1, count);
    }

    [Fact]
    public void SemanticPublicationAndFadeObservationCaptured()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        ulong cause = sink.Server(Entry(), 0, 0, 1);
        byte[] payload = new byte[328];
        byte[] hash = Enumerable.Repeat((byte)0x19, 32).ToArray();
        int n = ReplayPayloads.Publication(payload, cause, 1, 0, 2, 3, 4, ReplayPublicationKind.PublishBlock, hash);
        sink.Observation(ReplayEventKind.SemanticPublication, 0, 1, ReplayPhase.Packet, payload.AsSpan(0, n));
        n = ReplayPayloads.Presentation(payload, ReplayPresentationKind.FadeStart, 0, cause, 6400);
        sink.Observation(ReplayEventKind.PresentationDecision, 0, 1, ReplayPhase.LocalInput, payload.AsSpan(0, n));
        sink.EndFrame(0, 1);
        n = ReplayPayloads.StateHash(payload, 1, new byte[320]);
        sink.Observation(ReplayEventKind.StateCheckpointHash, 0, 1, ReplayPhase.FrameEnd, payload.AsSpan(0, n));
        payload.AsSpan().Fill(0xCC); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        int count = 0;
        while (reader.ReadNext(out var e))
        {
            if (e.Kind == ReplayEventKind.SemanticPublication) { Assert.Equal(hash, e.Publication.ContentSha256.ToArray()); count++; }
            if (e.Kind == ReplayEventKind.PresentationDecision) { Assert.Equal(6400UL, e.Presentation.DurationUs); count++; }
            if (e.Kind == ReplayEventKind.StateCheckpointHash) { Assert.Equal(new byte[320], e.Payload[8..].ToArray()); count++; }
        }
        Assert.Equal(3, count);
    }

    [Fact]
    public void CaptureCopiesAllocateNothingAndPerformNoIo()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length, maxEvents: 8192);
        sink.Server(Entry(), 0, 0, 1);
        byte[] ping = new byte[] { 0x73, 9 };
        long headerBytes = output.Length;
        AllocationAssert.Zero(() => sink.Server(ping, 0, 0, 1));
        Assert.Equal(headerBytes, output.Length);
    }

    [Fact]
    public void MovementKeyNeverEntersRecording()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 0, 0, 1);
        Assert.Throws<InvalidDataException>(() => sink.Outgoing(new byte[] { 2, 0, 1, 0x12, 0x34, 0x56, 0x78 }, 0, 1, ReplayPhase.Packet));
        Assert.Throws<InvalidDataException>(() => sink.Complete(0));
    }

    [Theory]
    [InlineData("username", false)] [InlineData("password", false)]
    [InlineData("Username", true)] [InlineData("ServerName", true)]
    [InlineData("relay_key", false)] [InlineData("encryption", false)]
    public void CredentialAndConnectionMetadataRejectedBeforeHeader(string key, bool profile)
    {
        using var output = new MemoryStream();
        var entry = new ReplaySetting(key, ReplayValueType.Text, "t10_private_metadata_canary");
        var header = Header();
        header = profile ? header with { Profile = header.Profile.Append(entry).ToArray() }
            : header with { Settings = header.Settings.Append(entry).ToArray() };
        Assert.Throws<InvalidDataException>(() => { using var sink = new ReplayRecordingSink(output, header, Length); });
        Assert.Equal(0, output.Length);
    }
}
#endif
