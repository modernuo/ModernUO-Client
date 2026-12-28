// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Graphics.Fna;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Graphics;
using ClassicUO.IO;
using ClassicUO.Resources;
using ClassicUO.Utility;
using ClassicUO.Utility.Logging;
using SDL3;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ClassicUO
{
    sealed class UltimaOnline
    {
        public Renderer.Animations.Animations Animations { get; private set; }
        public Renderer.Arts.Art Arts { get; private set; }
        public Renderer.Gumps.Gump Gumps { get; private set; }
        public Renderer.Texmaps.Texmap Texmaps { get; private set; }
        public Renderer.Lights.Light Lights { get; private set; }
        public Renderer.MultiMaps.MultiMap MultiMaps { get; private set; }
        public Renderer.Sounds.Sound Sounds { get; private set; }
        public Renderer.FontGlyphAtlas FontGlyphAtlas { get; private set; }
        public World World { get; private set; }
        public GameCursor GameCursor { get; private set; }

        public ClientVersion Version { get; private set; }

        /// <summary>
        /// The version text the client runs as and sends to the server: settings clientversion (sanitized) when valid,
        /// else the pack manifest's. Not written back to settings.json, so a different pack changes it.
        /// </summary>
        public string VersionText { get; private set; }
        public ClientFlags Protocol { get; set; }
        public string ClientPath { get; private set; }
        public UOFileManager FileManager { get; private set; }
#if CUO_DEVTOOLS
        public FontLayoutCheck FontLayoutCheck { get; } = new FontLayoutCheck();
        public Game.UI.Gumps.GumpResendCheck GumpResendCheck { get; } = new Game.UI.Gumps.GumpResendCheck();
#endif


        public UltimaOnline()
        {

        }

#if CUO_DEVTOOLS
        internal (World World, GameCursor Cursor) SwapReplayContext(World world, GameCursor cursor)
        {
            var previous = (World, GameCursor);
            World = world;
            GameCursor = cursor;
            return previous;
        }
#endif

        /// <summary>Test seam (see Client.UseForTests): the fields Load sets that packet handlers read, without loading anything.</summary>
        internal void SetForTests(ClientVersion version, string versionText, UOFileManager fileManager, GameCursor cursor)
        {
            Version = version;
            VersionText = versionText;
            FileManager = fileManager;
            GameCursor = cursor;
        }

        /// <summary>
        /// Test seam: the renderer's asset front ends on the real loaders of <see cref="FileManager"/>, without a graphics device.
        /// An asset the loaders have no pixels for is missing (no texture), as in a pack without it; one with pixels would need a device,
        /// so the test passes the gump and art front ends it built and makes the sprites it needs resident (SetResidentForTests on each).
        /// </summary>
        internal void SetRendererForTests(Renderer.Gumps.Gump gumps, Renderer.Arts.Art arts = null)
        {
            Arts = arts ?? new Renderer.Arts.Art(FileManager.Arts, FileManager.Hues, null);
            Gumps = gumps;
            MultiMaps = new Renderer.MultiMaps.MultiMap(FileManager.MultiMaps, null);
            Animations = new Renderer.Animations.Animations(FileManager.Animations, null);
            FontGlyphAtlas = new Renderer.FontGlyphAtlas(FileManager.Fonts, null);
        }

        private const int HUES_WIDTH = 512, HUES_HEIGHT = 1024, LIGHTS_WIDTH = 32, LIGHTS_HEIGHT = 63;
        private int _hueLosses; // of the device, when the tables were written

        private void WriteHueTables(GfxDevice device, Renderer.UltimaBatcher2D batcher)
        {
            _hueLosses = device.Losses;
            var buffer = new uint[Math.Max(LIGHTS_WIDTH * LIGHTS_HEIGHT, HUES_WIDTH * HUES_HEIGHT)];

            FileManager.Hues.CreateShaderColors(buffer);
            device.Update(batcher.HueTable, batcher.HueTable.Bounds, MemoryMarshal.AsBytes<uint>(buffer));
            ClassicUO.Renderer.TextureUploads.Changed();

            // the smaller table reuses the buffer; Update reads only as much as the rectangle holds
            LightColors.CreateLightTextures(buffer, LIGHTS_HEIGHT);
            device.Update(batcher.LightTable, batcher.LightTable.Bounds, MemoryMarshal.AsBytes<uint>(buffer));
            ClassicUO.Renderer.TextureUploads.Changed();
        }

        /// <summary>Once per frame before anything is drawn: after a new device the hue and light tables are written again.</summary>
        internal void TickHueTables(GfxDevice device, Renderer.UltimaBatcher2D batcher)
        {
            if (_hueLosses != device.Losses && batcher.HueTable != null) // null before Load
            {
                WriteHueTables(device, batcher);
            }
        }

        public void Load(GameController game)
        {
            LoadUOFiles();

            game.Batcher.SetHueTables(game.Gfx.CreateTexture(HUES_WIDTH, HUES_HEIGHT, GfxFormat.Rgba8), game.Gfx.CreateTexture(LIGHTS_WIDTH, LIGHTS_HEIGHT, GfxFormat.Rgba8));
            WriteHueTables(game.Gfx, game.Batcher);

            Animations = new Renderer.Animations.Animations(FileManager.Animations, game.Gfx);
            ClassicUO.Game.AnimAtlasLruSetup.Enable(Animations);
            Arts = new Renderer.Arts.Art(FileManager.Arts, FileManager.Hues, game.Gfx);
            Uo.Buffers.LargeBufferPool.Warn = static s => Log.Warn(s);
#if CUO_DEVTOOLS
            Uo.Buffers.PoolAudit.Log = static s => Log.Warn(s);
#endif
            Gumps = new Renderer.Gumps.Gump(FileManager.Gumps, game.Gfx, GumpDecodeBudgetEnabled());
            var poolCaps = ClassicUO.Game.LargePoolCaps.Apply(GumpDecodeBudgetEnabled());
            MobileFrameCache.LogRetention();
            Log.Trace($"[bufpools] caps: general {poolCaps.GeneralBytes >> 20} MiB ({poolCaps.ScratchThreads} scratch threads), region {poolCaps.RegionCount} buffers / {poolCaps.RegionBytes >> 20} MiB, page {poolCaps.PageCount} chunks / {poolCaps.PageBytes >> 20} MiB");
            Texmaps = new Renderer.Texmaps.Texmap(FileManager.Texmaps, game.Gfx);
            Lights = new Renderer.Lights.Light(FileManager.Lights, game.Gfx);
            MultiMaps = new Renderer.MultiMaps.MultiMap(FileManager.MultiMaps, game.Gfx);
            Sounds = new Renderer.Sounds.Sound(FileManager.Sounds);
            FontGlyphAtlas = new Renderer.FontGlyphAtlas(FileManager.Fonts, game.Gfx);
            ClassicUO.Game.AtlasLruSetup.Enable(this);
            ClassicUO.Game.TextStringCache.Enable();

            LightColors.LoadLights();

            World = new World();
            GameCursor = new GameCursor(World, game.DpiScale);
        }

        // switch gump_decode_budget, read once at startup (the gump decoder is built with or without the budget)
        internal static bool GumpDecodeBudgetEnabled()
        {
#if CUO_DEVTOOLS
            switch (Environment.GetEnvironmentVariable("CUO_GUMP_DECODE_BUDGET"))
            {
                case "1": return true;
                case "0": return false;
            }
#endif
            return Settings.GlobalSettings.GumpDecodeBudget;
        }

        public void Unload()
        {
            ClassicUO.Game.PackFilesWatch.Stop();
            ClassicUO.Game.ArtLayoutSetup.Close();
            FileManager?.Dispose(); // null after a start that failed before the files were open
            World?.Map?.Destroy();
            World?.ReleasePools();
        }


        private void LoadUOFiles()
        {
            // The pack is required; the UO directory is optional and only serves loose-file reads (AssetSource).
            string clientPath = AssetSource.LooseFileDirectory(Settings.GlobalSettings);
            Log.Trace($"Loose-file folder: {clientPath}");

            Log.Trace("Loading files...");

            if (!AssetSource.TryTakeForLoad(Settings.GlobalSettings, out string packPath, out var packSnapshot, out string packError))
            {
                Log.Error(packError);
                Client.ShowErrorMessage(packError);

                throw new FileNotFoundException(packError);
            }

            if (!AssetSource.TryResolveVersion(Settings.GlobalSettings, packSnapshot.Manifest, out ClientVersion clientVersion, out string clientVersionText))
            {
                Log.Error("Invalid client version: " + clientVersionText);
                Client.ShowErrorMessage(string.Format(ResGumps.ImpossibleToDefineTheClientVersion0, clientVersionText));

                throw new InvalidClientVersion($"Invalid client version: '{clientVersionText}'");
            }

            Version = clientVersion;
            VersionText = clientVersionText;
            ClientPath = clientPath;

            Protocol = ClientFlags.CF_T2A;

            if (Version >= ClientVersion.CV_200)
            {
                Protocol |= ClientFlags.CF_RE;
            }

            if (Version >= ClientVersion.CV_300)
            {
                Protocol |= ClientFlags.CF_TD;
            }

            if (Version >= ClientVersion.CV_308)
            {
                Protocol |= ClientFlags.CF_LBR;
            }

            if (Version >= ClientVersion.CV_308Z)
            {
                Protocol |= ClientFlags.CF_AOS;
            }

            if (Version >= ClientVersion.CV_405A)
            {
                Protocol |= ClientFlags.CF_SE;
            }

            if (Version >= ClientVersion.CV_60144)
            {
                Protocol |= ClientFlags.CF_SA;
            }

            Log.Trace($"Client path: '{clientPath}'");
            Log.Trace($"Client version: {clientVersion}");
            Log.Trace($"Protocol: {Protocol}");

            var filesOverride = new UOFilesOverrideMap(Settings.GlobalSettings.OverrideFile);

            // loose_files off: the override file is not read; the file manager only names it
            if (Settings.GlobalSettings.LooseFiles)
            {
                filesOverride.Load();
            }

            ClassicUO.Game.PackLoad.Run(packPath, () =>
            {
                PackAssets pack = PackAssets.Open(packPath, packSnapshot);

                FileManager = new UOFileManager(clientVersion, clientPath, filesOverride, pack, Settings.GlobalSettings.LooseFiles)
                {
                    ClientFolder = CUOEnviroment.ExecutablePath
                };

                // The language, from the profile if it is available, else the OS's: the pack (or folder) is open, no text is
                // loaded yet, and SDL is up (SDL_GetPreferredLocales also works before init).
                // The configured preference is kept apart for saving (Settings.ConfiguredLanguage).
                Settings.ApplyLanguage(Settings.GlobalSettings, FileManager.Clilocs.AvailableLanguages(), OsLanguage.Select);
                ClassicUO.Game.SharedClilocSetup.Enable(FileManager);
                ClassicUO.Game.ArtLayoutSetup.Open(FileManager.Pack);
                FileManager.Load(Settings.GlobalSettings.Language);
            }, Client.ShowErrorMessage);
            ClassicUO.Game.ArtLayoutSetup.StartBackgroundWork();
            ClassicUO.Game.PackFilesWatch.Start(Settings.GlobalSettings, packPath, packSnapshot,
                ClassicUO.Game.PackScreen.Post, ClassicUO.Game.PackScreen.Arrived);
            ClassicUO.Game.Scenes.LightEmitters.Reset();
            ClassicUO.Game.SharedClilocSetup.LogLoaded(FileManager);
            ClassicUO.Game.Map.Chunk.StaticTileData = FileManager.TileData.StaticData;

            StaticFilters.Load(FileManager.TileData);
            BuffTable.Load();
            ChairTable.Load();
        }
    }


    internal static class Client
    {
        public static GameController Game { get; private set; }

        /// <summary>
        /// Test seam: installs a GameController made by <see cref="GameController.CreateForTests"/> (no window, device or audio)
        /// so packet handlers that reach Client.Game run in unit tests. Run never calls it.
        /// </summary>
        internal static void UseForTests(GameController game) => Game = game;


        public static void Run()
        {
            Debug.Assert(Game == null);

            Log.Trace("Running game...");

            FnaLog.Listen(GpuDeviceLost.OnFnaError);

            using (Game = new GameController())
            {
                // after FNA hooked FNA3D's log callbacks (FNAPlatform's static constructor, run by the constructor above with either host).
                // Only when FNA draws: the call loads FNA3D, which our own backends do not need. The backend is settled by now
                if (Game.GraphicsHost is FnaHost)
                {
                    FnaLog.ListenForLostDevice(GpuDeviceLost.RecordFnaLoss);
                }

                CUOEnviroment.IsHighDPI = Game.HighDpi;

                if (CUOEnviroment.IsHighDPI)
                {
                    Log.Trace("HIGH DPI - ENABLED");
                }

                Game.Run();
            }

            Log.Trace("Exiting game...");
        }

        public static void ShowErrorMessage(string msg)
        {
            SDL.SDL_ShowSimpleMessageBox(SDL.SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR, "ERROR", msg, IntPtr.Zero);
        }
    }
}
