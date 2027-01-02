using MUOC.Configuration;
using System;
using Uo.Pack;

namespace MUOC.Game.Managers
{
    /// <summary>
    /// seasonal_walking: a static blocks by the graphic the season shows, as in the EA client and ModernUO. In fall an o'hii
    /// tree is brambles one can walk through; in desolation a sapling is a gravestone that blocks. Off: by the map's graphic,
    /// for servers that do not know the season (UOAlive, ServUO).
    /// The swaps are the stock ones, not seasons.txt: the server does not know a player's own table. The EA client swaps no
    /// statics in winter, and desolation only west of x 6144; land and multis keep the map's graphic.
    /// Switch <c>seasonal_walking</c> (default on); developer builds: <c>MUOC_SEASONAL_WALKING=1|0</c> overrides it.
    /// </summary>
    internal static class SeasonalWalking
    {
        private const int DESOLATION_END_X = 6144;

        private static readonly ushort[] _spring = Load("spring"), _fall = Load("fall"), _desolation = Load("desolation");

        /// <summary>Tests: the switch (null: the setting).</summary>
        internal static bool? OverrideForTests;

#if MUOC_DEVTOOLS
        private static readonly string s_env = Environment.GetEnvironmentVariable("MUOC_SEASONAL_WALKING");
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
                if (s_env is "1" or "0")
                {
                    return s_env == "1";
                }
#endif
                return Settings.GlobalSettings != null && Settings.GlobalSettings.SeasonalWalking;
            }
        }

        /// <summary>The graphic that decides whether the static <paramref name="graphic"/> of the map blocks.</summary>
        internal static ushort Graphic(World world, ushort graphic, int x)
        {
            if (!On)
            {
                return graphic;
            }

            ushort[] swaps = world.Season switch
            {
                Season.Spring => _spring,
                // with the newer season art the o'hii tree stays a tree; no other fall row changes what blocks
                Season.Fall when !world.ClientFeatures.SeasonalGraphics => _fall,
                Season.Desolation when x < DESOLATION_END_X => _desolation,
                _ => null
            };

            return swaps != null && graphic < swaps.Length && swaps[graphic] != 0 ? swaps[graphic] : graphic;
        }

        private static ushort[] Load(string season)
        {
            var swaps = new ushort[0x4000];

            foreach (string line in SeasonDefaults.Mappings.Split('\n'))
            {
                if (SeasonManager.TryParseSeasonLine(line, out string name, out bool isStatic, out ushort from, out ushort to) &&
                    isStatic && name.Equals(season, StringComparison.OrdinalIgnoreCase))
                {
                    swaps[from] = to;
                }
            }

            return swaps;
        }
    }
}
