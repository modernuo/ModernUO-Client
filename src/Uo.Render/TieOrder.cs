using System.Runtime.InteropServices;

namespace Uo.Render;

/// <summary>One depth contract for packed compatibility keys and primary-only explicit order.</summary>
public static class TieDepth
{
    public const int LegacySecondaryBits = 7, LegacySecondaryMask = 127, LegacyRankMask = 7, LegacyBias = 300;
    public const int HalfRange = 1 << 20;
    public const float Scale = 1f / (1 << 21);
    public static uint Encode(int primary, int x, int ordinal, bool explicitOrder)
        => explicitOrder ? unchecked((uint)(primary ^ int.MinValue)) : BakeJob.DepthKeyD(primary, x, ordinal);
    public static int Primary(uint key, bool explicitOrder)
        => explicitOrder ? unchecked((int)(key ^ 0x80000000u)) : (int)(key >> LegacySecondaryBits) - LegacyBias;
    public static uint Shadow(uint key, bool explicitOrder) => explicitOrder ? key : BakeJob.ShadowDepthKey(key);
    public static uint Promote(uint key, bool explicitOrder) => explicitOrder ? key : key | LegacySecondaryMask;
    public static bool IsPromoted(uint key, bool explicitOrder) => explicitOrder || (key & LegacySecondaryMask) == LegacySecondaryMask;
    public static int PrimaryStep(uint key, int direction, bool explicitOrder)
        => explicitOrder ? direction : direction > 0 ? (key & LegacySecondaryMask) == LegacySecondaryMask ? 1 : 0 : (key & LegacySecondaryMask) == 0 ? -1 : 0;
    public static uint Camera(float tileSum, bool explicitOrder)
        => explicitOrder ? Encode((int)(tileSum * 100) + 127, 0, 0, true) : BakeJob.CameraDepthKey(tileSum);
    public static bool TryProject(int primary, int camera, out float window)
    {
        long delta = (long)primary - camera;
        if (delta <= -HalfRange || delta >= HalfRange) { window = 0; return false; }
        window = .5f - (int)delta * Scale;
        return true;
    }
    public static bool AcceptAlpha(int primary, uint order, uint owner, bool late, bool shadow, in TieDraw winner)
    {
        if (winner.Order == 0) return true;
        if (primary != winner.Primary) return primary > winner.Primary;
        if (shadow && owner == winner.Owner) return false;
        return late && !shadow || order > winner.Order;
    }
}

/// <summary>Legacy pass, chunk traversal and actual mesh/list draw index. Mesh indices already include texture buckets.</summary>
public readonly record struct LegacyTieKey(int Stage, int ChunkX, int ChunkY, long Draw, short Priority = 0, byte Kind = 0, ulong Sequence = 0, int Layer = 0) : IComparable<LegacyTieKey>
{
    public int CompareTo(LegacyTieKey other)
    {
        int c = Stage.CompareTo(other.Stage);
        if (c == 0) c = ChunkX.CompareTo(other.ChunkX);
        if (c == 0) c = ChunkY.CompareTo(other.ChunkY);
        if (c == 0) c = Draw.CompareTo(other.Draw);
        if (c == 0) c = Priority.CompareTo(other.Priority);
        if (c == 0) c = Kind.CompareTo(other.Kind);
        if (c == 0) c = Kind < 2 ? other.Sequence.CompareTo(Sequence) : Sequence.CompareTo(other.Sequence);
        return c != 0 ? c : Layer.CompareTo(other.Layer);
    }
}

public readonly record struct TiePrimitive(uint Instance, int Primary, int TileX, int TileOrdinal, LegacyTieKey Key, uint Owner, uint CompatibilityDepth = 0, int CompatibilityOrder = 0, bool Opaque = true);

/// <summary>Typed GPU list entry; Order is an opaque-winner identity, never a depth key. Zero is the clear sentinel.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct TieDraw(uint Instance, int Primary, uint Order, uint Owner);

/// <summary>Immutable, complete bake facts. Neither tile X nor ordinal is reconstructed from packed depth lanes.</summary>
public readonly record struct BakedTieData(int Primary, int TileX, int TileY, int Ordinal, int MatchOrdinal, bool Present = true);

/// <summary>Merges cached sorted scenery runs and the current dynamic run. Capacity growth is cold; warmed builds allocate nothing.</summary>
public sealed class TieOrderMerge
{
    struct Run { public TiePrimitive[] Items; public int Offset, Count; }
    Run[] _runs = new Run[64];
    int[] _heap = new int[64];
    int _runCount, _heapCount, _need;
    TiePrimitive[] _primitives = [];
    TieDraw[] _draws = [];
    public int Count { get; private set; }
    public long Comparisons { get; private set; }
    public ReadOnlySpan<TiePrimitive> Primitives => _primitives.AsSpan(0, Count);
    public ReadOnlySpan<TieDraw> Draws => _draws.AsSpan(0, Count);
    public TieDraw[] DrawBuffer => _draws;
    public void Begin() { Array.Clear(_runs, 0, _runCount); _runCount = _heapCount = _need = Count = 0; Comparisons = 0; }
    public void AddRun(TiePrimitive[] items, int count = -1, int offset = 0)
    {
        if (count < 0) count = items.Length - offset;
        if (count == 0) return;
        if (offset < 0 || count < 0 || (long)offset + count > items.Length) throw new ArgumentOutOfRangeException(nameof(count));
        if (_runCount == _runs.Length) { Array.Resize(ref _runs, _runCount * 2); Array.Resize(ref _heap, _runCount * 2); }
        _need = checked(_need + count);
        _runs[_runCount++] = new Run { Items = items, Offset = offset, Count = offset + count };
    }
    bool Before(int a, int b)
    {
        Comparisons++;
        int c = _runs[a].Items[_runs[a].Offset].Key.CompareTo(_runs[b].Items[_runs[b].Offset].Key);
        return c < 0 || c == 0 && a < b;
    }
    void Push(int run)
    {
        int i = _heapCount++;
        while (i > 0)
        {
            int parent = (i - 1) / 2;
            if (!Before(run, _heap[parent])) break;
            _heap[i] = _heap[parent]; i = parent;
        }
        _heap[i] = run;
    }
    int Pop()
    {
        int result = _heap[0], last = _heap[--_heapCount], i = 0;
        while (i * 2 + 1 < _heapCount)
        {
            int child = i * 2 + 1;
            if (child + 1 < _heapCount && Before(_heap[child + 1], _heap[child])) child++;
            if (!Before(_heap[child], last)) break;
            _heap[i] = _heap[child]; i = child;
        }
        if (_heapCount != 0) _heap[i] = last;
        return result;
    }
    public void Build()
    {
        if (_need >= int.MaxValue) throw new InvalidOperationException("Opaque winner ID capacity exceeded");
        if (_draws.Length < _need)
        {
            int capacity = checked((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)_need));
            Array.Resize(ref _draws, capacity); Array.Resize(ref _primitives, capacity);
        }
        for (int i = 0; i < _runCount; i++) Push(i);
        while (_heapCount != 0)
        {
            int index = Pop(); ref var run = ref _runs[index];
            var primitive = run.Items[run.Offset++];
            _primitives[Count] = primitive;
            _draws[Count] = new(primitive.Instance, primitive.Primary, checked((uint)Count + 1), primitive.Owner);
            Count++;
            if (run.Offset < run.Count) Push(index);
        }
    }
}

public interface ILegacyTieSource
{
    long Revision(int tileX, int tileY);
    bool TryKey(in BakedTieData data, uint objectKey, out LegacyTieKey key);
}

public static class LegacyTieStage
{
    public const int MeshLand = 0, FlatLand = 1, StretchedLand = 2, MeshStatics = 3,
        Statics = 4, Animations = 5, TransparentOpaque = 6, Effects = 7, Transparent = 8, Preview = 9;
}
