using Uo.Pack;

namespace Uo.Render;

/// <summary>Season graphics that depend on the place, not only on the graphic (<see cref="PackSet.LandRemap"/>,
/// <see cref="PackSet.StaticRemap"/>). Called on the bake workers.</summary>
public abstract class SeasonTiles
{
    /// <summary>The land graphics of a block as drawn, by cell (y * 8 + x).</summary>
    public abstract void Land(int bx, int by, ReadOnlySpan<LandCell> block, Span<ushort> shown);

    /// <summary>The statics of this tile keep the map's graphics.</summary>
    public abstract bool KeepsStatics(int x, int y);

    /// <summary>Whether a static that keeps its graphic is drawn (0x10000 entries).</summary>
    public bool[] KeptVisible { get; protected init; }
}
