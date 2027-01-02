using MUOC.Assets;
using MUOC.Game.Managers;
using System;
using Uo.Pack;
using Uo.Render;

namespace MUOC.Game.Scenes;

/// <summary>The newer season art in the GPU bake, where it depends on the place: snow, and the areas that stay as they
/// are; and the edge of desolation. The same answers as the Legacy walk's objects get (<see cref="SeasonManager"/>).</summary>
internal sealed class SeasonBakeTiles : SeasonTiles
{
    private readonly SeasonArt _art;
    private readonly int _map;

    private SeasonBakeTiles(SeasonArt art, int map, StaticTiles[] data)
    {
        _art = art;
        _map = map;
        ChangesLand = SeasonManager.DependsOnPlace(art);

        if (art.Season == Season.Winter && !art.MapWinter)
        {
            KeptRemap = new ushort[0x10000];

            for (int g = 0; g < KeptRemap.Length; g++)
            {
                KeptRemap[g] = SeasonManager.GetKeptGraphic(art, (ushort)g);
            }
        }

        // as for the other statics (PackSet.StaticFacts): without facts the walk hides them, not the bake
        if (!art.Alternate && !Data.StaticRenderFacts.HasStaticFamily && !Data.StaticRenderFacts.HasSeasonFamily)
        {
            return;
        }

        KeptVisible = new bool[0x10000];

        for (int g = 0; g < KeptVisible.Length; g++)
        {
            int shown = KeptRemap?[g] ?? g;
            bool visible = shown < data.Length && !(data[shown].IsFoliage && !data[shown].IsMultiMovable && art.Season >= Season.Winter);
            KeptVisible[g] = SeasonManager.IsVisible(GraphicKind.Static, (ushort)g, art, visible);
        }
    }

    /// <summary>Null when the graphic alone decides.</summary>
    internal static SeasonBakeTiles For(SeasonArt art, int map, StaticTiles[] data) =>
        SeasonManager.StaticsDependOnPlace(art) ? new(art, map, data) : null;

    public override void Land(int bx, int by, ReadOnlySpan<LandCell> block, Span<ushort> shown)
    {
        for (int i = 0; i < shown.Length; i++)
        {
            shown[i] = (ushort)(SeasonManager.GetLandSeasonGraphic(_art, (ushort)(block[i].TileId & 0x3FFF), _map, bx * 8 + (i & 7), by * 8 + (i >> 3)) & 0x3FFF);
        }
    }

    public override bool KeepsStatics(int x, int y) => SeasonManager.KeepsMapStatics(_art, x, y);
}
