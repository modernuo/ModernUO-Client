using MUOC.Configuration;
using MUOC.Game.GameObjects;
using MUOC.Utility;
using System;

namespace MUOC.Game.Managers
{
    /// <summary>
    /// seasonal_walking: what blocks, and the graphic a static is targeted with, are those the season shows, as in the EA
    /// client and ModernUO. In fall an o'hii tree is brambles one can walk through; in desolation a sapling is a gravestone
    /// that blocks. Off: those of the map, for servers that do not know the season (UOAlive, ServUO).
    /// The lists are the EA client's, not seasons.txt: the server does not know a player's own table. The EA client swaps
    /// nothing in winter without the newer art, and desolation only west of x 6144. Multis keep their graphic.
    /// Switch <c>seasonal_walking</c> (default on); developer builds: <c>MUOC_SEASONAL_WALKING=1|0</c> overrides it.
    /// </summary>
    internal static partial class SeasonalWalking
    {
        private const int DESOLATION_END_X = 6144;

        private static readonly ushort[] s_spring, s_fall, s_fallBefore701140, s_desolation, s_burnt, s_newSpring, s_newFall, s_newWinter;

        // not initializers: those of this file could run before the lists in the other one exist
        static SeasonalWalking()
        {
            s_spring = Lookup(_spring);
            s_fall = Lookup(_fall);
            s_fallBefore701140 = Lookup(_fall, _fallBefore701140);
            s_desolation = Lookup(_desolation);
            s_burnt = Lookup(_desolation, _burntTrees);
            s_newSpring = Lookup(_newSpring);
            s_newFall = Lookup(_newFall);
            s_newWinter = Lookup(_newWinter);
        }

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

        /// <summary>The graphic that the static <paramref name="graphic"/> of the map counts as.</summary>
        internal static ushort Graphic(World world, ushort graphic, int x, int y)
        {
            if (!On)
            {
                return graphic;
            }

            bool newArt = world.ClientFeatures.SeasonalGraphics;

            ushort[] swaps = world.Season switch
            {
                Season.Spring => newArt ? s_newSpring : s_spring,
                Season.Fall => newArt ? s_newFall : DropsFallLeaves ? s_fall : s_fallBefore701140,
                Season.Winter when newArt => s_newWinter,
                Season.Desolation when x < DESOLATION_END_X => s_desolation,
                Season.Burnt => s_burnt,
                _ => null
            };

            if (swaps == null || graphic >= swaps.Length || swaps[graphic] == 0)
            {
                return graphic;
            }

            return newArt && world.Season != Season.Burnt && IsUnchangedArea(x, y) ? graphic : swaps[graphic];
        }

        /// <summary>The graphic that decides whether a land tile blocks: snow with the newer art, else the map's.</summary>
        internal static ushort Graphic(Land land) =>
            On && land.World.Season == Season.Winter && land.World.ClientFeatures.SeasonalGraphics && !IsUnchangedArea(land.X, land.Y)
                ? SeasonalLand.Snow(land.World.Map.Index, land.X, land.Y, land.OriginalGraphic)
                : land.OriginalGraphic;

        /// <summary>From 7.0.114 on the EA client leaves eleven leaves and flowers as they are in fall.</summary>
        internal static bool DropsFallLeaves => (Client.Game?.UO?.Version ?? 0) >= ClientVersion.CV_7011400;

        internal static bool IsUnchangedArea(int x, int y)
        {
            foreach (var (x1, y1, x2, y2) in _unchangedAreas)
            {
                if (x >= x1 && x <= x2 && y >= y1 && y <= y2)
                {
                    return true;
                }
            }

            return false;
        }

        private static ushort[] Lookup(params (ushort Map, ushort Shown)[][] lists)
        {
            var swaps = new ushort[0x4000];

            foreach (var list in lists)
            {
                foreach (var (map, shown) in list)
                {
                    swaps[map] = shown;
                }
            }

            return swaps;
        }
    }
}
