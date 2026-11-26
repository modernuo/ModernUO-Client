namespace Uo.Render;

/// <summary>Distinct submitted pages in a demand epoch; independent of queue/prefetch state and world frame resets.</summary>
public sealed class ArtDemand
{
    readonly ulong[] _stamp;
    readonly int[] _pages;
    ulong _epoch;
    int _count;

    public ArtDemand(int logicalCount)
    {
        _stamp = new ulong[logicalCount];
        _pages = new int[logicalCount];
        BeginFrame();
    }

    public int Count => _count;
    public ReadOnlySpan<int> Pages => _pages.AsSpan(0, _count);

    public void BeginFrame()
    {
        _count = 0;
        if (++_epoch == 0) { Array.Clear(_stamp); _epoch = 1; }
    }

    public void Touch(int page)
    {
        if ((uint)page >= (uint)_stamp.Length || _stamp[page] == _epoch) return;
        _stamp[page] = _epoch;
        _pages[_count++] = page;
    }

    public int Missing(ReadOnlySpan<uint> table)
    {
        int missing = 0;
        foreach (int page in Pages) if (table[page] == uint.MaxValue) missing++;
        return missing;
    }
}
