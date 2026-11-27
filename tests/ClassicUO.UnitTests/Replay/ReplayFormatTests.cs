using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using Uo.Replay;

namespace ClassicUO.UnitTests.Replay;

public class ReplayFormatTests
{
    [Fact]
    public void FreezePoliciesComposeIndependently()
    {
        var bodiesAndEffects = ReplayFreezePolicy.Mobiles | ReplayFreezePolicy.Effects;
        Assert.False(bodiesAndEffects.HasFlag(ReplayFreezePolicy.Statics));
        Assert.Equal(ReplayFreezePolicy.All, bodiesAndEffects | ReplayFreezePolicy.Statics);
    }

    [Fact]
    public void HeaderPinsCaptureModeSeparatelyFromProvenance()
    {
        var bytes = SyntheticRecording();
        using var json = System.Text.Json.JsonDocument.Parse(bytes.AsMemory(16, DataStart(bytes) - 16));
        Assert.Equal(3, json.RootElement.GetProperty("captureMode").GetInt32());
    }

    [Fact]
    public void RoundTripPreservesOrdinalPhaseAndTimestamp()
    {
        byte[] bytes = SyntheticRecording();
        Assert.Equal(bytes, SyntheticRecording());
        using var stream = new MemoryStream(bytes);
        using var reader = ReplayReader.Open(stream, new ReplayLimits());
        Assert.Equal("ec57fb45c5f939e0b72a926bda3ea640e6ddd80f1ca7ee069eae81b1477f5f79", reader.AggregateSha256);
        var seen = new HashSet<ReplayEventKind>();
        ulong previous = 0;
        while (reader.ReadNext(out var e))
        {
            Assert.True(e.Sequence > previous); previous = e.Sequence; seen.Add(e.Kind);
            if (e.Kind == ReplayEventKind.ServerPacket)
            {
                Assert.Equal(123UL, e.TimeUs); Assert.Equal(ReplayPhase.Packet, e.Phase);
                Assert.Equal(17UL, e.ServerPacket.Ordinal); Assert.Equal(119UL, e.ServerPacket.ReceivedUs);
                Assert.Equal(new byte[] { 0x55 }, e.ServerPacket.Bytes.ToArray());
            }
            if (e.Kind == ReplayEventKind.OutgoingPacket)
            {
                Assert.Equal(4UL, e.OutgoingPacket.CauseSequence); Assert.Equal(123UL, e.OutgoingPacket.EnqueuedUs);
                Assert.Equal(124UL, e.OutgoingPacket.SentUs); Assert.Equal(2UL, e.OutgoingPacket.Ordinal);
                Assert.Equal(new byte[] { 2, 0, 1, 0, 0, 0, 0 }, e.OutgoingPacket.Bytes.ToArray());
            }
        }
        Assert.Equal(Enum.GetValues<ReplayEventKind>().Length, seen.Count);
        Assert.Equal(2, reader.Index.Entries.Count(x => x.Kind == ReplayIndexKind.Frame));
        Assert.Single(reader.Index.Entries.Where(x => x.Kind == ReplayIndexKind.Checkpoint));
        Assert.Contains(reader.Index.Entries, e => e.MarkerName == "anchor");
        reader.ValidateComplete();
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void TruncatedOrForgedRecordingRejected()
    {
        byte[] source = SyntheticRecording();
        // Every prefix, including partial Deflate, index and footer, must fail before events are exposed.
        for (int length = 0; length < source.Length; length++) Reject(source.AsSpan(0, length).ToArray());
        for (int i = 0; i < source.Length; i++)
        {
            var bytes = (byte[])source.Clone(); bytes[i] ^= 0x80;
            try
            {
                using var stream = new MemoryStream(bytes); using var reader = ReplayReader.Open(stream, new ReplayLimits());
                // Different legal Deflate representations (including ignored padding bits) may encode identical events.
                using var original = new MemoryStream(source); using var expected = ReplayReader.Open(original, new ReplayLimits());
                Assert.Equal(expected.AggregateSha256, reader.AggregateSha256);
                int block = DataStart(source); bool compressedByte = false;
                while (U32(source, block) == 0x314b4c42)
                {
                    int end = block + 48 + (int)U32(source, block + 4); compressedByte |= i >= block + 48 && i < end; block = end;
                }
                Assert.True(compressedByte, "Mutation outside Deflate payload accepted at " + i);
            }
            catch (InvalidDataException) { }
        }
        Reject(source.Concat(new byte[] { 0 }).ToArray());
    }

    [Theory]
    [InlineData(4, 4)] // duplicate sequence
    [InlineData(12, 0)] // time regression
    [InlineData(28, 0)] // reordered phase
    [InlineData(2, 2)] // unsupported required event schema
    [InlineData(29, 1)] // semantic event cannot become optional
    [InlineData(30, 1)] // reserved
    [InlineData(32, 255)] // payload size
    public void ForgedEventWithRecomputedChecksumsRejected(int field, byte value)
    {
        byte[] bytes = SyntheticRecording();
        RewriteEvents(bytes, list => { list[4][field] = value; return list; }, out var forged);
        Reject(forged);
    }

    [Fact]
    public void BoundedLengthsBeforeAllocation()
    {
        byte[] bytes = SyntheticRecording(); int block = DataStart(bytes);
        var forged = (byte[])bytes.Clone(); Put(forged, 12, uint.MaxValue); Reject(forged);
        foreach (int offset in new[] { 4, 8, 12 })
        {
            forged = (byte[])bytes.Clone(); Put(forged, block + offset, uint.MaxValue); Reject(forged);
        }
        using var stream = new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(() => ReplayReader.Open(stream, new ReplayLimits { MaxUncompressedBytes = 40 }));
        forged = (byte[])bytes.Clone(); Put(forged, IndexOffset(bytes) + 4, uint.MaxValue); Reject(forged);
    }

    [Fact]
    public void UnsupportedRequiredSchemaRejected()
    {
        var h = Header();
        foreach (var invalid in new[] { h with { ContainerMajor = 2 }, h with { EventSchema = 2 }, h with { RequiredFeatures = 1 },
                     h with { SnapshotSchema = 2 }, h with { FixtureSchema = 2 }, h with { CaptureMode = (ReplayCaptureMode)99 },
                     h with { Provenance = ReplayProvenance.Exact }, h with { LooseContent = new[] { new ReplayContentHash("loose", new string('0', 64)) } } })
        {
            using var stream = new MemoryStream();
            Assert.Throws<InvalidDataException>(() => new ReplayWriter(stream, invalid, new ReplayLimits()));
        }
    }

    [Fact]
    public void FrameIndexMustMatchStream()
    {
        var bytes = SyntheticRecording(); int index = IndexOffset(bytes);
        for (int i = index + 8; i < bytes.Length - ReplayFormat.FooterSize; i++)
        {
            var forged = (byte[])bytes.Clone(); forged[i] ^= 1; Reject(forged);
        }
    }

    [Fact]
    public void TickWrapIsExtended()
    {
        ulong first = (ulong)uint.MaxValue * 1000;
        byte[] bytes = SyntheticRecording(first);
        using var stream = new MemoryStream(bytes);
        using var reader = ReplayReader.Open(stream, new ReplayLimits());
        var times = new List<ulong>();
        while (reader.ReadNext(out var e)) if (e.Kind == ReplayEventKind.Update) times.Add(e.Schedule.TicksUs);
        Assert.Equal(new[] { first, first + 2000 }, times);
        Assert.True(times[1] / 1000 > uint.MaxValue);
    }

    [Fact]
    public void CheckpointBundleCannotBePartialOrForged()
    {
        var bytes = SyntheticRecording();
        foreach (var kind in new[] { ReplayEventKind.CheckpointBegin, ReplayEventKind.CheckpointPart, ReplayEventKind.CheckpointEnd })
        {
            RewriteEvents(bytes, list =>
            {
                var e = list.First(x => U16(x) == (ushort)kind); e[^1] ^= 1; return list;
            }, out var forged);
            Reject(forged);
        }
        RewriteEvents(bytes, list => list.Where(x => U16(x) != (ushort)ReplayEventKind.CheckpointEnd).ToList(), out var missing);
        Reject(missing);
    }

    [Fact]
    public void UnknownOptionalDiagnosticIsPreservedButRequiredOneFails()
    {
        var bytes = SyntheticRecording();
        RewriteEvents(bytes, list => { var e = list.First(x => U16(x) == 32768); e[0] = 1; return list; }, out var optional);
        using (var stream = new MemoryStream(optional)) using (var reader = ReplayReader.Open(stream, new ReplayLimits())) reader.ValidateComplete();
        RewriteEvents(bytes, list => { var e = list.First(x => U16(x) == 32768); e[29] = 0; return list; }, out var required);
        Reject(required);
    }

    [Fact]
    public void CallerPacketBufferMayBeReusedAndUnfinishedWriterNeverFinalizes()
    {
        using var stream = new MemoryStream();
        using (var writer = new ReplayWriter(stream, Header(), new ReplayLimits()))
        {
            var payload = new byte[64]; int size = ReplayPayloads.World(payload, 1, 0, 0);
            writer.Append(new(ReplayEventKind.BeginWorld, 1, 0, 1, ReplayPhase.BeforeUpdate, payload.AsSpan(0, size)));
            Array.Fill(payload, (byte)255);
        }
        Reject(stream.ToArray());
    }

    [Theory]
    [InlineData(CompressionLevel.NoCompression)]
    [InlineData(CompressionLevel.Fastest)]
    [InlineData(CompressionLevel.SmallestSize)]
    public void DeflateStoredFixedAndDynamicBlocksArePortable(CompressionLevel level)
    {
        byte[] bytes = SyntheticRecording();
        RewriteEvents(bytes, events => events, out var repacked, level);
        using var stream = new MemoryStream(repacked);
        using var reader = ReplayReader.Open(stream, new ReplayLimits());
        reader.ValidateComplete();
    }

    [Fact]
    public void LargeDiagnosticAndIncompressibleBlocksRemainBounded()
    {
        foreach (bool random in new[] { false, true })
        {
            using var stream = new MemoryStream();
            using (var writer = new ReplayWriter(stream, Header(), new ReplayLimits()))
            {
                var b = new byte[1048536];
                int len = ReplayPayloads.World(b, 1, 0, 0);
                writer.Append(new(ReplayEventKind.BeginWorld, 1, 0, 1, ReplayPhase.BeforeUpdate, b.AsSpan(0, len)));
                if (random) new Random(42).NextBytes(b); else for (int i = 0; i < b.Length; i++) b[i] = (byte)(i % 19);
                writer.Append(new(ReplayEventKind.OptionalDiagnostic, 2, 0, 1, ReplayPhase.AfterUpdate, b, optional: true));
                writer.Append(new(ReplayEventKind.FrameEnd, 3, 0, 1, ReplayPhase.FrameEnd, ReadOnlySpan<byte>.Empty));
                len = ReplayPayloads.World(b, 1, 0, 0);
                writer.Append(new(ReplayEventKind.EndWorld, 4, 0, 1, ReplayPhase.FrameEnd, b.AsSpan(0, len)));
                writer.Complete();
            }
            stream.Position = 0;
            using var reader = ReplayReader.Open(stream, new ReplayLimits());
            reader.ValidateComplete();
        }
    }

    [Fact]
    public void MissingFrameEndAndInterruptedCheckpointFailWithFreshChecksums()
    {
        var bytes = SyntheticRecording();
        foreach (var kind in new[] { ReplayEventKind.FrameEnd, ReplayEventKind.CheckpointPart, ReplayEventKind.EndWorld })
        {
            RewriteEvents(bytes, list =>
            {
                var e = list.First(x => U16(x) == (ushort)kind); e[0] = 0; e[1] = 0x80; e[29] = 1; return list;
            }, out var forged);
            using var stream = new MemoryStream(forged);
            var exception = Assert.Throws<InvalidDataException>(() => ReplayReader.Open(stream, new ReplayLimits()));
            string reason = kind switch
            {
                ReplayEventKind.FrameEnd => "marker length/boundary",
                ReplayEventKind.CheckpointPart => "event after frame end",
                _ => "event after frame end"
            };
            Assert.Contains(reason, exception.Message);
        }
    }

    [Fact]
    public void DrawOnlyFramesAndFinalCheckpointCursorAreLegal()
    {
        using var stream = new MemoryStream();
        using (var writer = new ReplayWriter(stream, Header(), new ReplayLimits()))
        {
            byte[] b = new byte[128];
            int n = ReplayPayloads.World(b, 1, 0, 0);
            writer.Append(new(ReplayEventKind.BeginWorld, 1, 0, 1, ReplayPhase.BeforeUpdate, b.AsSpan(0, n)));
            writer.Append(new(ReplayEventKind.FrameEnd, 2, 0, 1, ReplayPhase.FrameEnd, ReadOnlySpan<byte>.Empty));
            n = ReplayPayloads.Schedule(b, new(1, 1, 0, 1, 0, false));
            writer.Append(new(ReplayEventKind.DrawBoundary, 3, 1, 2, ReplayPhase.Draw, b.AsSpan(0, n)));
            writer.Append(new(ReplayEventKind.FrameEnd, 4, 1, 2, ReplayPhase.FrameEnd, ReadOnlySpan<byte>.Empty));
            // A checkpoint may immediately precede EndWorld on this completed frame. Sequences need not be contiguous.
            n = ReplayPayloads.CheckpointBegin(b, new(1, 100, 2, 10, 10, 1));
            writer.Append(new(ReplayEventKind.CheckpointBegin, 5, 1, 2, ReplayPhase.FrameEnd, b.AsSpan(0, n)));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (uint i = 0; i < 10; i++)
            {
                n = ReplayPayloads.CheckpointPart(b, 1, i, (ReplayCheckpointSection)(i + 1), new byte[] { 0 });
                hash.AppendData(b.AsSpan(0, n));
                writer.Append(new(ReplayEventKind.CheckpointPart, i + 6, 1, 2, ReplayPhase.FrameEnd, b.AsSpan(0, n)));
            }
            n = ReplayPayloads.CheckpointEnd(b, 1, hash.GetHashAndReset());
            writer.Append(new(ReplayEventKind.CheckpointEnd, 16, 1, 2, ReplayPhase.FrameEnd, b.AsSpan(0, n)));
            n = ReplayPayloads.World(b, 1, 0, 0);
            writer.Append(new(ReplayEventKind.EndWorld, 100, 1, 2, ReplayPhase.FrameEnd, b.AsSpan(0, n)));
            writer.Complete();
        }
        stream.Position = 0;
        using var reader = ReplayReader.Open(stream, new ReplayLimits()); reader.ValidateComplete();
    }

    [Theory]
    [InlineData(0xB3)]
    [InlineData(0x5D)]
    [InlineData(0x83)]
    [InlineData(0x86)]
    [InlineData(0xA8)]
    [InlineData(0xA9)]
    public void CredentialBearingPacketTablesAreRejected(byte id)
    {
        var h = Header(); var table = h.PacketTable.Concat(new[] { new ReplayPacketDefinition(ReplayPacketDirection.Client, id, 1) }).ToArray();
        h = h with { PacketTable = table, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(table) };
        using var stream = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => new ReplayWriter(stream, h, new ReplayLimits()));
    }

    [Fact]
    public void OutgoingCauseMustNameAnActualHandlerOrAction()
    {
        var bytes = SyntheticRecording();
        RewriteEvents(bytes, events =>
        {
            var e = events.First(x => U16(x) == (ushort)ReplayEventKind.OutgoingPacket);
            BinaryPrimitives.WriteUInt64LittleEndian(e.AsSpan(64), 3); // ClockBoundary, not a cause.
            return events;
        }, out var forged);
        Reject(forged);
    }

    [Fact]
    public void TargetWithRequiredGraphicExtensionRoundTrips()
    {
        var action = new ReplayAction(ReplayActionKind.Target, ReplayActionOrigin.User, ReplayCallbackId.None,
            0, 0x1234, 1, 0x5678, 100, 200, -5);
        AssertActionRoundTrip(action, new byte[] { 0xEF, 0xBE, 0, 0 });
    }

    public static IEnumerable<object[]> ActionExtensions()
    {
        yield return Case(ReplayActionKind.PredictMove, subject: 1);
        yield return Case(ReplayActionKind.ResetMoveSequence, subject: 1);
        yield return Case(ReplayActionKind.Turn, subject: 1);
        yield return Case(ReplayActionKind.Camera);
        yield return Case(ReplayActionKind.Zoom, a: 0x3f800000);
        yield return Case(ReplayActionKind.Window, subject: 0x3f800000, a: 1, b: 1, c: 1, d: 1,
            data: new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 });
        yield return Case(ReplayActionKind.Renderer);
        yield return Case(ReplayActionKind.Tier);
        yield return Case(ReplayActionKind.Target, data: new byte[4]);
        yield return Case(ReplayActionKind.Selection);
        yield return Case(ReplayActionKind.LocalEffect, data: new byte[24]);
        foreach (var kind in new[] { ReplayActionKind.Profile, ReplayActionKind.Setting })
        {
            yield return Case(kind, type: ReplayValueType.Boolean);
            yield return Case(kind, type: ReplayValueType.Int64);
            yield return Case(kind, type: ReplayValueType.UInt64);
            yield return Case(kind, type: ReplayValueType.FloatBits);
            yield return Case(kind, data: new byte[] { (byte)'x' }, type: ReplayValueType.Text);
            yield return Case(kind, data: new byte[32], type: ReplayValueType.Sha256);
        }
        yield return Case(ReplayActionKind.Feature);
        yield return Case(ReplayActionKind.AutomaticCallback, subject: 1, callback: ReplayCallbackId.LoginDoubleClick);
        yield return Case(ReplayActionKind.AutomaticCallback, subject: 1, callback: ReplayCallbackId.AutoOpen);
        yield return Case(ReplayActionKind.AutomaticCallback, data: new byte[4], callback: ReplayCallbackId.TargetResponse);
        yield return Case(ReplayActionKind.AutomaticCallback, data: new byte[4], callback: ReplayCallbackId.GumpResponse);
    }

    private static object[] Case(ReplayActionKind kind, uint subject = 0, long a = 0, long b = 0, long c = 0, long d = 0,
        byte[] data = null, ReplayCallbackId callback = ReplayCallbackId.None, ReplayValueType type = ReplayValueType.Boolean)
        => new object[] { new ReplayAction(kind, callback == ReplayCallbackId.None ? ReplayActionOrigin.Fixture : ReplayActionOrigin.Automatic,
            callback, callback == ReplayCallbackId.None ? 0UL : 2UL, subject, 0, a, b, c, d), data ?? Array.Empty<byte>(), type };

    [Fact]
    public void ActionExtensionCasesCoverClosedRegistry()
        => Assert.Equal(Enum.GetValues<ReplayActionKind>(), ActionExtensions().Select(x => ((ReplayAction)x[0]).Kind).Distinct().OrderBy(x => x));

    [Theory]
    [MemberData(nameof(ActionExtensions))]
    public void EveryActionRoundTripsWithMinimalExtension(ReplayAction action, byte[] data, ReplayValueType type)
        => AssertActionRoundTrip(action, data, type);

    [Theory]
    [MemberData(nameof(ActionExtensions))]
    public void EveryActionRejectsWrongExtensionLength(ReplayAction action, byte[] data, ReplayValueType type)
    {
        // Text is variable length, so use its forbidden empty extension. Other schemas reject one extra byte.
        byte[] wrong = type == ReplayValueType.Text ? Array.Empty<byte>() : data.Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<InvalidDataException>(() => ActionRecording(action, wrong, type));
        byte[] valid = ActionRecording(action, data, type);
        RewriteEvents(valid, events =>
        {
            int index = events.FindIndex(x => U16(x) == (ushort)ReplayEventKind.ClientAction);
            byte[] e = events[index][..96].Concat(wrong).ToArray();
            Put(e, 32, (uint)(56 + wrong.Length)); events[index] = e;
            return events;
        }, out var forged);
        using var stream = new MemoryStream(forged);
        var exception = Assert.Throws<InvalidDataException>(() => ReplayReader.Open(stream, new ReplayLimits()));
        Assert.Contains("client action slot/extension schema", exception.Message);
    }

    private static void AssertActionRoundTrip(ReplayAction action, byte[] data, ReplayValueType type = ReplayValueType.Boolean)
    {
        using var stream = new MemoryStream(ActionRecording(action, data, type));
        using var reader = ReplayReader.Open(stream, new ReplayLimits());
        int actions = 0;
        while (reader.ReadNext(out var e))
        {
            if (e.Kind != ReplayEventKind.ClientAction) continue;
            Assert.Equal(action, e.ClientAction);
            Assert.Equal(data, e.ClientActionData.ToArray());
            Assert.Equal(56 + data.Length, e.Payload.Length);
            actions++;
        }
        Assert.Equal(1, actions);
        reader.ValidateComplete();
    }

    private static byte[] ActionRecording(ReplayAction action, byte[] data, ReplayValueType type)
    {
        var setting = new ReplaySetting("value", type, type switch
        {
            ReplayValueType.Boolean => "false", ReplayValueType.Text => "x", ReplayValueType.FloatBits => "00000000",
            ReplayValueType.Sha256 => new string('0', 64), _ => "0"
        });
        using var stream = new MemoryStream();
        using var writer = new ReplayWriter(stream, Header() with { Settings = new[] { setting }, Profile = new[] { setting } }, new ReplayLimits());
        byte[] b = new byte[8192];
        int n = ReplayPayloads.World(b, 1, 0, 0);
        writer.Append(new(ReplayEventKind.BeginWorld, 1, 0, 1, ReplayPhase.BeforeUpdate, b.AsSpan(0, n)));
        n = ReplayPayloads.ServerPacket(b, 1, 0, new byte[] { 0x55 });
        writer.Append(new(ReplayEventKind.ServerPacket, 2, 0, 1, ReplayPhase.Packet, b.AsSpan(0, n)));
        n = ReplayPayloads.ClientAction(b, action, data);
        writer.Append(new(ReplayEventKind.ClientAction, 3, 0, 1, ReplayPhase.LocalInput, b.AsSpan(0, n)));
        writer.Append(new(ReplayEventKind.FrameEnd, 4, 0, 1, ReplayPhase.FrameEnd, ReadOnlySpan<byte>.Empty));
        n = ReplayPayloads.World(b, 1, 0, 0);
        writer.Append(new(ReplayEventKind.EndWorld, 5, 0, 1, ReplayPhase.FrameEnd, b.AsSpan(0, n)));
        writer.Complete();
        return stream.ToArray();
    }

    [Fact]
    public void MalformedActionSlotsAreRejected()
    {
        var bytes = SyntheticRecording();
        RewriteEvents(bytes, events =>
        {
            var e = events.First(x => U16(x) == (ushort)ReplayEventKind.ClientAction);
            BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(40), (ushort)ReplayActionKind.PredictMove);
            BinaryPrimitives.WriteUInt64LittleEndian(e.AsSpan(64), 999); // direction
            return events;
        }, out var forged);
        Reject(forged);
    }

    [Fact]
    public void ReaderMetadataCannotBeMutatedAcrossConsumers()
    {
        using var stream = new MemoryStream(SyntheticRecording());
        using var reader = ReplayReader.Open(stream, new ReplayLimits());
        var first = reader.Header; first.RngStreams[0] = first.RngStreams[0] with { S0 = 999 };
        Assert.Equal(1UL, reader.Header.RngStreams[0].S0);
    }

    private static void Reject(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(() => { using var reader = ReplayReader.Open(stream, new ReplayLimits()); });
    }

    internal static byte[] SyntheticRecording(ulong firstUpdate = 123)
    {
        using var stream = new MemoryStream();
        // Small blocks force checkpoint parts and frame index entries across independent compressed blocks.
        using var writer = new ReplayWriter(stream, Header(), new ReplayLimits { MaxBlockBytes = 512 });
        byte[] b = new byte[2048]; ulong seq = 0; ulong time = firstUpdate; ulong frame = 1;
        void Add(ReplayEventKind kind, ReplayPhase phase, int length, bool optional = false)
        {
            writer.Append(new(kind, ++seq, time, frame, phase, b.AsSpan(0, length), optional: optional));
            Array.Fill(b, (byte)0xCD); // Append must have copied before caller's span expires.
        }
        Add(ReplayEventKind.BeginWorld, ReplayPhase.BeforeUpdate, ReplayPayloads.World(b, 1, 0, 0));
        Add(ReplayEventKind.Update, ReplayPhase.BeforeUpdate, ReplayPayloads.Schedule(b, new(time, time, 1, 0, 0, false)));
        Add(ReplayEventKind.ClockBoundary, ReplayPhase.Packet, ReplayPayloads.Clock(b, 0, time));
        Add(ReplayEventKind.ServerPacket, ReplayPhase.Packet, ReplayPayloads.ServerPacket(b, 17, time - 4, new byte[] { 0x55 }));
        Add(ReplayEventKind.OutgoingPacket, ReplayPhase.Packet, ReplayPayloads.OutgoingPacket(b, 2, time, time + 1, 4, ReplayOutgoingDisposition.Sent, new byte[] { 2, 0, 1, 0, 0, 0, 0 }));
        Add(ReplayEventKind.ClientAction, ReplayPhase.LocalInput, ReplayPayloads.ClientAction(b, new(ReplayActionKind.Camera, ReplayActionOrigin.User, ReplayCallbackId.None, 0, 0, 0, 10, 20, 0, 0)));
        Add(ReplayEventKind.VisualControl, ReplayPhase.LocalInput, ReplayPayloads.VisualControl(b, ReplayVisualKind.FreezeEffects, 0, 0, 0, 1, 0));
        Add(ReplayEventKind.SyntheticFixture, ReplayPhase.LocalInput, ReplayPayloads.Fixture(b, 0, new byte[32]));
        Add(ReplayEventKind.SemanticPublication, ReplayPhase.LocalInput, ReplayPayloads.Publication(b, seq, 0, 0, 0, 0, 0, ReplayPublicationKind.PublishBlock, new byte[32]));
        Add(ReplayEventKind.RngReset, ReplayPhase.LocalInput, ReplayPayloads.RngReset(b, 0, 1, 1, 2, 3, 4));
        Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw, ReplayPayloads.Presentation(b, ReplayPresentationKind.SemanticReady, 0, seq, 0));
        Add(ReplayEventKind.DrawBoundary, ReplayPhase.Draw, ReplayPayloads.Schedule(b, new(time, 0, 1, 1, 0, false)));
        Add(ReplayEventKind.StateCheckpointHash, ReplayPhase.Draw, ReplayPayloads.StateHash(b, frame, new byte[320]));
        b[0] = 42; Add(ReplayEventKind.OptionalDiagnostic, ReplayPhase.Draw, 1, true);
        Add(ReplayEventKind.FrameEnd, ReplayPhase.FrameEnd, 0);
        Add(ReplayEventKind.SnapshotMarker, ReplayPhase.FrameEnd, ReplayPayloads.Marker(b, seq, new byte[32], new byte[32], new byte[32], "anchor"));
        Add(ReplayEventKind.CheckpointBegin, ReplayPhase.FrameEnd, ReplayPayloads.CheckpointBegin(b, new(1, seq + 13, 2, 10, 10, 1)));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (uint i = 0; i < 10; i++)
        {
            int len = ReplayPayloads.CheckpointPart(b, 1, i, (ReplayCheckpointSection)(i + 1), new byte[] { (byte)i });
            hash.AppendData(b.AsSpan(0, len)); Add(ReplayEventKind.CheckpointPart, ReplayPhase.FrameEnd, len);
        }
        Add(ReplayEventKind.CheckpointEnd, ReplayPhase.FrameEnd, ReplayPayloads.CheckpointEnd(b, 1, hash.GetHashAndReset()));
        frame = 2; time += 2000;
        Add(ReplayEventKind.Update, ReplayPhase.BeforeUpdate, ReplayPayloads.Schedule(b, new(time, 2000, 2, 1, 1000, false)));
        Add(ReplayEventKind.FrameEnd, ReplayPhase.FrameEnd, 0);
        Add(ReplayEventKind.EndWorld, ReplayPhase.FrameEnd, ReplayPayloads.World(b, 1, 0, 0));
        writer.Complete(); return stream.ToArray();
    }

    private static int DataStart(byte[] bytes) => 16 + (int)U32(bytes, 12);
    private static int IndexOffset(byte[] bytes)
    {
        int offset = DataStart(bytes);
        while (U32(bytes, offset) == 0x314b4c42) offset += 48 + (int)U32(bytes, offset + 4);
        return offset;
    }
    // Rebuild valid checksums/footer around adversarial event bytes: tests must reach semantic validation.
    private static void RewriteEvents(byte[] bytes, Func<List<byte[]>, List<byte[]>> mutate, out byte[] result, CompressionLevel level = CompressionLevel.SmallestSize)
    {
        var events = new List<byte[]>(); int offset = DataStart(bytes);
        while (U32(bytes, offset) == 0x314b4c42)
        {
            int size = (int)U32(bytes, offset + 4);
            using var input = new MemoryStream(bytes, offset + 48, size);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var raw = new MemoryStream(); deflate.CopyTo(raw); var data = raw.ToArray();
            for (int p = 0; p < data.Length;) { int length = 40 + (int)U32(data, p + 32); events.Add(data.AsSpan(p, length).ToArray()); p += length; }
            offset += 48 + size;
        }
        events = mutate(events);
        using var output = new MemoryStream(); output.Write(bytes, 0, DataStart(bytes));
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); sha.AppendData(bytes.AsSpan(16, DataStart(bytes) - 16));
        // Keep original block boundaries/index when lengths remain unchanged.
        int ordinal = 0; int sourceOffset = DataStart(bytes); ulong rawTotal = 0;
        var relocations = new Dictionary<ulong, ulong>();
        while (U32(bytes, sourceOffset) == 0x314b4c42)
        {
            uint count = U32(bytes, sourceOffset + 12); using var raw = new MemoryStream();
            for (int i = 0; i < count && ordinal < events.Count; i++) raw.Write(events[ordinal++]);
            byte[] data = raw.ToArray(); rawTotal += (ulong)data.Length; sha.AppendData(data);
            using var compressed = new MemoryStream();
            using (var deflate = new DeflateStream(compressed, level, true)) deflate.Write(data);
            byte[] h = new byte[48]; Put(h, 0, 0x314b4c42); Put(h, 4, (uint)compressed.Length); Put(h, 8, (uint)data.Length); Put(h, 12, count);
            SHA256.HashData(data).CopyTo(h, 16); relocations[(ulong)sourceOffset] = (ulong)output.Position; output.Write(h); output.Write(compressed.ToArray());
            sourceOffset += 48 + (int)U32(bytes, sourceOffset + 4);
        }
        byte[] tail = bytes.AsSpan(sourceOffset).ToArray();
        int entries = (int)U32(tail, 4);
        for (int i = 0; i < entries; i++)
        {
            int p = 8 + i * 48 + 32; ulong old = BinaryPrimitives.ReadUInt64LittleEndian(tail.AsSpan(p));
            BinaryPrimitives.WriteUInt64LittleEndian(tail.AsSpan(p), relocations[old]);
        }
        BinaryPrimitives.WriteUInt64LittleEndian(tail.AsSpan(tail.Length - 40), rawTotal);
        sha.GetHashAndReset().CopyTo(tail, tail.Length - 32); output.Write(tail); result = output.ToArray();
    }
    private static uint U32(byte[] b, int offset = 0) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(offset));
    private static ushort U16(byte[] b) => BinaryPrimitives.ReadUInt16LittleEndian(b);
    private static void Put(byte[] b, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(offset), value);

    internal static ReplayHeader Header()
    {
        string hash = new string('0', 64);
        var table = new[] { new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x55, 1),
            new ReplayPacketDefinition(ReplayPacketDirection.Client, 0x02, 7) };
        return new ReplayHeader
        {
            ProducerBuild = "synthetic-tests-v1", Provenance = ReplayProvenance.Synthetic, CaptureMode = ReplayCaptureMode.Synthetic,
            ClientCommit = new string('a', 40), ClientBuild = "test", WireVersion = new(7, 0, 0, 0),
            ProtocolDialect = "uo-test-v1", PacketTable = table, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(table),
            DecodingPolicy = "decoded-full-packets-v1", PackManifestSha256 = hash,
            PackFiles = new[] { new ReplayContentHash("test.pack", hash) }, Facets = new[] { new ReplayFacet(0, 6144, 4096) },
            MapPolicySha256 = hash, LayerRulesVersion = "1", ArtPolicySha256 = hash, ShaderPolicySha256 = hash,
            Settings = new[] { new ReplaySetting("renderer", ReplayValueType.Text, "Legacy") },
            Profile = new[] { new ReplaySetting("shadows", ReplayValueType.Boolean, "true") },
            Language = "ENU", FontPolicySha256 = hash, LooseContent = Array.Empty<ReplayContentHash>(),
            InputPolicy = "typed-v1", UpdatePolicy = "recorded-v1", DrawPolicy = "recorded-v1",
            Clocks = new[] { new ReplayClockDomain(0, "game", 1, 1000000, 0) },
            RngStreams = new[] { new ReplayRngStream(0, "main", "xoshiro256ss", 1, 1, 1, 2, 3, 4) },
            Bootstrap = new(1, 0, 0, 0, 0, true), Geometry = new(0, 0, 0, 800, 600, 0x3f800000, 0x3f800000)
        };
    }
}
