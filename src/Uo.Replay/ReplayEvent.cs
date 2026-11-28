using System.Buffers.Binary;
using System.Text;

namespace Uo.Replay;

/// <summary>Payload and all typed views borrow storage until the next ReadNext/ValidateComplete/Dispose.
/// Append copies these bytes synchronously. Callers can reuse one preallocated payload buffer.</summary>
public readonly ref struct ReplayEvent(ReplayEventKind kind, ulong sequence, ulong timeUs, ulong frameId,
    ReplayPhase phase, ReadOnlySpan<byte> payload, ushort schema = 1, bool optional = false)
{
    public ReplayEventKind Kind { get; } = kind;
    public ushort Schema { get; } = schema;
    public bool Optional { get; } = optional;
    public ulong Sequence { get; } = sequence;
    public ulong TimeUs { get; } = timeUs;
    public ulong FrameId { get; } = frameId;
    public ReplayPhase Phase { get; } = phase;
    public ReadOnlySpan<byte> Payload { get; } = payload;
    public ReplayServerPacket ServerPacket => new(Get(ReplayEventKind.ServerPacket));
    public ReplayOutgoingPacket OutgoingPacket => new(Get(ReplayEventKind.OutgoingPacket));
    public ReplayAction ClientAction => ReplayAction.Decode(Get(ReplayEventKind.ClientAction));
    public ReadOnlySpan<byte> ClientActionData => Get(ReplayEventKind.ClientAction)[56..];
    public ReplayWorldBoundary World => ReplayWorldBoundary.Decode(Kind is ReplayEventKind.BeginWorld or ReplayEventKind.EndWorld ? Payload : throw new InvalidOperationException());
    public ReplayVisualControl VisualControl => ReplayVisualControl.Decode(Get(ReplayEventKind.VisualControl));
    public ReplayPublication Publication => new(Get(ReplayEventKind.SemanticPublication));
    public ReplayPresentationDecision Presentation => ReplayPresentationDecision.Decode(Get(ReplayEventKind.PresentationDecision));
    public ReplayFixtureReference Fixture => new(Get(ReplayEventKind.SyntheticFixture));
    public ReplayStateHash StateHash => new(Get(ReplayEventKind.StateCheckpointHash));
    public ReplayRngReset RngReset => ReplayRngReset.Decode(Get(ReplayEventKind.RngReset));
    public ReplayClockSample Clock => ReplayClockSample.Decode(Get(ReplayEventKind.ClockBoundary));
    public ReplaySchedule Schedule => ReplaySchedule.Decode(Kind is ReplayEventKind.Update or ReplayEventKind.DrawBoundary ? Payload : throw new InvalidOperationException());
    public ReplayMarker Marker => new(Get(ReplayEventKind.SnapshotMarker));
    public ReplayCheckpointBegin CheckpointBegin => ReplayCheckpointBegin.Decode(Get(ReplayEventKind.CheckpointBegin));
    public ReplayCheckpointPart CheckpointPart => new(Get(ReplayEventKind.CheckpointPart));
    public ReplayCheckpointEnd CheckpointEnd => new(Get(ReplayEventKind.CheckpointEnd));
    private ReadOnlySpan<byte> Get(ReplayEventKind expected) => Kind == expected ? Payload : throw new InvalidOperationException("Wrong typed payload");

    internal void Encode(Span<byte> target)
    {
        target[..ReplayFormat.EventHeaderSize].Clear();
        ReplayFormat.Put(target, 0, (ushort)Kind); ReplayFormat.Put(target, 2, Schema);
        ReplayFormat.Put(target, 4, Sequence); ReplayFormat.Put(target, 12, TimeUs); ReplayFormat.Put(target, 20, FrameId);
        target[28] = (byte)Phase; target[29] = Optional ? (byte)1 : (byte)0;
        ReplayFormat.Put(target, 32, (uint)Payload.Length);
        Payload.CopyTo(target[40..]);
    }
    internal static ReplayEvent Decode(ReadOnlySpan<byte> bytes)
    {
        ReplayFormat.Require(bytes.Length >= 40 && bytes[29] <= 1 && ReplayFormat.U16(bytes, 30) == 0 && ReplayFormat.U32(bytes, 36) == 0,
            "event header/reserved fields");
        uint length = ReplayFormat.U32(bytes, 32);
        ReplayFormat.Require(length <= bytes.Length - 40, "event length");
        return new((ReplayEventKind)ReplayFormat.U16(bytes), ReplayFormat.U64(bytes, 4), ReplayFormat.U64(bytes, 12),
            ReplayFormat.U64(bytes, 20), (ReplayPhase)bytes[28], bytes.Slice(40, (int)length), ReplayFormat.U16(bytes, 2), bytes[29] == 1);
    }
}

public readonly ref struct ReplayServerPacket(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    public ulong Ordinal => ReplayFormat.U64(_bytes);
    public ulong ReceivedUs => ReplayFormat.U64(_bytes, 8);
    public ReadOnlySpan<byte> Bytes => _bytes[16..];
}
public enum ReplayOutgoingDisposition : uint { Suppressed, Enqueued, Sent }
public readonly ref struct ReplayOutgoingPacket(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    public ulong Ordinal => ReplayFormat.U64(_bytes);
    public ulong EnqueuedUs => ReplayFormat.U64(_bytes, 8);
    public ulong SentUs => ReplayFormat.U64(_bytes, 16);
    public ulong CauseSequence => ReplayFormat.U64(_bytes, 24);
    public ReplayOutgoingDisposition Disposition => (ReplayOutgoingDisposition)ReplayFormat.U32(_bytes, 32);
    public ReadOnlySpan<byte> Bytes => _bytes[36..];
}
public enum ReplayActionKind : ushort
{
    PredictMove = 1, ResetMoveSequence, Turn, Camera, Zoom, Window, Renderer, Tier, Target, Selection,
    LocalEffect, Profile, Setting, Feature, AutomaticCallback
}
public enum ReplayActionOrigin : byte { User, Automatic, Fixture }
public enum ReplayCallbackId : uint { None, LoginDoubleClick, AutoOpen, TargetResponse, GumpResponse }
/// <summary>A/B/C/D are exact signed integers or floating point bit patterns, never native handles.
/// Subject/Flags and each action's slots have the v1 meanings documented in the schema.</summary>
public readonly record struct ReplayAction(ReplayActionKind Kind, ReplayActionOrigin Origin, ReplayCallbackId Callback,
    ulong CauseSequence, uint Subject, uint Flags, long A, long B, long C, long D)
{
    internal static ReplayAction Decode(ReadOnlySpan<byte> b) => new((ReplayActionKind)ReplayFormat.U16(b),
        (ReplayActionOrigin)b[2], (ReplayCallbackId)ReplayFormat.U32(b, 4), ReplayFormat.U64(b, 8), ReplayFormat.U32(b, 16),
        ReplayFormat.U32(b, 20), (long)ReplayFormat.U64(b, 24), (long)ReplayFormat.U64(b, 32), (long)ReplayFormat.U64(b, 40), (long)ReplayFormat.U64(b, 48));
}
public readonly record struct ReplaySchedule(ulong TicksUs, ulong DeltaUs, ulong UpdateCount, ulong DrawCount,
    ulong ElapsedUs, bool Skipped)
{
    internal static ReplaySchedule Decode(ReadOnlySpan<byte> b) => new(ReplayFormat.U64(b), ReplayFormat.U64(b, 8),
        ReplayFormat.U64(b, 16), ReplayFormat.U64(b, 24), ReplayFormat.U64(b, 32), ReplayFormat.U32(b, 40) != 0);
}
public readonly ref struct ReplayMarker(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    public ulong LastSequence => ReplayFormat.U64(_bytes);
    public ReadOnlySpan<byte> CameraSha256 => _bytes.Slice(8, 32);
    public ReadOnlySpan<byte> ProfileSha256 => _bytes.Slice(40, 32);
    public ReadOnlySpan<byte> CoverageSha256 => _bytes.Slice(72, 32);
    public ReadOnlySpan<byte> NameUtf8 => _bytes[106..];
}
public enum ReplayVisualKind : uint { FreezeMobiles = 1, FreezeStatics, FreezeEffects, IdlePolicy, FixturePose, Season, Light }
public enum ReplayPublicationKind : uint { ActivateFacet = 1, PublishBlock, PlaceEntry, MapPatch, CustomHouse }
public enum ReplayPresentationKind : uint { HeldFrame = 1, FadeStart, SkippedDraw, SemanticReady }
public readonly record struct ReplayWorldBoundary(ulong Epoch, ulong Features, byte Facet, uint EndReason)
{
    internal static ReplayWorldBoundary Decode(ReadOnlySpan<byte> b) => new(ReplayFormat.U64(b), ReplayFormat.U64(b, 8), b[16], ReplayFormat.U32(b, 20));
}
public readonly record struct ReplayVisualControl(ReplayVisualKind Kind, uint Serial, uint Generation, uint Flags, ulong A, ulong B)
{
    internal static ReplayVisualControl Decode(ReadOnlySpan<byte> b) => new((ReplayVisualKind)ReplayFormat.U32(b), ReplayFormat.U32(b, 4),
        ReplayFormat.U32(b, 8), ReplayFormat.U32(b, 12), ReplayFormat.U64(b, 16), ReplayFormat.U64(b, 24));
}
public readonly ref struct ReplayPublication(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    public ulong ActivationSequence => ReplayFormat.U64(_bytes);
    public uint ActivationOrdinal => ReplayFormat.U32(_bytes, 8);
    public byte Facet => (byte)ReplayFormat.U32(_bytes, 12);
    public uint BlockX => ReplayFormat.U32(_bytes, 16);
    public uint BlockY => ReplayFormat.U32(_bytes, 20);
    public uint EntryOrdinal => ReplayFormat.U32(_bytes, 24);
    public ReplayPublicationKind Kind => (ReplayPublicationKind)ReplayFormat.U32(_bytes, 28);
    public ReadOnlySpan<byte> ContentSha256 => _bytes[32..];
}
public readonly record struct ReplayPresentationDecision(ReplayPresentationKind Kind, uint Reason, ulong CauseSequence, ulong DurationUs)
{
    internal static ReplayPresentationDecision Decode(ReadOnlySpan<byte> b) => new((ReplayPresentationKind)ReplayFormat.U32(b), ReplayFormat.U32(b, 4), ReplayFormat.U64(b, 8), ReplayFormat.U64(b, 16));
}
public readonly ref struct ReplayFixtureReference(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    public uint DeclarationOrdinal => ReplayFormat.U32(_bytes);
    public ReadOnlySpan<byte> ManifestSha256 => _bytes[4..];
}
public enum ReplayDigestKind : byte { SemanticWorld, OrderedTiles, DrawInput, PoseVisual, Rng, Clock, BaseSettings, CommonFeature, ArmOverlay, RawRenderer }
public readonly ref struct ReplayStateHash(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    public ulong FrameId => ReplayFormat.U64(_bytes);
    public ReadOnlySpan<byte> Get(ReplayDigestKind kind) => (byte)kind < 10 ? _bytes.Slice(8 + 32 * (int)kind, 32) : throw new ArgumentOutOfRangeException(nameof(kind));
}
public readonly record struct ReplayRngReset(ushort StreamId, ushort Schema, ulong Seed, ulong S0, ulong S1, ulong S2, ulong S3)
{
    internal static ReplayRngReset Decode(ReadOnlySpan<byte> b) => new(ReplayFormat.U16(b), ReplayFormat.U16(b, 2), ReplayFormat.U64(b, 8),
        ReplayFormat.U64(b, 16), ReplayFormat.U64(b, 24), ReplayFormat.U64(b, 32), ReplayFormat.U64(b, 40));
}
public readonly record struct ReplayClockSample(ushort DomainId, ushort Schema, ulong Value)
{
    internal static ReplayClockSample Decode(ReadOnlySpan<byte> b) => new(ReplayFormat.U16(b), ReplayFormat.U16(b, 2), ReplayFormat.U64(b, 8));
}
public enum ReplayCheckpointSection : ushort
{
    Entities = 1, Ownership, Prediction, Map, EffectsWeather, VisualClocks, GeometryProfile, Rng,
    OrderedPlacement, CoverageInventory
}
public readonly record struct ReplayCheckpointBegin(ulong Id, ulong NextSequence, ulong NextFrameId, uint PartCount,
    uint TotalBytes, ushort SemanticSchema)
{
    internal static ReplayCheckpointBegin Decode(ReadOnlySpan<byte> b) => new(ReplayFormat.U64(b), ReplayFormat.U64(b, 8),
        ReplayFormat.U64(b, 16), ReplayFormat.U32(b, 24), ReplayFormat.U32(b, 28), ReplayFormat.U16(b, 32));
}
public readonly ref struct ReplayCheckpointPart(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    public ulong Id => ReplayFormat.U64(_bytes);
    public uint Ordinal => ReplayFormat.U32(_bytes, 8);
    public ReplayCheckpointSection Section => (ReplayCheckpointSection)ReplayFormat.U16(_bytes, 12);
    public ushort SectionSchema => ReplayFormat.U16(_bytes, 14);
    public ReadOnlySpan<byte> Data => _bytes[16..];
}
public readonly ref struct ReplayCheckpointEnd(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    public ulong Id => ReplayFormat.U64(_bytes);
    public ReadOnlySpan<byte> Sha256 => _bytes[8..];
}

/// <summary>All encoders write into caller-owned reusable storage and return the exact payload length.</summary>
public static class ReplayPayloads
{
    public static int World(Span<byte> b, ulong epoch, ulong features, byte facet, uint reason = 0)
    {
        b[..24].Clear(); ReplayFormat.Put(b, 0, epoch); ReplayFormat.Put(b, 8, features); b[16] = facet; ReplayFormat.Put(b, 20, reason); return 24;
    }
    public static int ServerPacket(Span<byte> b, ulong ordinal, ulong receivedUs, ReadOnlySpan<byte> packet)
    {
        ReplayFormat.Put(b, 0, ordinal); ReplayFormat.Put(b, 8, receivedUs); packet.CopyTo(b[16..]); return 16 + packet.Length;
    }
    public static int OutgoingPacket(Span<byte> b, ulong ordinal, ulong enqueuedUs, ulong sentUs, ulong cause,
        ReplayOutgoingDisposition disposition, ReadOnlySpan<byte> packet)
    {
        ReplayFormat.Put(b, 0, ordinal); ReplayFormat.Put(b, 8, enqueuedUs); ReplayFormat.Put(b, 16, sentUs);
        ReplayFormat.Put(b, 24, cause); ReplayFormat.Put(b, 32, (uint)disposition); packet.CopyTo(b[36..]); return 36 + packet.Length;
    }
    public static int ClientAction(Span<byte> b, in ReplayAction action, ReadOnlySpan<byte> data = default)
    {
        b[..56].Clear(); ReplayFormat.Put(b, 0, (ushort)action.Kind); b[2] = (byte)action.Origin;
        ReplayFormat.Put(b, 4, (uint)action.Callback); ReplayFormat.Put(b, 8, action.CauseSequence);
        ReplayFormat.Put(b, 16, action.Subject); ReplayFormat.Put(b, 20, action.Flags);
        ReplayFormat.Put(b, 24, (ulong)action.A); ReplayFormat.Put(b, 32, (ulong)action.B);
        ReplayFormat.Put(b, 40, (ulong)action.C); ReplayFormat.Put(b, 48, (ulong)action.D);
        data.CopyTo(b[56..]); return 56 + data.Length;
    }
    public static int Schedule(Span<byte> b, in ReplaySchedule schedule)
    {
        b[..48].Clear(); ReplayFormat.Put(b, 0, schedule.TicksUs); ReplayFormat.Put(b, 8, schedule.DeltaUs);
        ReplayFormat.Put(b, 16, schedule.UpdateCount); ReplayFormat.Put(b, 24, schedule.DrawCount);
        ReplayFormat.Put(b, 32, schedule.ElapsedUs); ReplayFormat.Put(b, 40, schedule.Skipped ? 1u : 0u); return 48;
    }
    public static int Marker(Span<byte> b, ulong lastSequence, ReadOnlySpan<byte> camera, ReadOnlySpan<byte> profile,
        ReadOnlySpan<byte> coverage, string name)
    {
        ReplayFormat.Put(b, 0, lastSequence); Digest(camera, b[8..]); Digest(profile, b[40..]); Digest(coverage, b[72..]);
        int length = Encoding.UTF8.GetBytes(name, b[106..]);
        if (length > 1024) throw new ArgumentOutOfRangeException(nameof(name));
        ReplayFormat.Put(b, 104, (ushort)length); return 106 + length;
    }
    public static int CheckpointBegin(Span<byte> b, in ReplayCheckpointBegin checkpoint)
    {
        b[..40].Clear(); ReplayFormat.Put(b, 0, checkpoint.Id); ReplayFormat.Put(b, 8, checkpoint.NextSequence);
        ReplayFormat.Put(b, 16, checkpoint.NextFrameId); ReplayFormat.Put(b, 24, checkpoint.PartCount);
        ReplayFormat.Put(b, 28, checkpoint.TotalBytes); ReplayFormat.Put(b, 32, checkpoint.SemanticSchema); return 40;
    }
    public static int CheckpointPart(Span<byte> b, ulong id, uint ordinal, ReplayCheckpointSection section, ReadOnlySpan<byte> data, ushort schema = 1)
    {
        ReplayFormat.Put(b, 0, id); ReplayFormat.Put(b, 8, ordinal); ReplayFormat.Put(b, 12, (ushort)section);
        ReplayFormat.Put(b, 14, schema); data.CopyTo(b[16..]); return 16 + data.Length;
    }
    public static int CheckpointEnd(Span<byte> b, ulong id, ReadOnlySpan<byte> digest)
    {
        ReplayFormat.Put(b, 0, id); Digest(digest, b[8..]); return 40;
    }
    public static int StateHash(Span<byte> b, ulong frame, ReadOnlySpan<byte> digests)
    {
        if (digests.Length != 320) throw new ArgumentException("Ten SHA-256 digests required", nameof(digests));
        ReplayFormat.Put(b, 0, frame); digests.CopyTo(b[8..]); return 328;
    }
    public static int VisualControl(Span<byte> b, ReplayVisualKind kind, uint serial, uint generation, uint flags, ulong a, ulong c)
    {
        ReplayFormat.Put(b, 0, (uint)kind); ReplayFormat.Put(b, 4, serial); ReplayFormat.Put(b, 8, generation);
        ReplayFormat.Put(b, 12, flags); ReplayFormat.Put(b, 16, a); ReplayFormat.Put(b, 24, c); return 32;
    }
    public static int Publication(Span<byte> b, ulong activationSequence, uint activationOrdinal, byte facet, uint blockX,
        uint blockY, uint entryOrdinal, ReplayPublicationKind kind, ReadOnlySpan<byte> contentSha256)
    {
        ReplayFormat.Put(b, 0, activationSequence); ReplayFormat.Put(b, 8, activationOrdinal); ReplayFormat.Put(b, 12, (uint)facet);
        ReplayFormat.Put(b, 16, blockX); ReplayFormat.Put(b, 20, blockY); ReplayFormat.Put(b, 24, entryOrdinal);
        ReplayFormat.Put(b, 28, (uint)kind); Digest(contentSha256, b[32..]); return 64;
    }
    public static int Presentation(Span<byte> b, ReplayPresentationKind kind, uint reason, ulong cause, ulong durationUs)
    {
        ReplayFormat.Put(b, 0, (uint)kind); ReplayFormat.Put(b, 4, reason); ReplayFormat.Put(b, 8, cause); ReplayFormat.Put(b, 16, durationUs); return 24;
    }
    // Fixture declarations live in the immutable manifest. This is an ordered, hashed reference to one declaration.
    public static int Fixture(Span<byte> b, uint declarationOrdinal, ReadOnlySpan<byte> manifestSha256)
    {
        ReplayFormat.Put(b, 0, declarationOrdinal); Digest(manifestSha256, b[4..]); return 36;
    }
    public static int RngReset(Span<byte> b, ushort streamId, ulong seed, ulong s0, ulong s1, ulong s2, ulong s3)
    {
        b[..48].Clear(); ReplayFormat.Put(b, 0, streamId); ReplayFormat.Put(b, 2, (ushort)1); ReplayFormat.Put(b, 8, seed);
        ReplayFormat.Put(b, 16, s0); ReplayFormat.Put(b, 24, s1); ReplayFormat.Put(b, 32, s2); ReplayFormat.Put(b, 40, s3); return 48;
    }
    public static int Clock(Span<byte> b, ushort domainId, ulong value)
    {
        b[..16].Clear(); ReplayFormat.Put(b, 0, domainId); ReplayFormat.Put(b, 2, (ushort)1); ReplayFormat.Put(b, 8, value); return 16;
    }
    private static void Digest(ReadOnlySpan<byte> from, Span<byte> to)
    {
        if (from.Length != 32) throw new ArgumentException("SHA-256 must be 32 bytes");
        from.CopyTo(to);
    }
}
