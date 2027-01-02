namespace Uo.Pack.WorldMap;

/// <summary>What <see cref="MapCellComposer"/> reads beside the map. <paramref name="Radar"/> is the radar colour table
/// (land by tile id, statics at 0x4000 + graphic), <paramref name="StaticHue"/> the colour of a hued static, and the flag
/// arrays hold <see cref="TilePackFlags"/> values by land tile id and by static graphic.</summary>
public readonly record struct MapPalette(ushort[] Radar, Func<ushort, ushort> StaticHue, ushort[] LandFlags, ushort[] StaticFlags);

/// <summary>The statics as a season shows them. Any thread.</summary>
public interface IMapLook
{
    /// <summary>The graphic that the map's static at a cell of the facet shows, or <see cref="MapCellComposer.HiddenStatic"/>.</summary>
    ushort Static(ushort graphic, int x, int y);
}

/// <summary>The world map's cell rules: one colour and height per map cell, and the slope shade.</summary>
public static class MapCellComposer
{
    private const int BlockSize = 8;
    private const int StaticRadar = 0x4000;

    public const ushort HiddenStatic = 0xFFFF;

    private static ReadOnlySpan<byte> Channel =>
    [
        0x00, 0x08, 0x10, 0x18, 0x20, 0x29, 0x31, 0x39, 0x41, 0x4A, 0x52, 0x5A, 0x62, 0x6A, 0x73, 0x7B,
        0x83, 0x8B, 0x94, 0x9C, 0xA4, 0xAC, 0xB4, 0xBD, 0xC5, 0xCD, 0xD5, 0xDE, 0xE6, 0xEE, 0xF6, 0xFF
    ];

    /// <summary>Composes one 8 x 8 block: cell (x, y) goes to index y * <paramref name="stride"/> + x of each output.
    /// A colour is the 16-bit colour with bit 15 set, so it is never 0. The highest drawn static at or above the land wins
    /// (the later one on a tie). Land that is never drawn hides no static; with none, its radar colour stays.</summary>
    /// <param name="shownLand">The land tiles whose colours show, when they are not the map's. Whether land is drawn is asked
    /// of the map's: heights do not depend on the season's land.</param>
    /// <param name="look">With the block's first cell (<paramref name="left"/>, <paramref name="top"/>): what its statics show.</param>
    public static void ComposeBlock(ReadOnlySpan<LandCell> land, ReadOnlySpan<StaticCell> statics, in MapPalette palette,
        bool gargoyle, Span<ushort> colors, Span<sbyte> heights, int stride, Span<bool> staticWon,
        ReadOnlySpan<ushort> shownLand = default, IMapLook? look = null, int left = 0, int top = 0)
    {
        for (int y = 0; y < BlockSize; y++)
        {
            for (int x = 0; x < BlockSize; x++)
            {
                LandCell cell = land[y * BlockSize + x];
                int at = y * stride + x;
                colors[at] = Radar(palette.Radar, shownLand.IsEmpty ? cell.TileId : shownLand[y * BlockSize + x]);
                heights[at] = cell.Z;
                staticWon[at] = false;
            }
        }

        foreach (ref readonly StaticCell s in statics)
        {
            if (s.X >= BlockSize || s.Y >= BlockSize)
            {
                continue;
            }

            ushort graphic = look == null ? s.Graphic : look.Static(s.Graphic, left + s.X, top + s.Y);

            if (look != null && graphic == HiddenStatic || graphic >= palette.StaticFlags.Length
                || !TileDraw.Static((TilePackFlags)palette.StaticFlags[graphic], gargoyle))
            {
                continue;
            }

            int at = s.Y * stride + s.X;

            if (s.Z < heights[at])
            {
                // below the land or an earlier static; only hidden land lets it through
                ushort id = land[s.Y * BlockSize + s.X].TileId;

                if (staticWon[at] || id >= palette.LandFlags.Length || TileDraw.Land((TilePackFlags)palette.LandFlags[id]))
                {
                    continue;
                }
            }

            colors[at] = s.Hue != 0 ? (ushort)(0x8000 | palette.StaticHue(s.Hue)) : Radar(palette.Radar, StaticRadar + graphic);
            heights[at] = s.Z;
            staticWon[at] = true;
        }
    }

    /// <summary>The RGBA8 pixel (R in the low byte) of a composed colour, darker when the cell is lower than its
    /// south-west neighbour (x - 1, y + 1) and lighter when it is higher.</summary>
    public static uint Shade(ushort color, sbyte z, sbyte southWestZ)
    {
        uint r = Channel[(color >> 10) & 0x1F];
        uint g = Channel[(color >> 5) & 0x1F];
        uint b = Channel[color & 0x1F];

        if (z != southWestZ)
        {
            float factor = z < southWestZ ? 80f / 100f : 100f / 80f;
            r = (uint)Math.Min(255f, r * factor);
            g = (uint)Math.Min(255f, g * factor);
            b = (uint)Math.Min(255f, b * factor);
        }

        return 0xFF00_0000u | (b << 16) | (g << 8) | r;
    }

    private static ushort Radar(ushort[] radar, int index) =>
        (ushort)(0x8000 | ((uint)index < (uint)radar.Length ? radar[index] : 0));
}
