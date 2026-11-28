using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Uo.Replay;

public static class ReplayFormat
{
    public static ReadOnlySpan<byte> Magic => "CUORPLY1"u8;
    public const ushort Major = 1, Minor = 0, EventSchema = 1, SnapshotSchema = 1, FixtureSchema = 1;
    public const int EventHeaderSize = 40, BlockHeaderSize = 48, IndexEntrySize = 48, FooterSize = 72;
    internal const uint BlockTag = 0x314b4c42, IndexTag = 0x31584449, FooterTag = 0x31444e45;
    internal static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidDataException("INVALID_INPUT: " + reason);
    }
    internal static uint U32(ReadOnlySpan<byte> bytes, int offset = 0) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
    internal static ulong U64(ReadOnlySpan<byte> bytes, int offset = 0) => BinaryPrimitives.ReadUInt64LittleEndian(bytes[offset..]);
    internal static ushort U16(ReadOnlySpan<byte> bytes, int offset = 0) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
    internal static void Put(Span<byte> bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes[offset..], value);
    internal static void Put(Span<byte> bytes, int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(bytes[offset..], value);
    internal static void Put(Span<byte> bytes, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes[offset..], value);
    internal static void Read(Stream stream, Span<byte> target)
    {
        try { stream.ReadExactly(target); }
        catch (EndOfStreamException e) { throw new InvalidDataException("INVALID_INPUT: truncated recording", e); }
    }
    internal static bool HashEquals(ReadOnlySpan<byte> data, ReadOnlySpan<byte> expected)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return hash.SequenceEqual(expected);
    }
}

public sealed record ReplayLimits
{
    public int MaxHeaderBytes { get; init; } = 1 << 20;
    public int MaxBlockBytes { get; init; } = 1 << 20;
    public int MaxEventBytes { get; init; } = 1 << 20;
    public int MaxCheckpointBytes { get; init; } = 64 << 20;
    public long MaxUncompressedBytes { get; init; } = 256L << 20;
    public int MaxIndexEntries { get; init; } = 262144;
    public int MaxBlocks { get; init; } = 262144;
    internal int MaxCompressedBytes => MaxBlockBytes + (MaxBlockBytes / 8) + 1024;
    internal void Validate()
    {
        if (MaxHeaderBytes is < 1 or > 1048576 || MaxBlockBytes is < 128 or > 1048576 ||
            MaxEventBytes < ReplayFormat.EventHeaderSize || MaxEventBytes > 1048576 ||
            MaxCheckpointBytes is < 1 or > 67108864 || MaxUncompressedBytes < 1 ||
            MaxIndexEntries is < 1 or > 1048576 || MaxBlocks is < 1 or > 1048576)
            throw new ArgumentOutOfRangeException(nameof(ReplayLimits));
    }
}

public enum ReplayPhase : byte { BeforeUpdate, Packet, LocalInput, AfterUpdate, Draw, FrameEnd }
public enum ReplayEventKind : ushort
{
    BeginWorld = 1, EndWorld, ServerPacket, OutgoingPacket, ClientAction, Update, DrawBoundary,
    VisualControl, SemanticPublication, PresentationDecision, SnapshotMarker, SyntheticFixture,
    StateCheckpointHash, FrameEnd, CheckpointBegin, CheckpointPart, CheckpointEnd, RngReset, ClockBoundary,
    OptionalDiagnostic = 32768
}
public enum ReplayProvenance { Exact, Normalized, Synthetic, Hybrid }
public enum ReplayCaptureMode { FullClient, Headless, Imported, Synthetic, Hybrid }
public enum ReplayTier : byte { Low, Medium, High }
public enum ReplayRenderer : byte { Legacy, Gpu }
[Flags]
public enum ReplayFreezePolicy : byte { None = 0, Mobiles = 1, Statics = 2, Effects = 4, All = 7 }

public sealed record SnapshotSelector(string RecordingSha256, ulong Epoch, ulong FrameId, ulong LastSequence,
    string CameraVariant, ReplayTier Tier, string FeatureArm, ReplayFreezePolicy FreezePolicy);
