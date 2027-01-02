using Uo.Pack;

namespace Uo.Render;

/// <summary>Season graphics that depend on the place, not only on the graphic (<see cref="PackSet.LandRemap"/>,
/// <see cref="PackSet.StaticRemap"/>). Called on the bake workers.</summary>
public abstract class SeasonTiles
{
    /// <summary>Whether <see cref="Land"/> decides the land; false: <see cref="PackSet.LandRemap"/> does.</summary>
    public bool ChangesLand { get; protected init; }

    /// <summary>The land graphics of a block as drawn, by cell (y * 8 + x).</summary>
    public abstract void Land(int bx, int by, ReadOnlySpan<LandCell> block, Span<ushort> shown);

    /// <summary>The statics of this tile have <see cref="KeptRemap"/>'s graphics, not <see cref="PackSet.StaticRemap"/>'s.</summary>
    public abstract bool KeepsStatics(int x, int y);

    /// <summary>The graphics on those tiles (0x10000 entries), or null: the map's.</summary>
    public ushort[] KeptRemap { get; protected init; }

    /// <summary>Whether a static on those tiles is drawn, by original graphic (0x10000 entries), or null: all are.</summary>
    public bool[] KeptVisible { get; protected init; }
}
