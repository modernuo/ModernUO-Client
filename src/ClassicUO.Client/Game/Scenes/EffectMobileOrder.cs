// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Configuration;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal readonly record struct EffectOrderPiece(Rectangle Bounds, float Depth, int TileX, int Rank, int Owner, float Anchor,
    Point ScreenAnchor = default, int TileSum = EffectMobileOrder.NoTileSum);
internal enum EffectOrderDecision : byte
{
    Unchanged, Adjusted, MultiMobileConflict, ClampBlocked, ConflictResolvedByNearest,
    ConflictResolvedIntact, ConflictImpossible, LandFloorBlocked
}
internal readonly record struct EffectOrderResult(float Depth, uint Key, EffectOrderDecision Decision,
    int ChosenMobile = 0, int BlockingMobile = 0)
{
    internal bool Ordered => Decision is EffectOrderDecision.Adjusted or EffectOrderDecision.ConflictResolvedByNearest
        or EffectOrderDecision.ConflictResolvedIntact;
}

/// <summary>One mobile anchor for effect comparisons; world strips retain their ordinary depths.</summary>
internal static class EffectMobileOrder
{
    [ThreadStatic] private static EffectConflictIndex _rawConflictIndex;
    internal static bool? OverrideForTests;
    internal static bool On => OverrideForTests ?? (Settings.GlobalSettings?.EffectMobileOrder == true);
    internal static uint Key(float depth, int x, int rank) => ClassicUO.Game.Scenes.GpuDepthKey.FromD((int)MathF.Round(depth * 100f) - 50, x, rank);
    internal const int NoTileSum = int.MinValue;

    internal static float Window(uint key, uint camera) => GpuDepthKey.Window(key, camera);
    internal static bool Passes(EffectOrderResult effect, in EffectOrderPiece piece, bool gpu, uint camera) => gpu
        ? Window(effect.Ordered ? effect.Key : GpuDepthKey.Promote(effect.Key), camera) <= Window(Key(piece.Depth, piece.TileX, piece.Rank), camera)
        : effect.Depth >= piece.Depth;

    // The requested side. A known tile diagonal decides (an effect a diagonal ahead of the
    // mobile's tile is in front even mid-step); the same diagonal compares depth with the anchor.
    internal static bool Front(float depth, in EffectOrderPiece strip, int effectTileSum) =>
        effectTileSum != NoTileSum && strip.TileSum != NoTileSum && effectTileSum != strip.TileSum
            ? effectTileSum > strip.TileSum
            : MathF.Round(depth * 100f) > MathF.Round(strip.Anchor * 100f);

    internal static EffectOrderResult Resolve(Rectangle bounds, float depth, int x,
        ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery, bool enabled, bool gpu, uint camera,
        int anchoredOwner = 0, Point effectAnchor = default, EffectConflictIndex conflictIndex = null,
        int effectTileSum = NoTileSum)
    {
        var original = new EffectOrderResult(depth, Key(depth, x, 7), EffectOrderDecision.Unchanged);
        if (!enabled) return original;
        float lo = float.NegativeInfinity, hi = float.PositiveInfinity;
        uint keyLo = 0, keyHi = uint.MaxValue;
        int firstOwner = 0;
        bool multiple = false;
        foreach (ref readonly var strip in strips)
        {
            if (!bounds.Intersects(strip.Bounds)) continue;
            if (firstOwner == 0) firstOwner = strip.Owner;
            else multiple |= firstOwner != strip.Owner;
        }
        if (firstOwner == 0) return original;
        int cursor = 0;
        ReadOnlySpan<EffectOrderPiece> unit;
        if (!multiple)
        {
            // effect_mobile_order: only strips whose bounds meet the effect constrain it, and an
            // effect already on its requested side of each of them keeps its submitted depth.
            bool intact = true;
            while (intact && !(unit = NextRelevantUnit(strips, ref cursor, firstOwner, false, bounds)).IsEmpty)
            foreach (ref readonly var strip in unit)
                if (bounds.Intersects(strip.Bounds) && Passes(original, strip, gpu, camera) != Front(depth, strip, effectTileSum))
                {
                    intact = false;
                    break;
                }
            if (intact) return original;
            cursor = 0;
        }
        while (!(unit = NextRelevantUnit(strips, ref cursor, firstOwner, multiple, bounds)).IsEmpty)
        foreach (ref readonly var strip in unit)
        {
            if (!multiple && !bounds.Intersects(strip.Bounds)) continue;
            bool front = Front(depth, strip, effectTileSum);
            uint endpoint = Key(strip.Depth, strip.TileX, strip.Rank);
            if (front)
            {
                lo = Math.Max(lo, (MathF.Round(strip.Depth * 100f) + 1) / 100f);
                keyLo = Math.Max(keyLo, endpoint == uint.MaxValue ? endpoint : endpoint + 1);
            }
            else
            {
                hi = Math.Min(hi, (MathF.Round(strip.Depth * 100f) - 1) / 100f);
                keyHi = Math.Min(keyHi, endpoint == 0 ? 0 : endpoint - 1);
            }
        }
        if (multiple)
        {
            // Every affected unit contributes its own closed envelope plus one quantum. A common
            // scalar/key must fit all of them, even when their anchors request the same side.
            cursor = 0;
            while (!(unit = NextRelevantUnit(strips, ref cursor, firstOwner, true, bounds)).IsEmpty)
            {
                float min = float.PositiveInfinity, max = float.NegativeInfinity;
                uint minKey = uint.MaxValue, maxKey = 0;
                foreach (ref readonly var part in unit)
                {
                    min = Math.Min(min, part.Depth);
                    max = Math.Max(max, part.Depth);
                    uint partKey = Key(part.Depth, part.TileX, part.Rank);
                    minKey = Math.Min(minKey, partKey);
                    maxKey = Math.Max(maxKey, partKey);
                }
                lo = Math.Max(lo, (MathF.Round(min * 100f) - 1) / 100f);
                hi = Math.Min(hi, (MathF.Round(max * 100f) + 1) / 100f);
                keyLo = Math.Max(keyLo, minKey == 0 ? 0 : minKey - 1);
                keyHi = Math.Min(keyHi, maxKey == uint.MaxValue ? maxKey : maxKey + 1);
            }
        }
        if (gpu ? keyLo > keyHi : lo > hi)
            return multiple ? ResolveNearest(bounds, original, x, strips, scenery, gpu, camera, anchoredOwner, effectAnchor, conflictIndex)
                : original with { Decision = EffectOrderDecision.ClampBlocked };

        // Only clamp the range validated for the active renderer; the unused range may be inverted.
        uint key = !gpu ? original.Key : keyHi == uint.MaxValue ? keyLo : keyLo == 0 ? keyHi : Math.Clamp(original.Key, keyLo, keyHi);
        float scalar = gpu ? depth : float.IsPositiveInfinity(hi) ? lo : float.IsNegativeInfinity(lo) ? hi : Math.Clamp(depth, lo, hi);
        float adjusted = gpu ? (MathF.Round(depth * 100f) + (GpuDepthKey.Primary(key) - GpuDepthKey.Primary(original.Key))) / 100f : scalar;
        var result = new EffectOrderResult(adjusted, gpu ? key : Key(adjusted, x, 7), EffectOrderDecision.Adjusted);
        // Saturation can make the single key step ineffective. Never search farther outside the endpoint.
        cursor = 0;
        while (!(unit = NextRelevantUnit(strips, ref cursor, firstOwner, multiple, bounds)).IsEmpty)
        foreach (ref readonly var strip in unit)
        {
            if (!multiple && !bounds.Intersects(strip.Bounds)) continue;
            bool front = Front(depth, strip, effectTileSum);
            if (Passes(result, strip, gpu, camera) != front || gpu && front && Window(result.Key, camera) >= Window(Key(strip.Depth, strip.TileX, strip.Rank), camera))
                return original with { Decision = EffectOrderDecision.ClampBlocked };
        }
        cursor = 0;
        while (!(unit = NextRelevantUnit(strips, ref cursor, firstOwner, multiple, bounds)).IsEmpty)
        foreach (ref readonly var strip in unit)
        {
            // The coordinator permits exactly one quantum past either endpoint. Any scenery
            // winner changed inside that tiny gap blocks the move; bounds are conservative.
            if (!multiple && !bounds.Intersects(strip.Bounds)) continue;
            bool behind = !Front(depth, strip, effectTileSum);
            uint stripKey = Key(strip.Depth, strip.TileX, strip.Rank);
            bool endpointMatch = gpu ? behind ? stripKey == keyHi + 1 : stripKey + 1 == keyLo
                : MathF.Abs(strip.Depth - (behind ? hi + .01f : lo - .01f)) < .001f;
            if (!endpointMatch) continue;
            var endpoint = new EffectOrderResult(strip.Depth, Key(strip.Depth, strip.TileX, strip.Rank), EffectOrderDecision.Adjusted);
            foreach (ref readonly var obstacle in scenery)
                if (bounds.Intersects(obstacle.Bounds) && Passes(endpoint, obstacle, gpu, camera) != Passes(result, obstacle, gpu, camera))
                    return original with { Decision = EffectOrderDecision.ClampBlocked };
        }
        return result.Depth == original.Depth && result.Key == original.Key && (!gpu || TieDepth.IsPromoted(original.Key, GpuDepthKey.On)) ? original : result;

    }

    private static EffectOrderResult ResolveNearest(Rectangle bounds, EffectOrderResult original, int x,
        ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery, bool gpu, uint camera,
        int anchoredOwner, Point effectAnchor, EffectConflictIndex index)
    {
        if (index == null)
        {
            index = _rawConflictIndex ??= new EffectConflictIndex();
            index.Invalidate();
        }
        index.Ensure(strips, bounds, camera);
        int count = index.SortCandidates(strips, anchoredOwner, effectAnchor);
        int preferred = strips[index.CandidateAt(0).Start].Owner, blocker = 0;
        for (int i = 0; i < count; i++)
        {
            var range = index.CandidateAt(i);
            // Validate the requested endpoint with signed camera-relative extrema before
            // advancing to another candidate. The frozen single-owner path stays untouched.
            float request = MathF.Round(original.Depth * 100f);
            // Synthetic callers can supply mixed anchors within an owner. Do not discard a
            // piece's requested side: such a candidate cannot be both whole and requested.
            if (request > range.AnchorMin && request <= range.AnchorMax) continue;
            bool front = request > range.AnchorMax;
            if (TryIntactEndpoint(bounds, x, range, scenery, index, front, gpu, camera,
                EffectOrderDecision.ConflictResolvedByNearest, out var result, out blocker)) return result;
        }
        // Preserve the submitted GPU tie promotion when the original placement is intact.
        var legacy = original with { Decision = EffectOrderDecision.ConflictResolvedIntact, ChosenMobile = preferred };
        var packed = legacy with { Key = GpuDepthKey.Promote(original.Key) };
        if (index.WholeAndSameSides(legacy, packed, camera, out blocker)) return gpu ? packed : legacy;
        for (int i = 0; i < count; i++)
        for (int side = 0; side < 2; side++)
            if (TryIntactEndpoint(bounds, x, index.CandidateAt(i), scenery, index, side != 0, gpu, camera,
                EffectOrderDecision.ConflictResolvedIntact, out var result, out blocker)) return result;
        return original with { Decision = EffectOrderDecision.ConflictImpossible, ChosenMobile = preferred, BlockingMobile = blocker };
    }

    private static bool TryIntactEndpoint(Rectangle bounds, int x, EffectConflictIndex.Range range,
        ReadOnlySpan<EffectOrderPiece> scenery, EffectConflictIndex index,
        bool front, bool gpu, uint camera, EffectOrderDecision decision, out EffectOrderResult result, out int blocker)
    {
        var scalarEnd = front ? range.Max : range.Min;
        var packedEnd = front ? range.KeyMax : range.KeyMin;
        uint endKey = Key(packedEnd.Depth, packedEnd.TileX, packedEnd.Rank);
        float scalar = (MathF.Round(scalarEnd.Depth * 100f) + (front ? 1 : -1)) / 100f;
        uint packedKey = front ? unchecked(endKey + 1) : unchecked(endKey - 1);
        int primaryStep = TieDepth.PrimaryStep(endKey, front ? 1 : -1, GpuDepthKey.On);
        var legacy = new EffectOrderResult(scalar, Key(scalar, x, 7), decision, range.Min.Owner);
        var packed = new EffectOrderResult((MathF.Round(packedEnd.Depth * 100f) + primaryStep) / 100f,
            packedKey, decision, range.Min.Owner);
        result = default;
        blocker = range.Min.Owner;
        float window = Window(packedKey, camera);
        if (front ? scalar < range.Max.Depth || window >= Window(endKey, camera)
            : scalar >= range.Min.Depth || window <= range.WindowMax) return false;
        if (!index.WholeAndSameSides(legacy, packed, camera, out blocker)) return false;
        blocker = range.Min.Owner;
        // Preserve the single-unit guard: compare only the one-quantum outside gap to
        // its endpoint. Interior scenery changes remain the intended mobile correction.
        var scalarEndpoint = new EffectOrderResult(scalarEnd.Depth, 0, EffectOrderDecision.Adjusted);
        var packedEndpoint = new EffectOrderResult(packedEnd.Depth, endKey, EffectOrderDecision.Adjusted);
        foreach (ref readonly var obstacle in scenery)
            if (bounds.Intersects(obstacle.Bounds)
                && (Passes(scalarEndpoint, obstacle, false, camera) != Passes(legacy, obstacle, false, camera)
                    || Passes(packedEndpoint, obstacle, true, camera) != Passes(packed, obstacle, true, camera))) return false;
        result = gpu ? packed : legacy;
        return true;
    }

    // EffectMobileFrame appends all pieces of each mobile together, once per draw. Walk those
    // units instead of searching the full frame for each piece (quadratic per effect in crowds).
    private static ReadOnlySpan<EffectOrderPiece> NextRelevantUnit(ReadOnlySpan<EffectOrderPiece> strips, scoped ref int cursor,
        int firstOwner, bool multiple, Rectangle bounds)
    {
        while (cursor < strips.Length)
        {
            var remaining = strips[cursor..];
            int owner = remaining[0].Owner, count = 1;
            while (count < remaining.Length && remaining[count].Owner == owner) count++;
            var unit = remaining[..count];
            cursor += count;
            if (!multiple)
            {
                if (owner == firstOwner) return unit;
                continue;
            }
            foreach (ref readonly var piece in unit)
                if (bounds.Intersects(piece.Bounds)) return unit;
        }
        return default;
    }
}
