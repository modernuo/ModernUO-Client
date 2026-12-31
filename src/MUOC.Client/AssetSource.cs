using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Utility;
using MUOC.Utility.Logging;
using System.IO;
using Uo.Pack;

namespace MUOC
{
    /// <summary>
    /// Where the client's assets come from. The pack is required and is the only asset source; the UO directory is
    /// optional and only feeds the remaining loose-file reads (files_override, Clilocs.txt, Sounds/).
    /// </summary>
    internal static class AssetSource
    {
        public static string PackPath(Settings settings) =>
            PackAssets.Resolve(settings.PackDirectory, CUOEnviroment.ExecutablePath, ConfiguredUODirectory(settings));

        /// <summary>The configured UO directory if it exists, else null.</summary>
        public static string ConfiguredUODirectory(Settings settings)
        {
            string dir = settings.UltimaOnlineDirectory;

            return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) ? dir : null;
        }

        /// <summary>
        /// The base folder for loose-file reads: the configured UO directory, else the client's folder (the old default,
        /// so files placed next to muoc still load).
        /// </summary>
        public static string LooseFileDirectory(Settings settings) => ConfiguredUODirectory(settings) ?? CUOEnviroment.ExecutablePath;

        public static bool TryReadManifest(Settings settings, string packPath, out ManifestSnapshot manifest, out string error)
        {
            manifest = null;
            string manifestPath = Path.Combine(packPath, "manifest.json");

            if (!File.Exists(manifestPath))
            {
                string settingsFile = Settings.GetSettingsFilepath();

                error = $"No asset pack at '{packPath}' (manifest.json missing). " +
                    (string.IsNullOrWhiteSpace(settings.PackDirectory)
                        ? $"No pack folder is set, so this is the default place. Convert your UO client with Uo.Converter, then set \"pack\" in '{settingsFile}' or pass -pack <dir>."
                        : $"The folder comes from \"pack\" in '{settingsFile}' or from -pack. It must be the --out folder of a finished Uo.Converter run.");

                return false;
            }

            try
            {
                manifest = ManifestFileIo.ReadSnapshot(manifestPath);
                error = null;

                return true;
            }
            catch (System.Exception ex)
            {
                error = $"The asset pack manifest '{manifestPath}' cannot be read: {ex.Message}";

                return false;
            }
        }

        private static (string Path, ManifestSnapshot Manifest) _forLoad;

        /// <summary>The start keeps the manifest it checked, so that the load uses those bytes and reads it once.</summary>
        public static void KeepForLoad(string packPath, ManifestSnapshot manifest) => _forLoad = (packPath, manifest);

        /// <summary>
        /// The pack to load. The one the start checked and kept comes back once, path and manifest together: nothing is
        /// resolved or read a second time. Without one, the pack the settings name now goes through the same check.
        /// </summary>
        public static bool TryTakeForLoad(Settings settings, out string packPath, out ManifestSnapshot manifest, out string error)
        {
            var kept = _forLoad;
            _forLoad = default;

            if (kept.Manifest != null)
            {
                (packPath, manifest) = kept;
                error = null;

                return true;
            }

            packPath = PackPath(settings);

            if (!TryReadManifest(settings, packPath, out manifest, out error))
            {
                return false;
            }

            PackTrustDecision trust = PackTrust.CheckAtStart(settings, packPath, manifest.Sha256);

            if (!trust.GoOn)
            {
                manifest = null;
                error = trust.Refusal;

                return false;
            }

            return true;
        }

        /// <summary>
        /// The client version: clientversion in settings if valid (a shard may need a specific protocol version), else
        /// the version the pack was converted from. client.exe is no longer read.
        /// </summary>
        public static bool TryResolveVersion(Settings settings, Manifest manifest, out ClientVersion version, out string versionText)
        {
            versionText = settings.ClientVersion;

            if (!string.IsNullOrWhiteSpace(versionText))
            {
                versionText = versionText.Replace(",", ".").Replace(" ", "").ToLower();

                if (ClientVersionHelper.IsClientVersionValid(versionText, out version))
                {
                    return true;
                }

                Log.Warn($"Client version [{versionText}] in settings is invalid, using the pack's version");
            }

            versionText = manifest?.SourceClientVersion;

            return ClientVersionHelper.IsClientVersionValid(versionText, out version);
        }
    }
}
