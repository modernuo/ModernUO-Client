using MUOC.Assets;
using MUOC.Game.Managers;
using System;
using Uo.Pack;
using Uo.Render;

namespace MUOC.Game.Scenes;

/// <summary>The newer season art in the GPU bake, where it depends on the place: snow, and the areas that stay as they
/// are. The same answers as the Legacy walk's objects get (<see cref="SeasonManager"/>).</summary>
internal sealed class SeasonBakeTiles : SeasonTiles
{
    private readonly SeasonArt _art;
    private readonly int _map;

    private SeasonBakeTiles(SeasonArt art, int map, StaticTiles[] data)
    {
        _art = art;
        _map = map;
        KeptVisible = new bool[0x10000];

        for (int g = 0; g < KeptVisible.Length; g++)
        {
            bool visible = g < data.Length && !(data[g].IsFoliage && !data[g].IsMultiMovable && art.Season >= Season.Winter);
            KeptVisible[g] = SeasonManager.IsVisible(GraphicKind.Static, (ushort)g, art, visible);
        }
    }

    /// <summary>Null when the graphic alone decides.</summary>
    internal static SeasonBakeTiles For(SeasonArt art, int map, StaticTiles[] data) =>
        SeasonManager.DependsOnPlace(art) ? new(art, map, data) : null;

    public override void Land(int bx, int by, ReadOnlySpan<LandCell> block, Span<ushort> shown)
    {
        for (int i = 0; i < shown.Length; i++)
        {
            shown[i] = (ushort)(SeasonManager.GetLandSeasonGraphic(_art, (ushort)(block[i].TileId & 0x3FFF), _map, bx * 8 + (i & 7), by * 8 + (i >> 3)) & 0x3FFF);
        }
    }

    public override bool KeepsStatics(int x, int y) => SeasonalWalking.IsUnchangedArea(x, y);
}
