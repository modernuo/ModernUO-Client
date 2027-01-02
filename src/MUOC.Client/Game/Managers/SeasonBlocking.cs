using MUOC.Configuration;
using MUOC.Game.GameObjects;
using MUOC.Utility;
using System;
using Uo.Pack;

namespace MUOC.Game.Managers
{
    /// <summary>
    /// season_blocking: what blocks, and the graphic a static is targeted with. "season" (default): those the season shows, as in
    /// the EA client and ModernUO: in fall an o'hii tree is brambles one can walk through; in desolation a sapling is a
    /// gravestone that blocks. "map": those of the map, for servers that do not know the season (UOAlive, ServUO).
    /// It never changes what is drawn (<see cref="SeasonManager"/>), and the looks there (seasons.txt, classicuo_winter, a pack
    /// without the newer art) never change this. Both take the swaps from <see cref="SeasonSwaps"/>. Houses and boats are not
    /// swapped. Developer builds: <c>MUOC_SEASON_BLOCKING=season|map</c> overrides the setting.
    /// </summary>
    internal static class SeasonBlocking
    {
        internal const string BY_MAP = "map", BY_SEASON = "season";

        private static readonly ushort[] s_spring, s_fall, s_fallBefore701140, s_desolation, s_burnt, s_newSpring, s_newFall, s_newWinter;

        static SeasonBlocking()
        {
            s_spring = Lookup(SeasonSwaps.Spring);
            s_fall = Lookup(SeasonSwaps.Fall);
            s_fallBefore701140 = Lookup(SeasonSwaps.Fall, SeasonSwaps.FallBefore701140);
            s_desolation = Lookup(SeasonSwaps.Desolation);
            s_burnt = Lookup(SeasonSwaps.Desolation, SeasonSwaps.BurntTrees);
            s_newSpring = Lookup(SeasonSwaps.NewSpring);
            s_newFall = Lookup(SeasonSwaps.NewFall);
            s_newWinter = Lookup(SeasonSwaps.NewWinter);
        }

        /// <summary>Tests: by the season (null: the setting).</summary>
        internal static bool? OverrideForTests;

#if MUOC_DEVTOOLS
        private static readonly string s_env = Environment.GetEnvironmentVariable("MUOC_SEASON_BLOCKING");
#endif

        public static bool BySeason
        {
            get
            {
                if (OverrideForTests.HasValue)
                {
                    return OverrideForTests.Value;
                }

#if MUOC_DEVTOOLS
                if (s_env is BY_SEASON or BY_MAP)
                {
                    return s_env == BY_SEASON;
                }
#endif
                return !string.Equals(Settings.GlobalSettings?.SeasonBlocking, BY_MAP, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>The graphic that the static <paramref name="graphic"/> of the map counts as.</summary>
        internal static ushort Graphic(World world, ushort graphic, int x, int y)
        {
            if (!BySeason)
            {
                return graphic;
            }

            bool newArt = world.ClientFeatures.SeasonalGraphics;

            ushort[] swaps = world.Season switch
            {
                Season.Spring => newArt ? s_newSpring : s_spring,
                Season.Fall => newArt ? s_newFall : DropsFallLeaves ? s_fall : s_fallBefore701140,
                Season.Winter when newArt => s_newWinter,
                Season.Desolation => s_desolation,
                Season.Burnt => s_burnt,
                _ => null
            };

            if (swaps == null || graphic >= swaps.Length || swaps[graphic] == 0)
            {
                return graphic;
            }

            return KeepsMap(world.Season, newArt, x, y) ? graphic : swaps[graphic];
        }

        /// <summary>The graphic that decides whether the static <paramref name="graphic"/> of the map blocks. The map's own when
        /// the pack is of a client from before the season's: a blank entry would let the player through what the server
        /// blocks. The map's blocks like it in all but a few snowy palms.</summary>
        internal static ushort CollisionGraphic(World world, ushort graphic, int x, int y)
        {
            ushort shown = Graphic(world, graphic, x, y);

            return shown == graphic || HasTileData(shown) ? shown : graphic;
        }

        /// <summary>A graphic that the client of the pack does not have yet has no name.</summary>
        internal static bool HasTileData(ushort graphic)
        {
            var data = Client.Game?.UO?.FileManager?.TileData?.StaticData;

            return data == null || graphic < data.Length && !string.IsNullOrEmpty(data[graphic].Name);
        }

        /// <summary>The graphic that decides whether a land tile blocks: snow with the newer art, else the map's.</summary>
        internal static ushort Graphic(Land land) =>
            BySeason && land.World.Season == Season.Winter && land.World.ClientFeatures.SeasonalGraphics && !IsUnchangedArea(land.X, land.Y)
                ? SeasonalLand.Snow(land.World.Map.Index, land.X, land.Y, land.OriginalGraphic)
                : land.OriginalGraphic;

        internal static bool IsFallBefore701140(ushort graphic) =>
            s_fallBefore701140[graphic & 0x3FFF] != 0 && graphic < 0x4000 && s_fall[graphic] == 0;

        /// <summary>From 7.0.114 on the EA client leaves eleven leaves and flowers as they are in fall.</summary>
        internal static bool DropsFallLeaves => (Client.Game?.UO?.Version ?? 0) >= ClientVersion.CV_7011400;

        /// <summary>The season changes no static of this tile. Drawing asks the same.</summary>
        internal static bool KeepsMap(Season season, bool newArt, int x, int y) =>
            season == Season.Desolation && x >= SeasonSwaps.DesolationEndX ||
            newArt && season != Season.Burnt && IsUnchangedArea(x, y);

        internal static bool IsUnchangedArea(int x, int y)
        {
            foreach (var (x1, y1, x2, y2) in SeasonSwaps.UnchangedAreas)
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
