// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Managers;
using MUOC.Graphics;
using MUOC.Graphics.Fna;
using MUOC.IO;
using MUOC.Network;
using MUOC.Resources;
using MUOC.Utility;
using MUOC.Utility.Logging;
using MUOC.Utility.Platforms;
using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace MUOC
{
    internal static class Bootstrap
    {
        [STAThread]
        public static void Main(string[] args) => Boot(args);

        // Linux and macOS: this assembly's own imports (GpuDeviceLost's SDL3). Not in Boot, which the tests do not call
        [ModuleInitializer]
        internal static void MapOwnImports() => NativeLibraries.Map(typeof(Bootstrap).Assembly);

#if MUOC_DEVTOOLS
        private const bool ClientBuiltWithDevTools = true;
#else
        private const bool ClientBuiltWithDevTools = false;
#endif

        /// <summary>
        /// True for a language code that names no language: the invariant culture's "IVL" (what the OS language reads
        /// as under invariant globalization; earlier runs may have saved it in settings.json) or ZZZ (no language).
        /// </summary>
        internal static bool IsNoLanguage(string code) =>
            OsLanguage.IsNoLanguage(code);


        public static void Boot(string[] args)
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            Log.Start(LogTypes.All, Path.Combine(CUOEnviroment.ExecutablePath, "Logs"));
#if MUOC_DEVTOOLS
            MemLog.Start();
#endif

            FnaLibraries.Init();

            Log.Info($"process: {RuntimeInformation.ProcessArchitecture}, OS {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}), {RuntimeInformation.FrameworkDescription}");

            CUOEnviroment.GameThread = Thread.CurrentThread;
            CUOEnviroment.GameThread.Name = "MUOC_MAIN_THREAD";
#if !DEBUG
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.AppendLine("######################## [START LOG] ########################");

#if DEV_BUILD
                sb.AppendLine($"ModernUO Client [DEV_BUILD] - {CUOEnviroment.Version} - {DateTime.Now}");
#else
                sb.AppendLine($"ModernUO Client [STANDARD_BUILD] - {CUOEnviroment.Version} - {DateTime.Now}");
#endif

                sb.AppendLine
                    ($"OS: {Environment.OSVersion.Platform} {RuntimeInformation.ProcessArchitecture}");

                sb.AppendLine($"Thread: {Thread.CurrentThread.Name}");
                sb.AppendLine();

                if (Settings.GlobalSettings != null)
                {
                    sb.AppendLine($"Shard: {Settings.GlobalSettings.IP}");
                    sb.AppendLine($"ClientVersion: {Client.Game?.UO?.VersionText ?? Settings.GlobalSettings.ClientVersion}");
                    sb.AppendLine();
                }

                sb.AppendFormat("Exception:\n{0}\n", e.ExceptionObject);
                sb.AppendLine("######################## [END LOG] ########################");
                sb.AppendLine();
                sb.AppendLine();

                Log.Panic(e.ExceptionObject.ToString());
                string path = Path.Combine(CUOEnviroment.ExecutablePath, "Logs");

                if (!Directory.Exists(path))
                    Directory.CreateDirectory(path);

                using (LogFile crashfile = new LogFile(path, "crash.txt"))
                {
                    crashfile.Write(sb.ToString());
                }

                // after crash.txt, which must not wait on a stalled console: the writer may not get to the queued lines
                // before the process dies
                Log.SwitchToSynchronous();
            };
#endif
            ReadSettingsFromArgs(args);

            SdlPlatform.PrepareProcess(CUOEnviroment.IsHighDPI);
            FnaHost.PrepareProcess();

            string globalSettingsPath = Settings.GetSettingsFilepath();

            if (!Directory.Exists(Path.GetDirectoryName(globalSettingsPath)) || !File.Exists(globalSettingsPath))
            {
                // settings specified in path does not exists, make new one
                {
                    // TODO:
                    Settings.GlobalSettings.Save();
                }
            }

            Settings.GlobalSettings = ConfigurationResolver.Load(globalSettingsPath, SettingsJsonContext.RealDefault.Settings);

            ReadSettingsFromArgs(args);

            // still invalid, cannot load settings
            if (Settings.GlobalSettings == null)
            {
                Settings.GlobalSettings = new Settings();
                Settings.GlobalSettings.Save();
            }

            // The language is chosen later, once the cliloc languages that exist are known (UltimaOnline.LoadUOFiles ->
            // OsLanguage.Select, before any text loads). A saved "no language" placeholder is dropped here.
            if (OsLanguage.IsNoLanguage(Settings.GlobalSettings.Language))
            {
                Settings.GlobalSettings.Language = "";
            }

            // The pack is the asset source and is required; the UO directory is optional (AssetSource).
            string startupError = null;
            string packPath = AssetSource.PackPath(Settings.GlobalSettings);

            if (Uo.Render.BuildInfo.DevTools != ClientBuiltWithDevTools)
            {
                startupError = $"Mixed build: the client was built with MuocDevTools={ClientBuiltWithDevTools} but Uo.Render.dll with MuocDevTools={Uo.Render.BuildInfo.DevTools}. Rebuild both with the same setting.";
                Log.Error(startupError);
            }
            else if (!AssetSource.TryReadManifest(Settings.GlobalSettings, packPath, out var packSnapshot, out startupError))
            {
                Log.Error(startupError);
            }
            else if (PackTrust.CheckAtStart(Settings.GlobalSettings, packPath, packSnapshot.Sha256) is var trust && !trust.GoOn)
            {
                startupError = trust.Refusal;
                Log.Error(startupError);
            }
            else if (!AssetSource.TryResolveVersion(Settings.GlobalSettings, packSnapshot.Manifest, out _, out string clientVersionText))
            {
                startupError = $"No valid client version: set \"clientversion\" in settings.json (the pack records '{clientVersionText}').";
                Log.Error(startupError);
            }
            else
            {
                AssetSource.KeepForLoad(packPath, packSnapshot);
            }

            if (!string.IsNullOrWhiteSpace(Settings.GlobalSettings.UltimaOnlineDirectory) && AssetSource.ConfiguredUODirectory(Settings.GlobalSettings) == null)
            {
                Log.Warn($"UO directory '{Settings.GlobalSettings.UltimaOnlineDirectory}' does not exist; it is optional, continuing without it");
            }

            if (startupError != null)
            {
                Client.ShowErrorMessage(startupError);
            }
            else
            {
                // world_renderer auto/gpu/legacy: probes SDL_GPU on Vulkan before FNA creates its device and picks FNA3D's
                // driver (force_driver / FNA3D_FORCE_DRIVER still win)
                RendererStartup.BeforeDevice();

                Client.Run();
            }

            Log.Trace("Closing...");
        }

        private static void ReadSettingsFromArgs(string[] args)
        {
            for (int i = 0; i <= args.Length - 1; i++)
            {
                string cmd = args[i].ToLower();

                // NOTE: Command-line option name should start with "-" character
                if (cmd.Length == 0 || cmd[0] != '-')
                {
                    continue;
                }

                cmd = cmd.Remove(0, 1);
                string value = string.Empty;

                if (i < args.Length - 1)
                {
                    if (!string.IsNullOrWhiteSpace(args[i + 1]) && !args[i + 1].StartsWith("-"))
                    {
                        value = args[++i];
                    }
                }

                Log.Trace($"ARG: {cmd}, VALUE: {(cmd.StartsWith("password") ? "***" : value)}");

                switch (cmd)
                {
                    // Here we have it! Using `-settings` option we can now set the filepath that will be used
                    // to load and save ClassicUO main settings instead of default `./settings.json`
                    // NOTE: All individual settings like `username`, `password`, etc passed in command-line options
                    // will override and overwrite those in the settings file because they have higher priority
                    case "settings":
                        Settings.CustomSettingsFilepath = value;

                        break;

                    case "highdpi":
                        CUOEnviroment.IsHighDPI = true;

                        break;

                    case "username":
                        Settings.GlobalSettings.Username = value;

                        break;

                    case "password":
                        Settings.GlobalSettings.Password = Crypter.Encrypt(value);

                        break;

                    case "password_enc": // Non-standard setting, similar to `password` but for already encrypted password
                        Settings.GlobalSettings.Password = value;

                        break;

                    case "ip":
                        Settings.GlobalSettings.IP = value;

                        break;

                    case "port":
                        Settings.GlobalSettings.Port = ushort.Parse(value);

                        break;

                    case "filesoverride":
                    case "uofilesoverride":
                        Settings.GlobalSettings.OverrideFile = value;

                        break;

                    case "ultimaonlinedirectory":
                    case "uopath":
                        Settings.GlobalSettings.UltimaOnlineDirectory = value;

                        break;

                    case "profilespath":
                        Settings.GlobalSettings.ProfilesPath = value;

                        break;

                    case "clientversion":
                        Settings.GlobalSettings.ClientVersion = value;

                        break;

                    case "lastcharactername":
                    case "lastcharname":
                        LastCharacterManager.OverrideLastCharacter(value);

                        break;

                    case "lastservernum":
                        Settings.GlobalSettings.LastServerNum = ushort.Parse(value);

                        break;

                    case "last_server_name":
                        Settings.GlobalSettings.LastServerName = value;
                        break;

                    case "fps":
                        int v = value == "uncapped" ? 0 : int.Parse(value);

                        if (v <= 0)
                        {
                            v = 0;
                        }
                        else if (v < Constants.MIN_FPS)
                        {
                            v = Constants.MIN_FPS;
                        }
                        else if (v > Constants.MAX_FPS)
                        {
                            v = Constants.MAX_FPS;
                        }

                        Settings.GlobalSettings.FPS = v;

                        break;

                    case "debug":
                        CUOEnviroment.Debug = true;

                        break;

                    case "profiler":
                        Profiler.Enabled = bool.Parse(value);

                        break;

                    case "saveaccount":
                        Settings.GlobalSettings.SaveAccount = bool.Parse(value);

                        break;

                    case "autologin":
                        Settings.GlobalSettings.AutoLogin = bool.Parse(value);

                        break;

                    case "reconnect":
                        Settings.GlobalSettings.Reconnect = bool.Parse(value);

                        break;

                    case "reconnect_time":

                        if (!int.TryParse(value, out int reconnectTime) || reconnectTime < 1000)
                        {
                            reconnectTime = 1000;
                        }

                        Settings.GlobalSettings.ReconnectTime = reconnectTime;

                        break;

                    case "login_music":
                    case "music":
                        Settings.GlobalSettings.LoginMusic = bool.Parse(value);

                        break;

                    case "login_music_volume":
                    case "music_volume":
                        Settings.GlobalSettings.LoginMusicVolume = int.Parse(value);

                        break;

                    case "vsync":
                        Settings.GlobalSettings.VSync = bool.Parse(value);

                        break;

                    case "skiploginscreen":
                        CUOEnviroment.SkipLoginScreen = true;

                        break;

                    // -display <index|name>: the monitor the window opens on (window_display, WindowPlacement)
                    case "display":
                        Settings.GlobalSettings.WindowDisplay = value;

                        break;

                    case "pack":
                        Settings.GlobalSettings.PackDirectory = value;

                        break;

                    case "worldrenderer":
                        // auto|gpu|legacy for this run, over settings.json's world_renderer; not saved
                        Settings.WorldRendererOverride = value;

                        break;

                    case "ecscheck":
                        CUOEnviroment.EcsCheckFrames = int.TryParse(value, out int frames) ? frames : 60;

                        break;

#if MUOC_DEVTOOLS
                    case "ecsdriver":
                        CUOEnviroment.EcsDriverScript = value;
                        FocusRule.DriverSession = true;

                        break;
#endif

                    case "encryption":
                        Settings.GlobalSettings.Encryption = byte.Parse(value);

                        break;

                    case "force_driver":
                        if (byte.TryParse(value, out byte res))
                        {
                            switch (res)
                            {
                                case 1: // OpenGL
                                    Settings.GlobalSettings.ForceDriver = 1;

                                    break;

                                case 2: // Vulkan
                                    Settings.GlobalSettings.ForceDriver = 2;

                                    break;

                                default: // use default
                                    Settings.GlobalSettings.ForceDriver = 0;

                                    break;
                            }
                        }
                        else
                        {
                            Settings.GlobalSettings.ForceDriver = 0;
                        }

                        break;

                    case "packetlog":

                        PacketLogger.Default.Enabled = true;
                        PacketLogger.Default.CreateFile();

                        break;

                    case "language":

                        switch (value?.ToUpperInvariant())
                        {
                            case "RUS": Settings.GlobalSettings.Language = "RUS"; break;
                            case "FRA": Settings.GlobalSettings.Language = "FRA"; break;
                            case "DEU": Settings.GlobalSettings.Language = "DEU"; break;
                            case "ESP": Settings.GlobalSettings.Language = "ESP"; break;
                            case "JPN": Settings.GlobalSettings.Language = "JPN"; break;
                            case "KOR": Settings.GlobalSettings.Language = "KOR"; break;
                            case "PTB": Settings.GlobalSettings.Language = "PTB"; break;
                            case "ITA": Settings.GlobalSettings.Language = "ITA"; break;
                            case "CHT": Settings.GlobalSettings.Language = "CHT"; break;
                            case "CHS": Settings.GlobalSettings.Language = "CHS"; break;
                            default:

                                Settings.GlobalSettings.Language = "ENU";
                                break;

                        }

                        break;

                    case "no_server_ping":

                        CUOEnviroment.NoServerPing = true;

                        break;

                    case "nomessagebox":

                        CUOEnviroment.NoMessageBox = true;

                        break;
                }
            }
        }
    }
}