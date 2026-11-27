namespace Uo.Replay;

public enum ReplayIndexKind : uint { Frame = 1, Marker, Checkpoint }
public readonly record struct ReplayIndexEntry(ReplayIndexKind Kind, ulong Epoch, ulong FrameId, ulong Sequence,
    long BlockOffset, uint EventOffset, string? MarkerName = null);

/// <summary>Validated navigation hints. Checkpoint entries prove container integrity, not prefix/restore equivalence.
/// Never dispatch from an index location without reconstructing semantic state.</summary>
public sealed class ReplayIndex
{
    private readonly List<ReplayIndexEntry> _entries = new();
    public IReadOnlyList<ReplayIndexEntry> Entries { get; }
    public ReplayIndex() => Entries = _entries.AsReadOnly();
    internal void Add(ReplayIndexEntry entry, ReplayLimits limits)
    {
        ReplayFormat.Require(_entries.Count < limits.MaxIndexEntries, "index entry limit");
        _entries.Add(entry);
    }
    internal static void Encode(in ReplayIndexEntry entry, Span<byte> bytes)
    {
        bytes.Clear(); ReplayFormat.Put(bytes, 0, (uint)entry.Kind); ReplayFormat.Put(bytes, 8, entry.Epoch);
        ReplayFormat.Put(bytes, 16, entry.FrameId); ReplayFormat.Put(bytes, 24, entry.Sequence);
        ReplayFormat.Put(bytes, 32, (ulong)entry.BlockOffset); ReplayFormat.Put(bytes, 40, entry.EventOffset);
    }
}
