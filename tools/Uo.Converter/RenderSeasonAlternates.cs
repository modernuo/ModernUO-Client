// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System.Runtime.InteropServices;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>
/// The newer season art ("New Legacy" client) for a server that sets character list flag 0x10000: the EA
/// client's (<see cref="SeasonSwaps"/>), with ClassicUO's foliage exceptions, by tr1age. Seed rows; --render-metadata seasons.json changes them.
/// </summary>
public static class RenderSeasonAlternates
{
    // Foliage that stays in winter: cedar needles, bare and with snow, and the canopy of the tall pines.
    private static readonly ushort[] Evergreens =
        [0x0CD7, 0x0CD9, 0xA604, 0xA605, 0x30A6, 0x30A7, 0x30A8, 0x30A9, 0x30AA, 0x30AB, 0x30AC, 0x30AD, 0x30AE];

    public static void AddTo(Dictionary<(GraphicKind, ushort, byte), SeasonVisualFacts> rows)
    {
        Add(0, SeasonSwaps.NewSpring);
        Add(2, SeasonSwaps.NewFall);
        Add(3, SeasonSwaps.NewWinter);
        foreach (ushort graphic in Evergreens)
        {
            ref var facts = ref Row(rows, graphic, 3);
            facts = facts with { Fields = facts.Fields | SeasonVisualFields.AlternateVisible, AlternateVisible = true };
        }

        void Add(byte season, (ushort Map, ushort Shown)[] swaps)
        {
            foreach (var (map, shown) in swaps)
            {
                ref var facts = ref Row(rows, map, season);
                // the stock row does
                if (facts.HasReplacement && facts.Replacement == shown) continue;
                facts = facts with { Fields = facts.Fields | SeasonVisualFields.AlternateReplacement, AlternateReplacement = shown };
            }
        }
    }

    private static ref SeasonVisualFacts Row(Dictionary<(GraphicKind, ushort, byte), SeasonVisualFacts> rows, ushort graphic, byte season) =>
        ref CollectionsMarshal.GetValueRefOrAddDefault(rows, (GraphicKind.Static, graphic, season), out _);
}
