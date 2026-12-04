#if CUO_DEVTOOLS
// Bounded scene aggregation for CUO_ORDER_CHECK; no references survive End/Clear.
// Lifetime: LONG-LIVED; logical membership and pair coverage of retained renderers.
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.OrderDiagnostics;

internal readonly record struct OrderIdentity(byte Kind, ulong Id, int X = 0, int Y = 0, int Z = 0, int Graphic = 0);
internal readonly record struct OrderObjectInfo(uint Serial, int Graphic, int X, int Y, int Z);

internal struct OrderCategoryCounts
{
    internal long Pairs, CompletePairs, SplitCpu, SplitGpu, Allowed, Parity, Incomplete, UnexpectedCpu, UnexpectedGpu;
    internal long IntraPairs, IntraComplete, IntraParity, IntraIncomplete;
}

internal sealed class OrderLogicalScene
{
    internal const int MaxObjects = 256, MaxParts = 4096, PairBudget = 32768, PartBudget = 65536;
    internal readonly OrderCategoryCounts[] Counts = new OrderCategoryCounts[5];
    internal readonly OrderCategoryCounts[] ReportedCounts = new OrderCategoryCounts[5];
    internal int DroppedObjects, DroppedParts, PairVisits, PartVisits, IncompletePairs;
    private struct Unit
    {
        internal OrderIdentity Id;
        internal OrderObjectInfo Info;
        internal Rectangle Bounds;
        internal int Categories, Head, Tail, Count, Parent;
        internal bool Incomplete;
    }
    private readonly Dictionary<OrderIdentity, int> _lookup = new(MaxObjects);
    private readonly Unit[] _units = new Unit[MaxObjects];
    private readonly OrderPart[] _parts = new OrderPart[MaxParts], _left = new OrderPart[MaxParts], _right = new OrderPart[MaxParts];
    private readonly int[] _next = new int[MaxParts];
    private int _unitCount, _partCount;
    internal int UnitCount => _unitCount;
    internal int PartCount => _partCount;
    internal ReadOnlySpan<OrderPart> Parts => _parts.AsSpan(0, _partCount);
    internal OrderPairResult LastFlag;
    internal OrderObjectInfo FlagA, FlagB;
    internal OrderIdentity FlagIdentityA, FlagIdentityB;
    internal int FlagCategories;
    private OrderPart _witnessA, _witnessB, _changedA, _changedB;
    internal string WitnessText => $"first_a={_witnessA.Source}/cpu={_witnessA.CpuDepth:R}/gpu={_witnessA.GpuKey} first_b={_witnessB.Source}/cpu={_witnessB.CpuDepth:R}/gpu={_witnessB.GpuKey} changed_a={_changedA.Source}/cpu={_changedA.CpuDepth:R}/gpu={_changedA.GpuKey} changed_b={_changedB.Source}/cpu={_changedB.CpuDepth:R}/gpu={_changedB.GpuKey}";

    internal void Add(OrderIdentity identity, int categories, OrderObjectInfo info, OrderPart part)
    {
        if (part.Bounds.IsEmpty) return;
        if (!_lookup.TryGetValue(identity, out int index))
        {
            if (_unitCount == MaxObjects) { DroppedObjects++; return; }
            index = _unitCount++;
            _lookup.Add(identity, index);
            _units[index] = new Unit { Id = identity, Info = info, Categories = categories, Head = -1, Tail = -1, Parent = index };
        }
        index = Root(index);
        ref var unit = ref _units[index];
        unit.Categories |= categories;
        if (_partCount == MaxParts) { unit.Incomplete = true; DroppedParts++; return; }
        if (unit.Tail >= 0) _next[unit.Tail] = _partCount;
        else unit.Head = _partCount;
        unit.Tail = _partCount;
        _next[_partCount] = -1;
        _parts[_partCount++] = part;
        unit.Bounds = unit.Count++ == 0 ? part.Bounds : Rectangle.Union(unit.Bounds, part.Bounds);
    }

    internal void MarkIncomplete(OrderIdentity id)
    {
        if (_lookup.TryGetValue(id, out int index)) _units[Root(index)].Incomplete = true;
    }

    internal void Join(OrderIdentity a, OrderIdentity b)
    {
        if (!_lookup.TryGetValue(a, out int ai) || !_lookup.TryGetValue(b, out int bi)) return;
        ai = Root(ai); bi = Root(bi);
        if (ai == bi) return;
        ref var left = ref _units[ai]; ref var right = ref _units[bi];
        if (left.Tail >= 0) _next[left.Tail] = right.Head;
        else left.Head = right.Head;
        if (right.Tail >= 0) left.Tail = right.Tail;
        if (right.Count != 0) left.Bounds = left.Count == 0 ? right.Bounds : Rectangle.Union(left.Bounds, right.Bounds);
        left.Count += right.Count;
        left.Categories |= right.Categories;
        left.Incomplete |= right.Incomplete;
        right.Parent = ai;
    }

    private int Root(int index)
    {
        while (_units[index].Parent != index) index = _units[index].Parent;
        return index;
    }

    internal void Analyze(uint camera, bool explicitTie, OrderAllowance enabled)
    {
        PairVisits = PartVisits = FlagCategories = IncompletePairs = 0;
        for (int i = 0; i < _unitCount; i++)
        {
            ref readonly var a = ref _units[i];
            if (a.Parent != i || a.Count == 0) continue;
            Copy(a.Head, _left);
            AnalyzeWithin(a, camera, explicitTie);
            for (int j = i + 1; j < _unitCount; j++)
            {
                if (PairVisits >= PairBudget || PartVisits >= PartBudget) return;
                PairVisits++;
                ref readonly var b = ref _units[j];
                int categories = a.Categories | b.Categories;
                if (b.Parent != j || b.Count == 0 || categories == 0 || !a.Bounds.Intersects(b.Bounds)) continue;
                Copy(b.Head, _right);
                int probes = (int)Math.Min((long)a.Count * b.Count, PartBudget - PartVisits);
                var result = OrderLogicalRules.Evaluate(_left.AsSpan(0, a.Count), _right.AsSpan(0, b.Count), camera, explicitTie, enabled, probes);
                PartVisits += probes;
                if (a.Incomplete || b.Incomplete) result = result with { Incomplete = true, Allowed = false, Rule = 0 };
                if (result.Incomplete) IncompletePairs++;
                if (result.Cpu == OrderVerdict.Disjoint && !result.Incomplete) continue;
                for (int category = 0; category < Counts.Length; category++)
                {
                    if ((categories & (1 << category)) == 0) continue;
                    ref var count = ref Counts[category];
                    count.Pairs++;
                    count.CompletePairs += !result.Incomplete ? 1 : 0;
                    count.SplitCpu += result.Cpu == OrderVerdict.Split ? 1 : 0;
                    count.SplitGpu += result.Gpu == OrderVerdict.Split ? 1 : 0;
                    count.Allowed += result.Allowed ? 1 : 0;
                    // Missing coverage cannot undo a failure witnessed by comparable parts.
                    count.UnexpectedCpu += result.Cpu == OrderVerdict.Split && !result.Allowed ? 1 : 0;
                    count.UnexpectedGpu += result.Gpu == OrderVerdict.Split && !result.Allowed ? 1 : 0;
                    count.Parity += result.Parity ? 1 : 0;
                    count.Incomplete += result.Incomplete ? 1 : 0;
                }
                if (FlagCategories == 0 && (result.Cpu == OrderVerdict.Split || result.Gpu == OrderVerdict.Split || result.Parity || result.Incomplete))
                {
                    LastFlag = result; FlagA = a.Info; FlagB = b.Info; FlagCategories = categories;
                    FlagIdentityA = a.Id; FlagIdentityB = b.Id;
                    _witnessA = _left[0]; _witnessB = _right[0];
                    _changedA = result.ChangeA >= 0 ? _left[result.ChangeA] : default;
                    _changedB = result.ChangeB >= 0 ? _right[result.ChangeB] : default;
                }
            }
        }
    }

    private void AnalyzeWithin(in Unit unit, uint camera, bool explicitTie)
    {
        int category = (unit.Categories & (1 << (int)OrderCategory.MobileStrips)) != 0
            ? (int)OrderCategory.EquipmentLayers : (int)OrderCategory.ItemStacks;
        if (category == (int)OrderCategory.ItemStacks && (unit.Categories & (1 << category)) == 0) return;
        for (int i = 0; i < unit.Count; i++)
        for (int j = i + 1; j < unit.Count; j++)
        {
            if (PairVisits >= PairBudget || PartVisits >= PartBudget) return;
            PairVisits++; PartVisits++;
            if (!_left[i].Bounds.Intersects(_left[j].Bounds)) continue;
            var result = OrderLogicalRules.Evaluate(_left.AsSpan(i, 1), _left.AsSpan(j, 1), camera, explicitTie, 0);
            bool incomplete = unit.Incomplete || result.Incomplete;
            ref var count = ref Counts[category];
            count.IntraPairs++;
            count.IntraComplete += incomplete ? 0 : 1;
            count.IntraIncomplete += incomplete ? 1 : 0;
            count.IntraParity += result.Parity ? 1 : 0;
            if (incomplete) IncompletePairs++;
            if (FlagCategories == 0 && (result.Parity || incomplete))
            {
                LastFlag = result with { Incomplete = incomplete };
                FlagA = FlagB = unit.Info; FlagIdentityA = FlagIdentityB = unit.Id;
                FlagCategories = 1 << category;
                _witnessA = _changedA = _left[i]; _witnessB = _changedB = _left[j];
            }
        }
    }

    private void Copy(int head, OrderPart[] target)
    {
        int count = 0;
        for (int p = head; p >= 0; p = _next[p]) target[count++] = _parts[p];
    }

    internal void Clear()
    {
        _lookup.Clear();
        _unitCount = _partCount = DroppedObjects = DroppedParts = PairVisits = PartVisits = FlagCategories = IncompletePairs = 0;
    }

    internal static bool SubmissionId(in OrderPart p, int captured, int submitted, uint first, out uint id)
    {
        id = 0;
        if (p.GpuSource < 0) return false;
        if (p.Baked) { id = (uint)p.GpuSource; return true; }
        int index = captured - 1 - p.GpuSource;
        if ((uint)index >= (uint)submitted) return false;
        id = first + (uint)index;
        return true;
    }

    internal int ApplyGpuSubmission(int captured, int submitted, uint first, int bakedCount,
        IReadOnlyDictionary<uint, TieDraw> orders, bool explicitTie)
    {
        int missing = 0;
        for (int i = 0; i < _partCount; i++)
        {
            var p = _parts[i];
            if (!SubmissionId(p, captured, submitted, first, out uint id))
            {
                _parts[i] = p with { Comparable = false }; missing++; continue;
            }
            long sequence = p.Baked ? p.GpuSequence : (long)bakedCount + captured - 1 - p.GpuSource;
            uint order = 0;
            uint key = p.GpuKey;
            if (explicitTie)
            {
                if (!orders.TryGetValue(id, out var draw) || draw.Order == 0) { missing++; p = p with { Comparable = false }; }
                else { order = draw.Order; key = TieDepth.Encode(draw.Primary, 0, 0, true); }
            }
            _parts[i] = p with { GpuSequence = sequence, GpuOrder = order, GpuKey = key };
        }
        return missing;
    }
}
#endif
