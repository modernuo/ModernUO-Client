// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Configuration;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.UnitTests.Game.Scenes.Reference54145fe6f;

internal readonly record struct EffectOrderPiece(Rectangle Bounds, float Depth, int TileX, int Rank, int Owner, float Anchor);
internal enum EffectOrderDecision : byte { Unchanged, Adjusted, MultiMobileConflict, ClampBlocked }
internal readonly record struct EffectOrderResult(float Depth, uint Key, EffectOrderDecision Decision);

/// <summary>
/// Test-only reference oracle frozen from commit 54145fe6f, before d853af8f1's contiguous-owner
/// scan optimization and the nearest-mobile conflict policy. Only the namespace/class name and
/// this comment differ from that source. Keep its records and helpers independent of production;
/// do not update this oracle when changing the live resolver.
/// </summary>
internal static class FrozenEffectMobileOrder54145fe6f
{
    internal static bool? OverrideForTests;
    internal static bool On => OverrideForTests ?? (Settings.GlobalSettings?.EffectMobileOrder == true);
    internal static uint Key(float depth, int x, int rank) => BakeJob.DepthKeyD((int)MathF.Round(depth * 100f) - 50, x, rank);

    internal static float Window(uint key, uint camera) => Math.Clamp(.5f - unchecked((int)(key - camera)) * Uo.Render.Renderer.DepthScale, 0f, 1f);
    internal static bool Passes(EffectOrderResult effect, in EffectOrderPiece piece, bool gpu, uint camera) => gpu
        ? Window(effect.Decision == EffectOrderDecision.Adjusted ? effect.Key : effect.Key | 127u, camera) <= Window(Key(piece.Depth, piece.TileX, piece.Rank), camera)
        : effect.Depth >= piece.Depth;

    internal static EffectOrderResult Resolve(Rectangle bounds, float depth, int x,
        ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery, bool enabled, bool gpu, uint camera)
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
        foreach (ref readonly var strip in strips)
        {
            if (!Relevant(strip.Owner, firstOwner, multiple, bounds, strips)) continue;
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
            foreach (ref readonly var unit in strips)
            {
                if (!Relevant(unit.Owner, firstOwner, true, bounds, strips)) continue;
                float min = float.PositiveInfinity, max = float.NegativeInfinity;
                uint minKey = uint.MaxValue, maxKey = 0;
                foreach (ref readonly var part in strips)
                {
                    if (part.Owner != unit.Owner) continue;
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
            return original with { Decision = multiple ? EffectOrderDecision.MultiMobileConflict : EffectOrderDecision.ClampBlocked };

        uint key = keyHi == uint.MaxValue ? keyLo : keyLo == 0 ? keyHi : Math.Clamp(original.Key, keyLo, keyHi);
        float scalar = float.IsPositiveInfinity(hi) ? lo : float.IsNegativeInfinity(lo) ? hi : Math.Clamp(depth, lo, hi);
        float adjusted = gpu ? (MathF.Round(depth * 100f) + unchecked((int)(key >> 7) - (int)(original.Key >> 7))) / 100f : scalar;
        var result = new EffectOrderResult(adjusted, gpu ? key : Key(adjusted, x, 7), EffectOrderDecision.Adjusted);
        // Saturation can make the single key step ineffective. Never search farther outside the endpoint.
        foreach (ref readonly var strip in strips)
        {
            if (!Relevant(strip.Owner, firstOwner, multiple, bounds, strips)) continue;
            bool front = MathF.Round(depth * 100f) > MathF.Round(strip.Anchor * 100f);
            if (Passes(result, strip, gpu, camera) != front || gpu && front && Window(result.Key, camera) >= Window(Key(strip.Depth, strip.TileX, strip.Rank), camera))
                return original with { Decision = EffectOrderDecision.ClampBlocked };
        }
        foreach (ref readonly var strip in strips)
        {
            if (!Relevant(strip.Owner, firstOwner, multiple, bounds, strips)) continue;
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

    private static bool Relevant(int owner, int firstOwner, bool multiple, Rectangle bounds, ReadOnlySpan<EffectOrderPiece> strips)
    {
        if (!multiple) return owner == firstOwner;
        foreach (ref readonly var piece in strips)
            if (piece.Owner == owner && bounds.Intersects(piece.Bounds)) return true;
        return false;
    }
}
