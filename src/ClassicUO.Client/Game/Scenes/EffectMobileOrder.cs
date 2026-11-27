// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Configuration;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal readonly record struct EffectOrderPiece(Rectangle Bounds, float Depth, int TileX, int Rank, int Owner, float Anchor,
    Point ScreenAnchor = default);
internal enum EffectOrderDecision : byte
{
    Unchanged, Adjusted, MultiMobileConflict, ClampBlocked, ConflictResolvedByNearest,
    ConflictResolvedIntact, ConflictImpossible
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
    private readonly record struct OwnerRange(int Start, int Count);
    internal static bool? OverrideForTests;
    internal static bool On => OverrideForTests ?? (Settings.GlobalSettings?.EffectMobileOrder == true);
    internal static uint Key(float depth, int x, int rank) => BakeJob.DepthKeyD((int)MathF.Round(depth * 100f) - 50, x, rank);

    internal static float Window(uint key, uint camera) => Math.Clamp(.5f - unchecked((int)(key - camera)) * Uo.Render.Renderer.DepthScale, 0f, 1f);
    internal static bool Passes(EffectOrderResult effect, in EffectOrderPiece piece, bool gpu, uint camera) => gpu
        ? Window(effect.Ordered ? effect.Key : effect.Key | 127u, camera) <= Window(Key(piece.Depth, piece.TileX, piece.Rank), camera)
        : effect.Depth >= piece.Depth;

    internal static EffectOrderResult Resolve(Rectangle bounds, float depth, int x,
        ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery, bool enabled, bool gpu, uint camera,
        int anchoredOwner = 0, Point effectAnchor = default)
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
        while (!(unit = NextRelevantUnit(strips, ref cursor, firstOwner, multiple, bounds)).IsEmpty)
        foreach (ref readonly var strip in unit)
        {
            bool front = MathF.Round(depth * 100f) > MathF.Round(strip.Anchor * 100f);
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
            return multiple ? ResolveNearest(bounds, original, x, strips, scenery, gpu, camera, anchoredOwner, effectAnchor)
                : original with { Decision = EffectOrderDecision.ClampBlocked };

        // Only clamp the range validated for the active renderer; the unused range may be inverted.
        uint key = !gpu ? original.Key : keyHi == uint.MaxValue ? keyLo : keyLo == 0 ? keyHi : Math.Clamp(original.Key, keyLo, keyHi);
        float scalar = gpu ? depth : float.IsPositiveInfinity(hi) ? lo : float.IsNegativeInfinity(lo) ? hi : Math.Clamp(depth, lo, hi);
        float adjusted = gpu ? (MathF.Round(depth * 100f) + unchecked((int)(key >> 7) - (int)(original.Key >> 7))) / 100f : scalar;
        var result = new EffectOrderResult(adjusted, gpu ? key : Key(adjusted, x, 7), EffectOrderDecision.Adjusted);
        // Saturation can make the single key step ineffective. Never search farther outside the endpoint.
        cursor = 0;
        while (!(unit = NextRelevantUnit(strips, ref cursor, firstOwner, multiple, bounds)).IsEmpty)
        foreach (ref readonly var strip in unit)
        {
            bool front = MathF.Round(depth * 100f) > MathF.Round(strip.Anchor * 100f);
            if (Passes(result, strip, gpu, camera) != front || gpu && front && Window(result.Key, camera) >= Window(Key(strip.Depth, strip.TileX, strip.Rank), camera))
                return original with { Decision = EffectOrderDecision.ClampBlocked };
        }
        cursor = 0;
        while (!(unit = NextRelevantUnit(strips, ref cursor, firstOwner, multiple, bounds)).IsEmpty)
        foreach (ref readonly var strip in unit)
        {
            // The coordinator permits exactly one quantum past either endpoint. Any scenery
            // winner changed inside that tiny gap blocks the move; bounds are conservative.
            bool behind = MathF.Round(depth * 100f) <= MathF.Round(strip.Anchor * 100f);
            uint stripKey = Key(strip.Depth, strip.TileX, strip.Rank);
            bool endpointMatch = gpu ? behind ? stripKey == keyHi + 1 : stripKey + 1 == keyLo
                : MathF.Abs(strip.Depth - (behind ? hi + .01f : lo - .01f)) < .001f;
            if (!endpointMatch) continue;
            var endpoint = new EffectOrderResult(strip.Depth, Key(strip.Depth, strip.TileX, strip.Rank), EffectOrderDecision.Adjusted);
            foreach (ref readonly var obstacle in scenery)
                if (bounds.Intersects(obstacle.Bounds) && Passes(endpoint, obstacle, gpu, camera) != Passes(result, obstacle, gpu, camera))
                    return original with { Decision = EffectOrderDecision.ClampBlocked };
        }
        return result.Depth == original.Depth && result.Key == original.Key && (!gpu || (original.Key & 127u) == 127u) ? original : result;

    }

    private static EffectOrderResult ResolveNearest(Rectangle bounds, EffectOrderResult original, int x,
        ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery, bool gpu, uint camera,
        int anchoredOwner, Point effectAnchor)
    {
        int preferred = 0, blocker = 0;
        Span<OwnerRange> storage = stackalloc OwnerRange[128];
        ReadOnlySpan<OwnerRange> relevant = storage[..CacheCandidates(strips, bounds, anchoredOwner, effectAnchor, storage)];
        int candidateCursor = 0;
        ReadOnlySpan<EffectOrderPiece> chosen = default;
        // Cache only owner ranges, not copied geometry. An exceptionally crowded overlap uses
        // ordered scans instead of truncating candidates or allocating a larger scratch list.
        while (!(chosen = NextCandidate(strips, bounds, chosen, anchoredOwner, effectAnchor, relevant, ref candidateCursor)).IsEmpty)
        {
            if (preferred == 0) preferred = chosen[0].Owner;
            // Preserve Option A and all single-unit scenery/window guards. A placement is feasible
            // only if both renderers keep every overlapping unit whole on the same side.
            if (TryConflictPlacement(bounds, original.Depth, x, chosen, strips, scenery, relevant, gpu, camera,
                EffectOrderDecision.ConflictResolvedByNearest, out var result, out blocker)) return result;
        }

        // Keeping an already intact original order needs no outside-gap move. Preserve the GPU's
        // ordinary promoted tie key when marking that placement as explicitly ordered.
        var legacy = original with { Decision = EffectOrderDecision.ConflictResolvedIntact, ChosenMobile = preferred };
        var packed = legacy with { Key = original.Key | 127u };
        if (WholeAndSameSides(bounds, strips, relevant, legacy, packed, camera, out blocker)) return gpu ? packed : legacy;

        chosen = default;
        candidateCursor = 0;
        while (!(chosen = NextCandidate(strips, bounds, chosen, anchoredOwner, effectAnchor, relevant, ref candidateCursor)).IsEmpty)
        {
            // No requested side worked. Every intact region borders a whole-unit endpoint;
            // enumerate both sides with the same outside-gap scenery and window guards.
            for (int side = 0; side < 2; side++)
            {
                if (TryIntactEndpoint(bounds, x, chosen, strips, scenery, relevant, side != 0, gpu, camera,
                    out var result, out blocker)) return result;
            }
        }
        return original with { Decision = EffectOrderDecision.ConflictImpossible, ChosenMobile = preferred, BlockingMobile = blocker };
    }

    private static int CacheCandidates(ReadOnlySpan<EffectOrderPiece> strips, Rectangle bounds,
        int anchoredOwner, Point effectAnchor, Span<OwnerRange> storage)
    {
        int cursor = 0, count = 0;
        ReadOnlySpan<EffectOrderPiece> unit;
        while (!(unit = NextRelevantUnit(strips, ref cursor, 0, true, bounds)).IsEmpty)
        {
            if (count == storage.Length) return 0; // Complete scan fallback; no owner is dropped.
            int position = count++;
            while (position > 0 && CompareCandidate(unit[0], strips[storage[position - 1].Start], anchoredOwner, effectAnchor) < 0)
            {
                storage[position] = storage[position - 1];
                position--;
            }
            storage[position] = new OwnerRange(cursor - unit.Length, unit.Length);
        }
        return count;
    }

    private static ReadOnlySpan<EffectOrderPiece> NextConflictUnit(ReadOnlySpan<EffectOrderPiece> strips,
        Rectangle bounds, scoped ReadOnlySpan<OwnerRange> relevant, scoped ref int cursor)
    {
        if (relevant.IsEmpty) return NextRelevantUnit(strips, ref cursor, 0, true, bounds);
        if (cursor == relevant.Length) return default;
        var range = relevant[cursor++];
        return strips.Slice(range.Start, range.Count);
    }

    private static ReadOnlySpan<EffectOrderPiece> NextCandidate(ReadOnlySpan<EffectOrderPiece> strips,
        Rectangle bounds, ReadOnlySpan<EffectOrderPiece> previous, int anchoredOwner, Point effectAnchor,
        scoped ReadOnlySpan<OwnerRange> relevant, scoped ref int candidateCursor)
    {
        if (!relevant.IsEmpty) return NextConflictUnit(strips, bounds, relevant, ref candidateCursor);
        int cursor = 0;
        ReadOnlySpan<EffectOrderPiece> best = default, unit;
        while (!(unit = NextRelevantUnit(strips, ref cursor, 0, true, bounds)).IsEmpty)
        {
            if (!previous.IsEmpty && CompareCandidate(unit[0], previous[0], anchoredOwner, effectAnchor) <= 0) continue;
            if (best.IsEmpty || CompareCandidate(unit[0], best[0], anchoredOwner, effectAnchor) < 0) best = unit;
        }
        return best;
    }

    private static int CompareCandidate(in EffectOrderPiece a, in EffectOrderPiece b, int anchoredOwner, Point effectAnchor)
    {
        if ((a.Owner == anchoredOwner) != (b.Owner == anchoredOwner)) return a.Owner == anchoredOwner ? -1 : 1;
        // Draw-space distance is independent of trim, sprite size and enumeration. Cast before
        // subtraction to avoid overflow; unsigned serial resolves exact ties.
        double ax = (double)a.ScreenAnchor.X - effectAnchor.X, ay = (double)a.ScreenAnchor.Y - effectAnchor.Y;
        double bx = (double)b.ScreenAnchor.X - effectAnchor.X, by = (double)b.ScreenAnchor.Y - effectAnchor.Y;
        int distance = (ax * ax + ay * ay).CompareTo(bx * bx + by * by);
        return distance != 0 ? distance : ((uint)a.Owner).CompareTo((uint)b.Owner);
    }

    private static bool TryConflictPlacement(Rectangle bounds, float request, int x,
        ReadOnlySpan<EffectOrderPiece> chosen, ReadOnlySpan<EffectOrderPiece> strips,
        ReadOnlySpan<EffectOrderPiece> scenery, ReadOnlySpan<OwnerRange> relevant, bool gpu, uint camera, EffectOrderDecision decision,
        out EffectOrderResult result, out int blocker)
    {
        var legacy = Resolve(bounds, request, x, chosen, scenery, true, false, camera);
        var packed = Resolve(bounds, request, x, chosen, scenery, true, true, camera);
        result = default;
        blocker = chosen[0].Owner;
        if (legacy.Decision == EffectOrderDecision.ClampBlocked || packed.Decision == EffectOrderDecision.ClampBlocked) return false;
        legacy = legacy with { Decision = decision, ChosenMobile = chosen[0].Owner };
        packed = packed with { Decision = decision, ChosenMobile = chosen[0].Owner };
        if (!WholeAndSameSides(bounds, strips, relevant, legacy, packed, camera, out blocker)) return false;
        result = gpu ? packed : legacy;
        return true;
    }

    private static bool TryIntactEndpoint(Rectangle bounds, int x, ReadOnlySpan<EffectOrderPiece> chosen,
        ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery, ReadOnlySpan<OwnerRange> relevant,
        bool front, bool gpu, uint camera, out EffectOrderResult result, out int blocker)
    {
        var scalarEnd = chosen[0];
        var packedEnd = chosen[0];
        uint endKey = Key(packedEnd.Depth, packedEnd.TileX, packedEnd.Rank);
        foreach (ref readonly var piece in chosen)
        {
            if (front ? piece.Depth > scalarEnd.Depth : piece.Depth < scalarEnd.Depth) scalarEnd = piece;
            uint key = Key(piece.Depth, piece.TileX, piece.Rank);
            // Window ordering is camera-relative and signed, including across uint wrap.
            // Raw unsigned extrema can falsely reject both sides of an otherwise ordinary unit.
            int offset = unchecked((int)(key - camera)), endOffset = unchecked((int)(endKey - camera));
            if (front ? offset > endOffset : offset < endOffset) { packedEnd = piece; endKey = key; }
        }
        float scalar = (MathF.Round(scalarEnd.Depth * 100f) + (front ? 1 : -1)) / 100f;
        uint packedKey = front ? unchecked(endKey + 1) : unchecked(endKey - 1);
        int primaryStep = front ? (endKey & 127u) == 127u ? 1 : 0 : (endKey & 127u) == 0 ? -1 : 0;
        var legacy = new EffectOrderResult(scalar, Key(scalar, x, 7), EffectOrderDecision.ConflictResolvedIntact, chosen[0].Owner);
        var packed = new EffectOrderResult((MathF.Round(packedEnd.Depth * 100f) + primaryStep) / 100f,
            packedKey, EffectOrderDecision.ConflictResolvedIntact, chosen[0].Owner);
        result = default;
        blocker = chosen[0].Owner;
        if (front && Window(packedKey, camera) >= Window(endKey, camera)) return false;
        // Preserve the single-unit guard: compare only the one-quantum outside gap to
        // its endpoint. Interior scenery changes remain the intended mobile correction.
        var scalarEndpoint = new EffectOrderResult(scalarEnd.Depth, 0, EffectOrderDecision.Adjusted);
        var packedEndpoint = new EffectOrderResult(packedEnd.Depth, endKey, EffectOrderDecision.Adjusted);
        foreach (ref readonly var obstacle in scenery)
            if (bounds.Intersects(obstacle.Bounds)
                && (Passes(scalarEndpoint, obstacle, false, camera) != Passes(legacy, obstacle, false, camera)
                    || Passes(packedEndpoint, obstacle, true, camera) != Passes(packed, obstacle, true, camera))) return false;
        if (!WholeAndSameSides(bounds, strips, relevant, legacy, packed, camera, out blocker)) return false;
        result = gpu ? packed : legacy;
        return true;
    }

    private static bool WholeAndSameSides(Rectangle bounds, ReadOnlySpan<EffectOrderPiece> strips,
        ReadOnlySpan<OwnerRange> relevant, EffectOrderResult legacy, EffectOrderResult packed, uint camera, out int blocker)
    {
        int cursor = 0;
        ReadOnlySpan<EffectOrderPiece> unit;
        while (!(unit = NextConflictUnit(strips, bounds, relevant, ref cursor)).IsEmpty)
        {
            bool front = Passes(legacy, unit[0], false, camera);
            foreach (ref readonly var strip in unit)
                if (Passes(legacy, strip, false, camera) != front || Passes(packed, strip, true, camera) != front)
                {
                    blocker = unit[0].Owner;
                    return false;
                }
        }
        blocker = 0;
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
