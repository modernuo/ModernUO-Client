// SPDX-License-Identifier: BSD-2-Clause
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using Uo.Pack;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal static class StaticBakeInputs
{
    /// <summary>The statics "Hide vegetation" keeps out of the bake, by original graphic (the walk's rule for a static,
    /// on its season graphic).</summary>
    internal static bool[] HiddenPlants(Season season, StaticTiles[] data)
    {
        var hidden = new bool[65536];
        for (int original = 0; original < hidden.Length; original++)
        {
            ushort drawn = SeasonManager.GetSeasonGraphic(season, (ushort)original);
            hidden[original] = drawn < data.Length && !data[drawn].IsMultiMovable && StaticFilters.IsVegetation((ushort)original, drawn);
        }
        return hidden;
    }

    internal static StaticBakeFacts Build(Season season, StaticTiles[] data)
    {
        var facts = new StaticBakeFacts();
        for (int original = 0; original < facts.StaticVisible.Length; original++)
        {
            ushort drawn = SeasonManager.GetSeasonGraphic(season, (ushort)original);
            bool visible = drawn < data.Length && !(data[drawn].IsFoliage && !data[drawn].IsMultiMovable && season >= Season.Winter);
            facts.StaticVisible[original] = SeasonManager.IsVisible(GraphicKind.Static, (ushort)original, season, visible);
            bool cot = drawn < data.Length && StaticRenderFacts.CotAllowed((ushort)original, drawn,
                !StaticFilters.IsTree((ushort)original, drawn, out _) && !data[drawn].IsFoliage);
            facts.Cot[original] = cot ? (byte)2 : (byte)1;
            var semantic = StaticRenderFacts.For((ushort)original, drawn);
            if (semantic.Has(StaticVisualFields.RoofRole))
                facts.Roof[original] = semantic.RoofRole == StaticRoofRole.RoofComponent ? (byte)2 : (byte)1;
        }
        for (int original = 0; original < facts.LandVisible.Length; original++)
            facts.LandVisible[original] = SeasonManager.IsVisible(GraphicKind.Land, (ushort)original, season, true);
        return facts;
    }
}
