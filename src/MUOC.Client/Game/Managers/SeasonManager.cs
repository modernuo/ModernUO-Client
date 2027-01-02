// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using MUOC.Game.Data;
using Uo.Pack;
using System;
using System.IO;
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
        private static readonly string _seasonsFile = Path.Combine(_seasonsFilePath, "seasons.txt");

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
        public static ushort GetSeasonGraphic(Season season, ushort graphic) => StaticRenderFacts.SeasonGraphic(
            RenderFactResolver.Current, GraphicKind.Static, graphic, (byte)season,
            StaticRenderFacts.HasSeasonFamily ? Canonical(GraphicKind.Static, season, graphic) : LegacyGetSeasonGraphic(season, graphic));
        public static ushort GetLandSeasonGraphic(Season season, ushort graphic) => StaticRenderFacts.SeasonGraphic(
            RenderFactResolver.Current, GraphicKind.Land, graphic, (byte)season,
            StaticRenderFacts.HasSeasonFamily ? Canonical(GraphicKind.Land, season, graphic) : LegacyGetLandSeasonGraphic(season, graphic));
        internal static bool IsVisible(GraphicKind kind, ushort original, Season season, bool fallback) =>
            StaticRenderFacts.SeasonVisible(RenderFactResolver.Current, kind, original, (byte)season, fallback);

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