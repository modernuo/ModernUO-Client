// SPDX-License-Identifier: BSD-2-Clause
using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes;

// Retained by the frame's broad phase. Complete owner extrema are computed once per query,
// including pieces outside the effect bounds. Candidate sorting never copies strip geometry.
internal sealed class EffectConflictIndex
{
    internal readonly record struct Range(int Start, int Count, EffectOrderPiece Min, EffectOrderPiece Max,
        EffectOrderPiece KeyMin, EffectOrderPiece KeyMax, float WindowMin, float WindowMax,
        float AnchorMin, float AnchorMax);
    private readonly record struct Candidate(int Index, bool Attached, double Distance, uint Owner) : IComparable<Candidate>
    {
        public int CompareTo(Candidate b)
        {
            int c = b.Attached.CompareTo(Attached);
            if (c == 0) c = Distance.CompareTo(b.Distance);
            return c != 0 ? c : Owner.CompareTo(b.Owner);
        }
    }
    private readonly record struct ScalarRange(Range Range) : IComparable<ScalarRange>
    {
        public int CompareTo(ScalarRange b) => Range.Min.Depth.CompareTo(b.Range.Min.Depth);
    }
    private Range[] _ranges = [];
    private ScalarRange[] _scalar = [];
    private Candidate[] _candidates = [];
    private float[] _prefixMaxDepth = [], _prefixMinWindow = [], _suffixMaxWindow = [];
    private int[] _depthOwner = [], _frontOwner = [], _behindOwner = [];
    private int _count;
    private bool _ready;
    private uint _camera;
    private bool _candidatesReady;
    private int _attached;
    private Point _anchor;
    internal void Invalidate() => _ready = false;
    private static void Capacity<T>(ref T[] array, int count)
    {
        if (array.Length < count) Array.Resize(ref array, Math.Max(count, Math.Max(64, array.Length * 2)));
    }
    internal void Ensure(ReadOnlySpan<EffectOrderPiece> strips, Rectangle bounds, uint camera)
    {
        if (_ready && _camera == camera) return;
        _ready = true;
        _camera = camera;
        _candidatesReady = false;
        Capacity(ref _ranges, strips.Length);
        _count = 0;
        for (int start = 0; start < strips.Length;)
        {
            int end = start;
            bool overlaps = false;
            var min = strips[start]; var max = min; var keyMin = min; var keyMax = min;
            int low = int.MaxValue, high = int.MinValue;
            float windowMin = 1, windowMax = 0;
            float anchorMin = float.PositiveInfinity, anchorMax = float.NegativeInfinity;
            while (end < strips.Length && strips[end].Owner == strips[start].Owner)
            {
                var p = strips[end++];
                overlaps |= bounds.Intersects(p.Bounds);
                float anchor = MathF.Round(p.Anchor * 100f);
                anchorMin = Math.Min(anchorMin, anchor);
                anchorMax = Math.Max(anchorMax, anchor);
                if (p.Depth < min.Depth) min = p;
                if (p.Depth > max.Depth) max = p;
                uint key = EffectMobileOrder.Key(p.Depth, p.TileX, p.Rank);
                int offset = unchecked((int)(key - camera));
                if (offset < low) { low = offset; keyMin = p; }
                if (offset > high) { high = offset; keyMax = p; }
                float window = EffectMobileOrder.Window(key, camera);
                windowMin = Math.Min(windowMin, window);
                windowMax = Math.Max(windowMax, window);
            }
            if (overlaps) _ranges[_count++] = new(start, end - start, min, max, keyMin, keyMax, windowMin, windowMax, anchorMin, anchorMax);
            start = end;
        }
        Capacity(ref _scalar, _count); Capacity(ref _candidates, _count);
        Capacity(ref _prefixMaxDepth, _count); Capacity(ref _prefixMinWindow, _count);
        Capacity(ref _suffixMaxWindow, _count); Capacity(ref _depthOwner, _count);
        Capacity(ref _frontOwner, _count); Capacity(ref _behindOwner, _count);
        for (int i = 0; i < _count; i++) _scalar[i] = new(_ranges[i]);
        Array.Sort(_scalar, 0, _count);
        float depthMax = float.NegativeInfinity, frontMin = float.PositiveInfinity, behindMax = float.NegativeInfinity;
        int depthOwner = 0, frontOwner = 0, behindOwner = 0;
        for (int i = 0; i < _count; i++)
        {
            var r = _scalar[i].Range;
            if (r.Max.Depth > depthMax) { depthMax = r.Max.Depth; depthOwner = r.Min.Owner; }
            if (r.WindowMin < frontMin) { frontMin = r.WindowMin; frontOwner = r.Min.Owner; }
            _prefixMaxDepth[i] = depthMax; _depthOwner[i] = depthOwner;
            _prefixMinWindow[i] = frontMin; _frontOwner[i] = frontOwner;
            int j = _count - i - 1;
            r = _scalar[j].Range;
            if (r.WindowMax > behindMax) { behindMax = r.WindowMax; behindOwner = r.Min.Owner; }
            _suffixMaxWindow[j] = behindMax; _behindOwner[j] = behindOwner;
        }
    }
    internal int SortCandidates(ReadOnlySpan<EffectOrderPiece> strips, int attached, Point anchor)
    {
        if (_candidatesReady && _attached == attached && _anchor == anchor) return _count;
        _candidatesReady = true;
        _attached = attached;
        _anchor = anchor;
        for (int i = 0; i < _count; i++)
        {
            var p = strips[_ranges[i].Start];
            double x = (double)p.ScreenAnchor.X - anchor.X, y = (double)p.ScreenAnchor.Y - anchor.Y;
            _candidates[i] = new(i, p.Owner == attached, x * x + y * y, (uint)p.Owner);
        }
        Array.Sort(_candidates, 0, _count);
        return _count;
    }
    internal Range CandidateAt(int i) => _ranges[_candidates[i].Index];

    // At scalar d, owners with min <= d must all have max <= d (no split). They form a
    // prefix in min order. Their GPU minima and the remaining owners' GPU maxima prove
    // identical whole-owner sides, including window saturation/equality, in O(log U).
    internal bool WholeAndSameSides(EffectOrderResult legacy, EffectOrderResult packed, uint camera, out int blocker)
    {
        int lo = 0, hi = _count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (_scalar[mid].Range.Min.Depth <= legacy.Depth) lo = mid + 1;
            else hi = mid;
        }
        float window = EffectMobileOrder.Window(packed.Key, camera);
        if (lo > 0)
        {
            if (_prefixMaxDepth[lo - 1] > legacy.Depth) { blocker = _depthOwner[lo - 1]; return false; }
            if (window > _prefixMinWindow[lo - 1]) { blocker = _frontOwner[lo - 1]; return false; }
        }
        if (lo < _count && window <= _suffixMaxWindow[lo]) { blocker = _behindOwner[lo]; return false; }
        blocker = 0;
        return true;
    }
}
