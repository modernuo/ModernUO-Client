// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using MUOC.Game.Data;
using Uo.Pack;
using System;
using System.IO;
using System.Linq;
using MUOC.Utility;

namespace MUOC.Game.Managers
{
    internal static class SeasonManager
    {
        private static ushort[] _springLandTile;
        private static ushort[] _summerLandTile;
        private static ushort[] _fallLandTile;
        private static ushort[] _winterLandTile;
        private static ushort[] _desolationLandTile;

        private static ushort[] _springGraphic;
        private static ushort[] _summerGraphic;
        private static ushort[] _fallGraphic;
        private static ushort[] _winterGraphic;
        private static ushort[] _desolationGraphic;

        private static readonly string _seasonsFilePath = Path.Combine(CUOEnviroment.ExecutablePath, "Data", "Client");
        internal static readonly string _seasonsFile = Path.Combine(_seasonsFilePath, "seasons.txt");

        private static readonly ushort[][] _canonical = BuildCanonical();
        private static ushort[][] BuildCanonical()
        {
            var tables = new ushort[10][];
            for (int i = 0; i < tables.Length; i++) tables[i] = new ushort[i < 5 ? 0x4000 : 0x10000];
            return tables;
        }

        private static ushort Canonical(GraphicKind kind, Season season, ushort graphic)
        {
            if ((uint)season > 4 || kind == GraphicKind.Land && graphic >= 0x4000) return graphic;
            ushort to = _canonical[(kind == GraphicKind.Static ? 5 : 0) + (int)season][graphic];
            return to == 0 ? graphic : to;
        }
        public static ushort GetSeasonGraphic(SeasonArt art, ushort graphic) => Resolve(GraphicKind.Static, art, graphic, RenderFactResolver.Current);

        internal static ushort GetSeasonGraphic(SeasonArt art, ushort graphic, in RenderFactResolver resolver) =>
            Resolve(GraphicKind.Static, art, graphic, resolver);

        public static ushort GetLandSeasonGraphic(SeasonArt art, ushort graphic) => Resolve(GraphicKind.Land, art, graphic, RenderFactResolver.Current);

        /// <summary>The newer art leaves some areas alone, and its snow depends on the land around.</summary>
        internal static bool DependsOnPlace(SeasonArt art) => art.Alternate && art.Season != Season.Burnt;

        /// <summary>As <see cref="DependsOnPlace"/>, for statics: desolation has an edge, with or without the newer art.</summary>
        internal static bool StaticsDependOnPlace(SeasonArt art) => art.Season == Season.Desolation || DependsOnPlace(art);

        /// <summary>This tile's statics are not swapped (<see cref="GetKeptGraphic"/>).</summary>
        internal static bool KeepsMapStatics(SeasonArt art, int x, int y) => SeasonBlocking.KeepsMap(art.Season, art.Alternate, x, y);

        /// <summary>A static that is not swapped: as on the map, or with ClassicUO's look of winter.</summary>
        internal static ushort GetKeptGraphic(SeasonArt art, ushort graphic) =>
            art.Season == Season.Winter ? GetSeasonGraphic(art with { Alternate = false }, graphic) : graphic;

        /// <summary><see cref="GetSeasonGraphic(SeasonArt, ushort)"/> for a static of the map.</summary>
        internal static ushort GetSeasonGraphic(SeasonArt art, ushort graphic, int x, int y) =>
            KeepsMapStatics(art, x, y) ? GetKeptGraphic(art, graphic) : GetSeasonGraphic(art, graphic);

        /// <summary><see cref="GetLandSeasonGraphic(SeasonArt, ushort)"/> for a tile of a map.</summary>
        internal static ushort GetLandSeasonGraphic(SeasonArt art, ushort graphic, int map, int x, int y)
        {
            if (!DependsOnPlace(art) || IsPlayersRow(GraphicKind.Land, art.Season, graphic))
            {
                return GetLandSeasonGraphic(art, graphic);
            }

            if (art.Season == Season.Winter && !SeasonBlocking.IsUnchangedArea(x, y))
            {
                ushort snow = SeasonalLand.Snow(map, x, y, graphic);

                if (snow != graphic)
                {
                    return snow;
                }
            }

            return GetLandSeasonGraphic(art, graphic); // ClassicUO's snow, if the player wants it
        }

        private static ushort Resolve(GraphicKind kind, SeasonArt art, ushort graphic, in RenderFactResolver resolver)
        {
            if (art.Season == Season.Burnt)
            {
                if (BurntGraphic(kind, art.Alternate, graphic) is var burnt and not 0)
                {
                    return burnt;
                }

                art = art with { Season = Season.Desolation };
            }

            ushort stock = KeepsMapGraphic(kind, art, graphic) ? graphic : StaticRenderFacts.SeasonGraphic(
                resolver, kind, graphic, (byte)art.Season,
                StaticRenderFacts.HasSeasonFamily ? Canonical(kind, art.Season, graphic)
                    : kind == GraphicKind.Static ? LegacyGetSeasonGraphic(art.Season, graphic) : LegacyGetLandSeasonGraphic(art.Season, graphic));

            return WithAlternate(kind, art, graphic, stock);
        }

        /// <summary>The stock table has a graphic that is not used: the player does not want ClassicUO's winter, or the client
        /// is 7.0.114 or newer. A row the player changed stays.</summary>
        internal static bool KeepsMapGraphic(GraphicKind kind, SeasonArt art, ushort graphic) => art.Season switch
        {
            Season.Winter => art.MapWinter && !IsPlayersRow(kind, art.Season, graphic),
            Season.Fall => kind == GraphicKind.Static && SeasonBlocking.DropsFallLeaves &&
                SeasonBlocking.IsFallBefore701140(graphic) && !IsPlayersRow(kind, art.Season, graphic),
            _ => false
        };

        private static readonly ushort[] _burntLand = BuildBurntLand();

        private static ushort[] BuildBurntLand()
        {
            var table = new ushort[0x4000];

            foreach (string run in SeasonDefaults.BurntLand.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] field = run.Split(',');
                int first = int.Parse(field[0]), last = int.Parse(field[1]), to = int.Parse(field[2]);

                for (int id = first; id <= last; id++)
                {
                    table[id] = (ushort)(to + id - first);
                }
            }

            return table;
        }

        /// <summary>What season 5 has of its own, 0 for what it shares with desolation, or when the pack has no such tree.</summary>
        private static ushort BurntGraphic(GraphicKind kind, bool alternate, ushort graphic)
        {
            if (kind == GraphicKind.Land)
            {
                return alternate && graphic < _burntLand.Length ? _burntLand[graphic] : (ushort)0;
            }

            foreach (var (tree, burnt) in SeasonSwaps.BurntTrees)
            {
                if (tree == graphic)
                {
                    return SeasonBlocking.HasTileData(burnt) ? burnt : (ushort)0;
                }
            }

            return 0;
        }

        internal static bool IsVisible(GraphicKind kind, ushort original, SeasonArt art, bool fallback)
        {
            if (art.Season == Season.Burnt)
            {
                art = art with { Season = Season.Desolation };
            }

            bool stock = StaticRenderFacts.SeasonVisible(RenderFactResolver.Current, kind, original, (byte)art.Season, fallback);
            bool visible = art.Alternate && !IsPlayersRow(kind, art.Season, original) && AlternateFacts(kind, art.Season, original) is { HasAlternateVisible: true } facts
                ? facts.AlternateVisible : stock;
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.SeasonalGraphicsCheck.ObserveVisible(kind, art, original, stock, visible);
#endif
            return visible;
        }

        /// <summary>The alternate art decides what <paramref name="original"/> is drawn with.</summary>
        internal static bool UsesAlternate(GraphicKind kind, SeasonArt art, ushort original) => art.Alternate &&
            !IsPlayersRow(kind, art.Season, original) && AlternateFacts(kind, art.Season, original).HasAlternateReplacement;

        private static ushort WithAlternate(GraphicKind kind, SeasonArt art, ushort graphic, ushort stock)
        {
            ushort drawn = stock;
            bool players = art.Alternate && IsPlayersRow(kind, art.Season, graphic);

            if (players)
            {
                drawn = kind == GraphicKind.Static ? LegacyGetSeasonGraphic(art.Season, graphic) : LegacyGetLandSeasonGraphic(art.Season, graphic);
            }
            else if (art.Alternate && AlternateFacts(kind, art.Season, graphic) is { HasAlternateReplacement: true } facts)
            {
                drawn = facts.AlternateReplacement;
            }

#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.SeasonalGraphicsCheck.ObserveGraphic(kind, art, graphic, stock, drawn);
#endif
            return drawn;
        }

        // the pack's table itself, not RenderFactResolver: this does not depend on render_metadata
        private static SeasonVisualFacts AlternateFacts(GraphicKind kind, Season season, ushort graphic) =>
            Client.Game.UO.FileManager.Pack.RenderMetadata.ResolveSeason(kind, graphic, (byte)season);

        /// <summary>The player's seasons.txt says something else for this graphic than the stock file (another graphic, a row
        /// of its own, or none any more): it also wins against the alternate art.</summary>
        internal static bool IsPlayersRow(GraphicKind kind, Season season, ushort graphic)
        {
            ushort[] loose = (kind, season) switch
            {
                (GraphicKind.Static, Season.Spring) => _springGraphic,
                (GraphicKind.Static, Season.Summer) => _summerGraphic,
                (GraphicKind.Static, Season.Fall) => _fallGraphic,
                (GraphicKind.Static, Season.Winter) => _winterGraphic,
                (GraphicKind.Static, Season.Desolation) => _desolationGraphic,
                (GraphicKind.Land, Season.Spring) => _springLandTile,
                (GraphicKind.Land, Season.Summer) => _summerLandTile,
                (GraphicKind.Land, Season.Fall) => _fallLandTile,
                (GraphicKind.Land, Season.Winter) => _winterLandTile,
                (GraphicKind.Land, Season.Desolation) => _desolationLandTile,
                _ => null
            };

            return loose != null && graphic < loose.Length &&
                loose[graphic] != _canonical[(kind == GraphicKind.Static ? 5 : 0) + (int)season][graphic];
        }

        static SeasonManager()
        {
            LoadSeasonFile();
            using var writer = new StringWriter();
            WriteDefaults(writer);
            using var reader = new StringReader(writer.ToString());
            while (reader.ReadLine() is { } line)
            {
                if (TryParseSeasonLine(line, out string name, out bool isStatic, out ushort original, out ushort replacement))
                {
                    int season = name switch { "spring" => 0, "summer" => 1, "fall" => 2, "winter" => 3, "desolation" => 4, _ => -1 };
                    if (season >= 0) _canonical[(isStatic ? 5 : 0) + season][original] = replacement;
                }
            }
        }

        public static void LoadSeasonFile()
        {
            _springLandTile = new ushort[ArtLoader.MAX_LAND_DATA_INDEX_COUNT];
            _summerLandTile = new ushort[ArtLoader.MAX_LAND_DATA_INDEX_COUNT];
            _fallLandTile = new ushort[ArtLoader.MAX_LAND_DATA_INDEX_COUNT];
            _winterLandTile = new ushort[ArtLoader.MAX_LAND_DATA_INDEX_COUNT];
            _desolationLandTile = new ushort[ArtLoader.MAX_LAND_DATA_INDEX_COUNT];

            _springGraphic = new ushort[ArtLoader.MAX_STATIC_DATA_INDEX_COUNT];
            _summerGraphic = new ushort[ArtLoader.MAX_STATIC_DATA_INDEX_COUNT];
            _fallGraphic = new ushort[ArtLoader.MAX_STATIC_DATA_INDEX_COUNT];
            _winterGraphic = new ushort[ArtLoader.MAX_STATIC_DATA_INDEX_COUNT];
            _desolationGraphic = new ushort[ArtLoader.MAX_STATIC_DATA_INDEX_COUNT];

            if (!File.Exists(_seasonsFile))
            {
                CreateDefaultSeasonsFile(_seasonsFile);
            }

            using (StreamReader reader = new StreamReader(AtomicFile.OpenRead(_seasonsFile)))
            {
                while (!reader.EndOfStream)
                {
                    string line = reader.ReadLine();

                    if (!TryParseSeasonLine(line, out string season, out bool isStatic, out ushort orig, out ushort replace))
                    {
                        continue;
                    }

                    (orig, replace) = isStatic ? Update(season, orig, replace)
                        : season == "winter" && SeasonDefaults.ReplacedWinterLand.Contains((orig, replace)) ? (orig, (ushort)0)
                        : (orig, replace);

                    switch (season)
                    {
                        case "spring":

                            if (isStatic)
                            {
                                _springGraphic[orig] = replace;
                            }
                            else
                            {
                                _springLandTile[orig] = replace;
                            }

                            break;

                        case "summer":

                            if (isStatic)
                            {
                                _summerGraphic[orig] = replace;
                            }
                            else
                            {
                                _summerLandTile[orig] = replace;
                            }

                            break;

                        case "fall":

                            if (isStatic)
                            {
                                _fallGraphic[orig] = replace;
                            }
                            else
                            {
                                _fallLandTile[orig] = replace;
                            }

                            break;

                        case "winter":

                            if (isStatic)
                            {
                                _winterGraphic[orig] = replace;
                            }
                            else
                            {
                                _winterLandTile[orig] = replace;
                            }

                            break;

                        case "desolation":
                            if (isStatic)
                            {
                                _desolationGraphic[orig] = replace;
                            }
                            else
                            {
                                _desolationLandTile[orig] = replace;
                            }

                            break;
                    }
                }
            }
        }

        /// <summary>A row of an older stock file as the stock file has it now: not the player's choice.</summary>
        private static (ushort Original, ushort Replacement) Update(string season, ushort original, ushort replacement)
        {
            // the flower that the old file did not have takes the place of the one that it had instead
            if (season == "spring" && original == 0x0C4A && replacement == 0x0CB5)
            {
                return (0x0CB5, 0x0C4A);
            }

            foreach (var row in SeasonDefaults.Replaced)
            {
                if (row.Graphic == original && row.Replacement == replacement && season == (row.Season == 0 ? "spring" : "winter"))
                {
                    return (original, row.Now == original ? (ushort)0 : row.Now);
                }
            }

            return (original, replacement);
        }

        internal static ushort LegacyGetSeasonGraphic(Season season, ushort graphic)
        {
            switch (season)
            {
                case Season.Spring: return _springGraphic[graphic] == 0 ? graphic : _springGraphic[graphic];
                case Season.Summer: return _summerGraphic[graphic] == 0 ? graphic : _summerGraphic[graphic];
                case Season.Fall: return _fallGraphic[graphic] == 0 ? graphic : _fallGraphic[graphic];
                case Season.Winter: return _winterGraphic[graphic] == 0 ? graphic : _winterGraphic[graphic];
                case Season.Desolation: return _desolationGraphic[graphic] == 0 ? graphic : _desolationGraphic[graphic];
            }

            return graphic;
        }

        internal static ushort LegacyGetLandSeasonGraphic(Season season, ushort graphic)
        {
            switch (season)
            {
                case Season.Spring: return _springLandTile[graphic] == 0 ? graphic : _springLandTile[graphic];
                case Season.Summer: return _summerLandTile[graphic] == 0 ? graphic : _summerLandTile[graphic];
                case Season.Fall: return _fallLandTile[graphic] == 0 ? graphic : _fallLandTile[graphic];
                case Season.Winter: return _winterLandTile[graphic] == 0 ? graphic : _winterLandTile[graphic];
                case Season.Desolation: return _desolationLandTile[graphic] == 0 ? graphic : _desolationLandTile[graphic];
            }

            return graphic;
        }

        /// <summary>
        /// One seasons.txt line, "season,static|land,original,replacement" (decimal or 0x hex). Each field is trimmed first, so
        /// "spring, static, 0x0CA7, 0x0C84" reads as the default file's form (a space before a hex field read it as decimal,
        /// which threw in the static constructor). False for a blank, comment or malformed line.
        /// </summary>
        internal static bool TryParseSeasonLine(string line, out string season, out bool isStatic, out ushort orig, out ushort replace)
        {
            season = null;
            isStatic = false;
            orig = replace = 0;

            if (string.IsNullOrWhiteSpace(line))
            {
                return false;
            }

            line = line.Trim();

            if (line.StartsWith("#") || line.StartsWith("//"))
            {
                return false;
            }

            string[] seasonLine = line.Split(',', StringSplitOptions.TrimEntries);

            if (seasonLine.Length < 4 || !TryParseGraphic(seasonLine[2], out orig) || !TryParseGraphic(seasonLine[3], out replace))
            {
                return false;
            }

            season = seasonLine[0].ToLowerInvariant();
            isStatic = seasonLine[1].StartsWith("static", StringComparison.InvariantCultureIgnoreCase);

            return true;
        }

        private static bool TryParseGraphic(string s, out ushort value) =>
            s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? ushort.TryParse(s.AsSpan(2), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out value)
                : ushort.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value);

        #region CreateDefaultFile

        internal static void CreateDefaultSeasonsFile(string file)
        {
            if (File.Exists(file))
            {
                return;
            }

            // A fresh install has no Data/Client yet; the writer does not create it.
            Directory.CreateDirectory(Path.GetDirectoryName(file));

            using (StreamWriter writer = AtomicFile.CreateText(file, out var atomic))
            {
                WriteDefaults(writer);
                writer.Flush();
                atomic.Commit();
            }
        }

        private static void WriteDefaults(TextWriter writer)
        {
            foreach (ReadOnlySpan<char> line in SeasonDefaults.Mappings.AsSpan().EnumerateLines())
            {
                writer.WriteLine(line);
            }
        }

        #endregion
    }
}