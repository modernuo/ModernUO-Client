// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Configuration;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal readonly record struct EffectOrderPiece(Rectangle Bounds, float Depth, int TileX, int Rank, int Owner, float Anchor,
    Point ScreenAnchor = default);
internal enum EffectOrderDecision : byte { Unchanged, Adjusted, MultiMobileConflict, ClampBlocked, ConflictResolvedByNearest }
internal readonly record struct EffectOrderResult(float Depth, uint Key, EffectOrderDecision Decision,
    int ChosenMobile = 0, int BlockingMobile = 0)
{
    internal bool Ordered => Decision is EffectOrderDecision.Adjusted or EffectOrderDecision.ConflictResolvedByNearest;
}

/// <summary>One mobile anchor for effect comparisons; world strips retain their ordinary depths.</summary>
internal static class EffectMobileOrder
{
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
        int cursor = 0;
        ReadOnlySpan<EffectOrderPiece> chosen = default, unit;
        double nearest = double.PositiveInfinity;
        while (!(unit = NextRelevantUnit(strips, ref cursor, 0, true, bounds)).IsEmpty)
        {
            ref readonly var mobile = ref unit[0];
            // Draw-space anchor distance, independent of sprite size, trim, enumeration and camera
            // translation. Unsigned serial resolves exact ties. A live attachment wins over distance.
            double dx = (double)mobile.ScreenAnchor.X - effectAnchor.X;
            double dy = (double)mobile.ScreenAnchor.Y - effectAnchor.Y;
            double distance = dx * dx + dy * dy;
            if (chosen.IsEmpty || mobile.Owner == anchoredOwner || distance < nearest
                || distance == nearest && (uint)mobile.Owner < (uint)chosen[0].Owner)
            {
                chosen = unit;
                nearest = distance;
            }
            if (mobile.Owner == anchoredOwner) break;
        }

        int owner = chosen[0].Owner;
        var unresolved = original with { Decision = EffectOrderDecision.MultiMobileConflict, ChosenMobile = owner };
        // The ordinary single-unit resolver moves to the requested endpoint (one quantum outside
        // the whole unit), retaining option A ties and its scenery/window guards. Do not flip the
        // chosen mobile's anchor-side decision to hide an impossible placement.
        var result = Resolve(bounds, original.Depth, x, chosen, scenery, true, gpu, camera);
        if (result.Decision == EffectOrderDecision.ClampBlocked) return unresolved with { BlockingMobile = owner };
        result = result with { Decision = EffectOrderDecision.ConflictResolvedByNearest, ChosenMobile = owner };
        cursor = 0;
        while (!(unit = NextRelevantUnit(strips, ref cursor, 0, true, bounds)).IsEmpty)
        {
            bool front = Passes(result, unit[0], gpu, camera);
            foreach (ref readonly var strip in unit)
                if (Passes(result, strip, gpu, camera) != front)
                    return unresolved with { BlockingMobile = unit[0].Owner };
        }
        return result;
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
