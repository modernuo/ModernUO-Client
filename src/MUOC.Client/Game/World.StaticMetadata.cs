// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Map;

namespace MUOC.Game;

internal sealed partial class World
{
    internal bool UpdateSeasonGraphics(Season season, bool force = false)
    {
        if (!force && Season == season) return false;
        Season = season;
        if (Map == null) return true;

        foreach (Chunk chunk in Map.GetUsedChunks())
        {
            for (int x = 0; x < 8; x++)
            {
                for (int y = 0; y < 8; y++)
                {
                    // order does not matter (each object updates itself); the merged walk also reaches the index's objects
                    TileReader reader = default;

                    for (GameObject obj = chunk == null ? null : TileReader.Open(chunk, x << 3 | y, null, out reader); obj != null; obj = reader.Next())
                    {
                        obj.UpdateGraphicBySeason();
                    }
                }
            }

            // mobile_wall_order: the new graphics' heights and art
            chunk?.RebuildSeasonRenderCaches();
        }

        // the season's graphics change the tiledata flags the max-Z decision reads, without touching the tile lists
        Scenes.LightEmitters.InvalidateRows();
        Map.InvalidateDecision();

        return true;
    }
}
