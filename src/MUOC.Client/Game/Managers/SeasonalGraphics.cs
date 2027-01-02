using MUOC.Configuration;
using MUOC.Game.Data;
using System;

namespace MUOC.Game.Managers
{
    /// <summary>What decides a season graphic: the season, and whether the alternate art of the pack's season table is used
    /// (<see cref="SeasonalGraphics"/>). <paramref name="MapWinter"/>: winter as the EA client has it without that art, with
    /// the map's own graphics (classicuo_winter off). The world's is <see cref="World.SeasonArt"/>.</summary>
    internal readonly record struct SeasonArt(Season Season, bool Alternate = false, bool MapWinter = false)
    {
        /// <summary>All of it in 4 bits, for cache keys.</summary>
        public byte Key => (byte)(MapWinter ? 6 : (byte)Season | (Alternate ? 8 : 0));

        internal static SeasonArt For(Season season, bool alternate) =>
            new(season, alternate, season == Season.Winter && !alternate && Settings.GlobalSettings is { ClassicUOWinter: false });
    }

    /// <summary>
    /// seasonal_graphics: a server that sets character list flag 0x10000 (CLF_SEASONAL_GRAPHICS) gets the newer season art of
    /// the "New Legacy" client. Which graphics those are is data: the alternate fields of the pack's season table
    /// (render/seasons.bin, schema 2), which the converter fills with what the install can show. What blocks is
    /// <see cref="SeasonalWalking"/>'s; with that off, art that would show it wrong is not used.
    /// Switch <c>seasonal_graphics</c> (default on). Developer builds: <c>MUOC_SEASONAL_GRAPHICS=1|0</c> overrides it,
    /// <c>MUOC_SEASONAL_GRAPHICS=force</c> also acts as if the server had set the flag, and
    /// <c>MUOC_SEASONAL_GRAPHICS_CHECK=1</c> compares every answer with the old path and the table's rows.
    /// </summary>
    internal static class SeasonalGraphics
    {
        /// <summary>Tests: the switch (null: the setting).</summary>
        internal static bool? OverrideForTests;

#if MUOC_DEVTOOLS
        private static readonly string s_env = Environment.GetEnvironmentVariable("MUOC_SEASONAL_GRAPHICS");
#endif

        public static bool On
        {
            get
            {
                if (OverrideForTests.HasValue)
                {
                    return OverrideForTests.Value;
                }

#if MUOC_DEVTOOLS
                if (s_env is "1" or "0" or "force")
                {
                    return s_env != "0";
                }
#endif
                return Settings.GlobalSettings != null && Settings.GlobalSettings.SeasonalGraphics;
            }
        }

        /// <summary>The server asks for the alternate art.</summary>
        private static bool Asked(ClientFeatures features) =>
#if MUOC_DEVTOOLS
            s_env == "force" && !OverrideForTests.HasValue ||
#endif
            features.SeasonalGraphics;

        private static bool PackHasArt => Client.Game?.UO?.FileManager?.Pack?.RenderMetadata.Seasons.HasAlternates ?? false;

        internal static bool Active(ClientFeatures features) => On && Asked(features) && PackHasArt;

        /// <summary>For the log at login: what becomes of the server's request, null without one.</summary>
        internal static string Describe(ClientFeatures features) => !Asked(features) ? null
            : !On ? "the server asks for the newer season art; seasonal_graphics is off"
            : PackHasArt ? "the server asks for the newer season art: on"
            : "the server asks for the newer season art; this pack has none (convert it again)";
    }
}
