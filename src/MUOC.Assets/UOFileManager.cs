// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.IO;
using MUOC.Utility;
using MUOC.Utility.Logging;
using MUOC.Utility.Platforms;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Uo.Pack;

namespace MUOC.Assets
{
    public sealed class UOFileManager : IDisposable
    {
        private readonly UOFilesOverrideMap _overrideMap;
        private readonly bool _packHasLoose;

        public UOFileManager(ClientVersion clientVersion, string uoPath, PackAssets pack) : this(clientVersion, uoPath, new UOFilesOverrideMap(), pack)
        {
        }

        public UOFileManager(ClientVersion clientVersion, string uoPath, UOFilesOverrideMap overrideMap, PackAssets pack, bool looseFiles = true)
        {
            Version = clientVersion;
            BasePath = uoPath;
            Pack = pack;
            LooseFiles = looseFiles;

            _overrideMap = overrideMap;
            _packHasLoose = pack != null && Directory.Exists(pack.PathOf(MiscConst.LooseDir));

            Animations = new AnimationsLoader(this);
            AnimData = new AnimDataLoader(this);
            Arts = new ArtLoader(this);
            Maps = new MapLoader(this);
            Clilocs = new ClilocLoader(this);
            Gumps = new GumpsLoader(this);
            Fonts = new FontsLoader(this);
            Hues = new HuesLoader(this);
            TileData = new TileDataLoader(this);
            Multis = new MultiLoader(this);
            Skills = new SkillsLoader(this);
            Texmaps = new TexmapsLoader(this);
            Speeches = new SpeechesLoader(this);
            Lights = new LightsLoader(this);
            Sounds = new SoundsLoader(this);
            MultiMaps = new MultiMapLoader(this);
            Professions = new ProfessionLoader(this);
            TileArt = new TileArtLoader(this);
            StringDictionary = new StringDictionaryLoader(this);
        }

        public ClientVersion Version { get; }
        public string BasePath { get; }
        public PackAssets Pack { get; }

        /// <summary>
        /// loose_files (settings.json). False: files_override, the UO folder and the client's folder are not read, only the
        /// pack's own loose/.
        /// </summary>
        public bool LooseFiles { get; }

        /// <summary>The client's own folder, for the line that names ignored files; null when there is none.</summary>
        public string ClientFolder { get; set; }

        public AnimationsLoader Animations { get; }
        public AnimDataLoader AnimData { get; }
        public ArtLoader Arts { get; }
        public MapLoader Maps { get; }
        public ClilocLoader Clilocs { get; }
        public GumpsLoader Gumps { get; }
        public FontsLoader Fonts { get; }
        public HuesLoader Hues { get; }
        public TileDataLoader TileData { get; }
        public MultiLoader Multis { get; }
        public SkillsLoader Skills { get; }
        public TexmapsLoader Texmaps { get; }
        public SpeechesLoader Speeches { get; }
        public LightsLoader Lights { get; }
        public SoundsLoader Sounds { get; }
        public MultiMapLoader MultiMaps { get; }
        public ProfessionLoader Professions { get; }
        public TileArtLoader TileArt { get; }
        public StringDictionaryLoader StringDictionary { get; }



        // The text and def files the loaders and the client take through GetLooseFilePath; named in the line below.
        private static readonly string[] s_looseTables =
        {
            "Prof.txt", "citytext.enu", "stitchin.def", "Anim1.def", "Anim2.def", "walls.txt", "floors.txt", "doors.txt",
            "misc.txt", "stairs.txt", "teleprts.txt", "roof.txt", "suppinfo.txt"
        };

        /// <summary>
        /// With loose_files off, the line that names what is there and would have been read with it on; null with it on.
        /// Names only: no file is opened.
        /// </summary>
        public string IgnoredLooseFiles()
        {
            if (LooseFiles)
            {
                return null;
            }

            var ignored = new List<string>();

            if (File.Exists(_overrideMap.OverrideFile))
            {
                ignored.Add($"files_override ({Path.GetFileName(_overrideMap.OverrideFile)})");
            }

            try
            {
                var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (Directory.Exists(BasePath))
                {
                    foreach (string path in Directory.EnumerateFiles(BasePath))
                    {
                        present.Add(Path.GetFileName(path));
                    }
                }

                if (present.Contains(ClilocOverrides.FileName))
                {
                    ignored.Add(ClilocOverrides.FileName);
                }

                // the pack's copy wins over the folder's with loose_files on too
                if (!_packHasLoose)
                {
                    ignored.AddRange(s_looseTables.Where(present.Contains));
                }

                string sounds = Path.Combine(BasePath, "Sounds");
                // the ids SoundsLoader.LoadOurs would take, each once
                int count = Directory.Exists(sounds)
                    ? Directory.EnumerateFiles(sounds, "*.wav")
                        .Select(p => int.TryParse(Path.GetFileNameWithoutExtension(p), out int id) ? id : -1)
                        .Where(SoundsLoader.IsSoundId)
                        .Distinct()
                        .Count()
                    : 0;

                if (count > 0)
                {
                    ignored.Add($"{count} sound(s) in Sounds");
                }

                if (ClientFolder != null)
                {
                    int mapFiles = WorldMapFiles.Markers(ClientFolder, true).Length + WorldMapFiles.Zones(ClientFolder, true).Length +
                        WorldMapFiles.CursorIcons(ClientFolder, true).Length + WorldMapFiles.ImageIcons(ClientFolder, true).Length;

                    if (mapFiles > 0)
                    {
                        ignored.Add($"{mapFiles} world map file(s) in Data/Client");
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ignored.Add($"(the folder cannot be listed: {e.Message})");
            }

            return "loose_files is off: " + (ignored.Count == 0 ? "no loose file to ignore" : "ignored " + string.Join(", ", ignored));
        }

        public void Dispose()
        {
            Animations.Dispose();
            AnimData.Dispose();
            Arts.Dispose();
            Maps.Dispose();
            Clilocs.Dispose();
            Gumps.Dispose();
            Fonts.Dispose();
            Hues.Dispose();
            TileData.Dispose();
            Multis.Dispose();
            Skills.Dispose();
            Texmaps.Dispose();
            Speeches.Dispose();
            Lights.Dispose();
            Sounds.Dispose();
            MultiMaps.Dispose();
            Pack.Dispose();
            Professions.Dispose();
            TileArt.Dispose();
            StringDictionary.Dispose();
        }

        /// <summary>
        /// The path of a pack file the client can't run without: a pack converted before that file existed is refused
        /// (there is no MUL/UOP fallback), so it must be converted again.
        /// </summary>
        public string RequirePackFile(string relative)
        {
            string path = Pack?.PathOf(relative);

            if (path == null || !File.Exists(path))
            {
                throw MissingPackFile(relative, path);
            }

            return path;
        }

        public static FileNotFoundException MissingPackFile(string relative, string path) =>
            new FileNotFoundException($"Incomplete asset pack: '{relative}' is missing (convert the client again with Uo.Converter).", path);

        /// <summary>Tests: run the alternative-casing lookup on any OS (default: off on Windows).</summary>
        internal bool CaseInsensitiveFallback = !PlatformHelper.IsWindows;

        public string GetUOFilePath(string file)
        {
            if (!LooseFiles)
            {
                // nothing outside the pack
                return Pack.PathOf(MiscConst.LoosePath(file));
            }

            if (!_overrideMap.TryGetValue(file.ToLowerInvariant(), out string uoFilePath))
            {
                uoFilePath = Path.Combine(BasePath, file);
            }

            //If the file with the given name doesn't exist, check for it with alternative casing if not on windows
            if (CaseInsensitiveFallback && !File.Exists(uoFilePath))
            {
                try
                {
                    // absolute, so the comparison below sees the same form as the directory entries (a relative base such as ./UO never matched)
                    string full = Path.GetFullPath(uoFilePath);
                    var dir = Path.GetDirectoryName(full) ?? Path.GetFullPath(BasePath);

                    if (Directory.Exists(dir))
                    {
                        var matches = 0;
                        string found = null;

                        foreach (var f in Directory.GetFiles(dir))
                        {
                            if (string.Equals(f, full, StringComparison.OrdinalIgnoreCase))
                            {
                                matches++;
                                found = f;
                            }
                        }

                        if (found != null)
                        {
                            uoFilePath = found;
                        }

                        if (matches > 1)
                        {
                            Log.Warn($"Multiple files with ambiguous case found for {file}, using {Path.GetFileName(uoFilePath)}. Check your data directory for duplicate files.");
                        }
                    }
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException || e is UnauthorizedAccessException)
                {
                    // an empty or invalid path (a bad files_override target): no alternative casing to find; the caller sees a file that does not exist
                    Log.Trace($"No case-insensitive lookup for '{file}' ({e.Message})");
                }
            }

            return uoFilePath;
        }

        /// <summary>
        /// A text or def file shards edit by hand (Prof.txt, citytext.enu, stitchin.def, Anim1.def, the house
        /// customization tables): a files_override entry wins, else the pack's verbatim copy in loose/ (absent when the
        /// install had none). A pack converted before loose/ existed has no such folder; the file then comes from the
        /// loose-file folder as before.
        /// </summary>
        public string GetLooseFilePath(string file)
        {
            if (LooseFiles && (!_packHasLoose || _overrideMap.ContainsKey(file.ToLowerInvariant())))
            {
                return GetUOFilePath(file);
            }

            return Pack.PathOf(MiscConst.LoosePath(file));
        }

        public void Load(string lang)
        {
            if (IgnoredLooseFiles() is { } ignored)
            {
                Log.Trace(ignored);
            }

            Stopwatch stopwatch = Stopwatch.StartNew();
            long alloc0 = GC.GetTotalAllocatedBytes(true);
            var timings = new System.Text.StringBuilder();

            void Timed(string name, Action load)
            {
                long t = Stopwatch.GetTimestamp();
                long a = GC.GetAllocatedBytesForCurrentThread();
                load();
                timings.Append($" {name} {Stopwatch.GetElapsedTime(t).TotalMilliseconds:0.0}ms/{(GC.GetAllocatedBytesForCurrentThread() - a) / 1024}KB");
            }

            Timed("anims", Animations.Load);
            Timed("animdata", AnimData.Load);
            Timed("art", Arts.Load);
            Timed("maps", Maps.Load);
            Timed("cliloc", () => Clilocs.Load(lang));
            Timed("gumps", Gumps.Load);
            Timed("fonts", Fonts.Load);
            Timed("hues", Hues.Load);
            Timed("tiledata", TileData.Load);
            Timed("multis", Multis.Load);
            Timed("skills", Skills.Load);
            Timed("professions", Professions.Load);
            Timed("texmaps", Texmaps.Load);
            Timed("speech", Speeches.Load);
            Timed("lights", Lights.Load);
            Timed("sounds", Sounds.Load);
            Timed("multimaps", MultiMaps.Load);
            Timed("tileart", TileArt.Load);
            Timed("stringdict", StringDictionary.Load);

            Log.Trace($"Files loaded in: {stopwatch.ElapsedMilliseconds} ms!");
            double ms = stopwatch.Elapsed.TotalMilliseconds;
            long allocated = GC.GetTotalAllocatedBytes(true) - alloc0;
            // MUOC_LOAD_MEM=1: a full collection first, so the heap size is what the loaders keep (measurements only)
            long heap = GC.GetTotalMemory(Environment.GetEnvironmentVariable("MUOC_LOAD_MEM") == "1");
            Log.Trace($"[load] {ms:0.0} ms, {allocated / 1024} KB allocated, GC heap {heap / 1024} KB after:{timings}");
            stopwatch.Stop();
        }
    }
}
