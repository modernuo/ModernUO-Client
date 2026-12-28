// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game
{
    /// <summary>
    /// art_layout_cache: art read from the client's own tidy layout of the pack's pages (<see cref="ArtLayoutCache"/>), built
    /// in the background for the next start. Read once at startup, before the art loads; in developer builds
    /// CUO_ART_LAYOUT_CACHE=1|0 overrides the setting and CUO_ART_LAYOUT_CHECK=1 compares every sprite with the pack's.
    /// </summary>
    internal static class ArtLayoutSetup
    {
        // after the login screen is up, away from the start's own disk reads
        private static readonly TimeSpan BuildDelay = TimeSpan.FromSeconds(10);
        private static ArtLayoutCache _cache;

        public static bool On
        {
            get
            {
                // art read from the layout is not the art the pack's check looks at
                if (PackFilesWatch.Wanted(Configuration.Settings.GlobalSettings))
                {
                    return false;
                }
#if CUO_DEVTOOLS
                switch (Environment.GetEnvironmentVariable("CUO_ART_LAYOUT_CACHE"))
                {
                    case "1": return true;
                    case "0": return false;
                }
#endif
                return Configuration.Settings.GlobalSettings?.ArtLayoutCache ?? false;
            }
        }

        public static void Open(PackAssets pack)
        {
            if (On)
            {
                _cache = new ArtLayoutCache(pack, ArtLayoutCache.DefaultRoot());
                _cache.Open();
            }

            Log.Trace($"[art-layout] art_layout_cache={(On ? "on" : PackFilesWatch.Wanted(Configuration.Settings.GlobalSettings) ? "off (pack_signature or pack_report)" : "off")}: art from '{pack.ArtDir}'");
        }

        public static void StartBackgroundWork() => _cache?.StartBackgroundWork(BuildDelay);

        public static void Close()
        {
            _cache?.Dispose();
            _cache = null;
        }
    }
}
