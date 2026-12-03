#if CUO_DEVTOOLS
// Checks whole logical objects against Legacy CPU and GPU key/tie order; CUO_ORDER_CHECK=1.
// Lifetime: LONG-LIVED; retained rectangle/order invariant, no rendering changes.
using System;
using Microsoft.Xna.Framework;
using ClassicUO.Game.Scenes;
using Uo.Render;

namespace ClassicUO.OrderDiagnostics;

[Flags]
internal enum OrderAllowance : byte { None = 0, MobileWall = 1, MobileStrip = 2, LandClip = 4, Effect = 8 }

internal readonly record struct OrderPart(Rectangle Bounds, float CpuDepth, uint GpuKey,
    LegacyTieKey CpuTie, long GpuSequence, bool Comparable = true, bool Effect = false,
    OrderAllowance Allowance = OrderAllowance.None, OrderObjectInfo Source = default,
    OrderObjectInfo? RuleTarget = null, bool Mobile = false, int GpuSource = -1, bool Baked = false, uint GpuOrder = 0,
    bool Opaque = true, bool PackedTieKnown = true, bool StandardMobileStrip = true);

internal readonly record struct OrderPairResult(OrderVerdict Cpu, OrderVerdict Gpu,
    bool Parity, bool Allowed, OrderAllowance Rule, int Comparisons, bool Incomplete,
    int ChangeA = -1, int ChangeB = -1);

internal static class OrderLogicalRules
{
    internal static OrderPairResult Evaluate(ReadOnlySpan<OrderPart> a, ReadOnlySpan<OrderPart> b,
        uint camera, bool explicitTie, OrderAllowance enabled, int budget = 65536)
    {
        if (a.IsEmpty || b.IsEmpty) return default;
        Rectangle ab = a[0].Bounds, bb = b[0].Bounds;
        foreach (ref readonly var p in a) ab = Rectangle.Union(ab, p.Bounds);
        foreach (ref readonly var p in b) bb = Rectangle.Union(bb, p.Bounds);
        if (!ab.Intersects(bb)) return default;
        bool stripPair = StandardMobile(a) && StandardMobile(b);
        int cpu = 0, gpu = 0, unexplainedCpu = 0, unexplainedGpu = 0, visits = 0;
        bool parity = false, incomplete = false;
        int changeA = -1, changeB = -1, firstCpu = 0, firstGpu = 0;
        OrderAllowance rules = 0;
        for (int ai = 0; ai < a.Length; ai++)
        for (int bi = 0; bi < b.Length; bi++)
        {
            ref readonly var left = ref a[ai]; ref readonly var right = ref b[bi];
            // Once the logical rectangles overlap, compare the WHOLE units, as the
            // retained mobile/effect invariant does even if only an upper strip overlaps.
            if (budget-- <= 0) return Result(true);
            visits++;
            if (!left.Comparable || !right.Comparable) { incomplete = true; continue; }
            int c = left.CpuDepth.CompareTo(right.CpuDepth);
            if (c == 0) c = left.CpuTie.CompareTo(right.CpuTie);
            int cb = c >= 0 ? 1 : 2;
            cpu |= cb;
            float lz = Window(left.GpuKey, camera, explicitTie), rz = Window(right.GpuKey, camera, explicitTie);
            if (!float.IsFinite(lz) || !float.IsFinite(rz)) { incomplete = true; continue; }
            int g = rz.CompareTo(lz);
            bool samePrimary = TieDepth.Primary(left.GpuKey, explicitTie) == TieDepth.Primary(right.GpuKey, explicitTie);
            // Alpha promotion, CoT and explicit late-effect policy need fragment/pass
            // ownership. Do not turn an unavailable scalar answer into a clean verdict.
            if ((g == 0 || samePrimary) && (!left.Opaque && !left.Effect || !right.Opaque && !right.Effect
                || explicitTie && (left.Effect || right.Effect))) { incomplete = true; continue; }
            if (g == 0)
            {
                // Packed opaque depth uses LESS (first equal writer wins). Effects are
                // depth-read/inclusive; explicit ties use the Legacy precedence winner.
                if (explicitTie && (left.GpuOrder == 0 || right.GpuOrder == 0)) { incomplete = true; continue; }
                if (!explicitTie && (!left.PackedTieKnown || !right.PackedTieKnown)) { incomplete = true; continue; }
                g = explicitTie ? left.GpuOrder.CompareTo(right.GpuOrder)
                    : left.Effect != right.Effect ? left.Effect ? 1 : -1
                    : left.Effect ? left.GpuSequence.CompareTo(right.GpuSequence)
                    : right.GpuSequence.CompareTo(left.GpuSequence);
            }
            int gb = g >= 0 ? 1 : 2;
            if (firstCpu == 0) { firstCpu = cb; firstGpu = gb; }
            else if (changeA < 0 && (firstCpu != cb || firstGpu != gb)) { changeA = ai; changeB = bi; }
            gpu |= gb; parity |= cb != gb;
            var rule = (Evidence(left, right, stripPair) | Evidence(right, left, stripPair)) & enabled;
            rules |= rule;
            if (rule == 0) { unexplainedCpu |= cb; unexplainedGpu |= gb; }
        }
        return Result(incomplete);

        OrderPairResult Result(bool truncated)
        {
            bool split = cpu == 3 || gpu == 3;
            bool allowed = split && rules != 0 && unexplainedCpu != 3 && unexplainedGpu != 3 && !truncated;
            return new(Verdict(cpu), Verdict(gpu), parity, allowed, allowed ? rules : 0, visits, truncated, changeA, changeB);
        }
    }

    private static bool StandardMobile(ReadOnlySpan<OrderPart> parts)
    {
        foreach (ref readonly var p in parts) if (!p.Mobile || !p.StandardMobileStrip) return false;
        return true;
    }

    private static OrderAllowance Evidence(in OrderPart source, in OrderPart partner, bool stripPair)
    {
        if (source.RuleTarget is { } target && (target.Graphic != partner.Source.Graphic
            || target.X != partner.Source.X || target.Y != partner.Source.Y || target.Z != partner.Source.Z)) return 0;
        var rules = source.Allowance;
        if (!stripPair || !partner.Mobile || partner.Source.X + partner.Source.Y - source.Source.X - source.Source.Y != 1)
            rules &= ~OrderAllowance.MobileStrip;
        return rules;
    }

    private static OrderVerdict Verdict(int mask) => mask == 0 ? OrderVerdict.Disjoint : mask == 3 ? OrderVerdict.Split : OrderVerdict.Uniform;
    private static float Window(uint key, uint camera, bool explicitTie) => explicitTie
        ? TieDepth.TryProject(TieDepth.Primary(key, true), TieDepth.Primary(camera, true), out float z) ? z : float.NaN
        : Math.Clamp(.5f - unchecked((int)(key - camera)) * Uo.Render.Renderer.DepthScale, 0, 1);
}
#endif
