#if CUO_DEVTOOLS
// Checks category/partner ordering using each renderer's depth and tie rules; CUO_ORDER_CHECK=1.
// Lifetime: LONG-LIVED. Retained order invariants, independent of experimental switches.
using System;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.OrderDiagnostics;

internal enum OrderCategory : byte { MobileStrips, MultiTileStatics, ItemStacks, EquipmentLayers, MultiComponents }
internal enum OrderPartner : byte { Effect, Item, Mobile, Static }
internal enum OrderVerdict : byte { Disjoint, Uniform, Split }

internal readonly record struct OrderStrip(Rectangle Bounds, float Depth, int TileX, int Rank);

// Phase 1 effect rules remain independent of the bounded logical-scene collector.
internal interface IOrderInvariantPair
{
    OrderCategory Category { get; }
    OrderPartner Partner { get; }
    OrderVerdict Evaluate(bool gpu);
}

internal static class OrderInvariantRules
{
    internal static bool Passes(float effectDepth, int effectX, int effectRank,
        float stripDepth, int stripX, int stripRank, bool gpu)
    {
        if (!gpu)
        {
            // Legacy's projection reverses the sign; effects use LessEqual and never write depth.
            return effectDepth >= stripDepth;
        }

        uint effect = GpuDepthKey.Promote(Key(effectDepth, effectX, effectRank));
        uint strip = Key(stripDepth, stripX, stripRank);
        return GpuDepthKey.On ? GpuDepthKey.Primary(effect) >= GpuDepthKey.Primary(strip) : effect >= strip;
    }

    private static uint Key(float depth, int x, int rank) =>
        GpuDepthKey.FromD((int)MathF.Round(depth * 100f) - 50, x, rank);

    internal static OrderVerdict Evaluate(ReadOnlySpan<OrderStrip> strips, Rectangle bounds,
        float depth, int x, int rank, bool gpu)
    {
        bool seen = false, previous = false;
        foreach (ref readonly OrderStrip strip in strips)
        {
            if (!bounds.Intersects(strip.Bounds)) continue;
            bool current = Passes(depth, x, rank, strip.Depth, strip.TileX, strip.Rank, gpu);
            if (seen && current != previous) return OrderVerdict.Split;
            seen = true;
            previous = current;
        }
        return seen ? OrderVerdict.Uniform : OrderVerdict.Disjoint;
    }

    // tight: only strips whose bounds meet the effect can show a split (effect_mobile_order's
    // tight overlap); otherwise every strip of the unit counts (split_unit, the earlier rule).
    internal static OrderVerdict Evaluate(ReadOnlySpan<EffectOrderPiece> strips, int owner,
        Rectangle bounds, EffectOrderResult effect, bool gpu, uint camera, bool tight = false)
    {
        bool seen = false, previous = false, overlaps = false, split = false;
        foreach (ref readonly var strip in strips)
        {
            if (strip.Owner != owner) continue;
            bool meets = bounds.Intersects(strip.Bounds);
            overlaps |= meets;
            if (tight && !meets) continue;
            bool current = EffectMobileOrder.Passes(effect, strip, gpu, camera);
            split |= seen && current != previous;
            previous = current;
            seen = true;
        }
        return !overlaps ? OrderVerdict.Disjoint : split ? OrderVerdict.Split : OrderVerdict.Uniform;
    }

    internal static bool ParityMismatch(ReadOnlySpan<EffectOrderPiece> strips, int owner, Rectangle bounds,
        EffectOrderResult actual, EffectOrderResult other, bool gpu, uint camera)
    {
        foreach (ref readonly var strip in strips)
            if (strip.Owner == owner && bounds.Intersects(strip.Bounds)
                && EffectMobileOrder.Passes(actual, strip, gpu, camera) != EffectMobileOrder.Passes(other, strip, !gpu, camera))
                return true;
        return false;
    }

    internal static int Crossings(ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery,
        int owner, Rectangle bounds, EffectOrderResult original, EffectOrderResult actual, bool gpu, uint camera)
    {
        // Compare the submitted key, including ordinary effect tie promotion. An intact
        // fallback may mark that same key explicitly without moving the rendered effect.
        if (gpu ? (original.Ordered ? original.Key : GpuDepthKey.Promote(original.Key)) == (actual.Ordered ? actual.Key : GpuDepthKey.Promote(actual.Key))
            : original.Depth == actual.Depth) return 0;
        // A conflict deliberately discards other units' scenery envelopes. Its allowed move is
        // bounded by the chosen unit; zero-split still applies independently to every owner.
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        uint minKey = uint.MaxValue, maxKey = 0;
        int minOffset = int.MaxValue, maxOffset = int.MinValue;
        bool overlaps = false;
        // A single-unit move is bounded by the strips meeting the effect; a conflict by the
        // chosen whole unit.
        bool tight = actual.ChosenMobile == 0;
        if (actual.ChosenMobile != 0) owner = actual.ChosenMobile;
        foreach (ref readonly var strip in strips)
        {
            if (strip.Owner != owner) continue;
            bool meets = bounds.Intersects(strip.Bounds);
            overlaps |= meets;
            if (tight && !meets) continue;
            min = Math.Min(min, strip.Depth);
            max = Math.Max(max, strip.Depth);
            uint key = EffectMobileOrder.Key(strip.Depth, strip.TileX, strip.Rank);
            int offset = unchecked((int)(key - camera));
            if (offset <= minOffset) { minOffset = offset; minKey = key; }
            if (offset >= maxOffset) { maxOffset = offset; maxKey = key; }
        }
        if (!overlaps) return 0;
        int crossings = 0;
        foreach (ref readonly var piece in scenery)
        {
            if (!bounds.Intersects(piece.Bounds)) continue;
            // Compare only the outside gap to its nearest endpoint. Interior scenery changes
            // are the intended mobile correction, including when the original lies outside.
            // Match the submitted camera-relative key order, including a one-step uint wrap.
            int actualOffset = unchecked((int)((actual.Ordered ? actual.Key : GpuDepthKey.Promote(actual.Key)) - camera));
            var endpoint = gpu
                ? new EffectOrderResult(0, actualOffset < minOffset ? minKey : maxKey, EffectOrderDecision.Adjusted)
                : new EffectOrderResult(actual.Depth < min ? min : max, 0, EffectOrderDecision.Unchanged);
            bool outside = gpu ? actualOffset < minOffset || actualOffset > maxOffset : actual.Depth < min || actual.Depth > max;
            if (outside && EffectMobileOrder.Passes(endpoint, piece, gpu, camera) != EffectMobileOrder.Passes(actual, piece, gpu, camera))
                crossings++;
        }
        return crossings;
    }

    internal static bool IsAllowed(OrderCategory category, OrderPartner partner, string rule) =>
        category == OrderCategory.MobileStrips && partner == OrderPartner.Static && rule == "mobile_wall_order";

    // Whole-scene categories and non-effect partners use OrderLogicalRules and OrderLogicalScene.
}
#endif
