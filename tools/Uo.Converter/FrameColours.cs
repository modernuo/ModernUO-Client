namespace Uo.Converter;

/// <summary>
/// An Indexed8 page keeps index 0 for transparency, so a frame has room for 255 colours. MUL art has no such index: it
/// leaves transparent pixels out of its runs, and a frame may use all 256 palette entries as colours.
/// </summary>
public static class FrameColours
{
    public const int Max = AnimColours - 1;
    private const int AnimColours = Uo.Pack.AnimPaletteFile.Entries;

    /// <summary>Whether a frame drawn with this palette can use more than <see cref="Max"/> colours.</summary>
    public static bool CanExceed(ReadOnlySpan<ushort> palette, bool zeroIsTransparent)
    {
        var seen = new HashSet<int>();
        foreach (var v in palette)
            if (!(zeroIsTransparent && v == 0)) seen.Add(v & 0x7FFF);
        return seen.Count > Max;
    }

    /// <summary>
    /// Draws the rarer of the two closest colours as the other one until <see cref="Max"/> are left, and returns how many
    /// pixels changed. The choice depends on the pixels alone, so verify and --previous get the same frame again.
    /// </summary>
    public static int Fit(Span<uint> pixels)
    {
        var counts = new Dictionary<uint, int>();
        foreach (var p in pixels)
            if ((p >> 24) != 0) counts[p] = counts.GetValueOrDefault(p) + 1;
        int changed = 0;
        while (counts.Count > Max)
        {
            var colours = counts.Keys.Order().ToArray();
            (long Distance, int Pixels, uint From, uint To) best = (long.MaxValue, 0, 0, 0);
            for (int i = 0; i < colours.Length; i++)
                for (int j = i + 1; j < colours.Length; j++)
                {
                    var (from, to) = counts[colours[i]] < counts[colours[j]] ? (colours[i], colours[j]) : (colours[j], colours[i]);
                    var candidate = (Distance(from, to), counts[from], from, to);
                    if (candidate.CompareTo(best) < 0) best = candidate;
                }
            foreach (ref var p in pixels) if (p == best.From) p = best.To;
            counts.Remove(best.From);
            counts[best.To] += best.Pixels;
            changed += best.Pixels;
        }
        return changed;
    }

    private static long Distance(uint a, uint b)
    {
        long sum = 0;
        for (int shift = 0; shift < 24; shift += 8)
        {
            int d = (int)((a >> shift) & 0xFF) - (int)((b >> shift) & 0xFF);
            sum += d * d;
        }
        return sum;
    }
}
