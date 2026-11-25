// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Configuration;

namespace ClassicUO.Game.Scenes
{
    internal static class LegacyChunkItems
    {
#if CUO_DEVTOOLS
        private static readonly bool? _env = Environment.GetEnvironmentVariable("CUO_LEGACY_CHUNK_ITEMS") switch
        {
            "1" => true, "0" => false, _ => null
        };
#else
        private static readonly bool? _env = null;
#endif
        [ThreadStatic] internal static bool? OverrideForTests;
        public static bool Enabled => OverrideForTests ?? _env ?? (Settings.GlobalSettings?.LegacyChunkItems ?? false);
        public static bool RequestFor(bool legacyWorld, bool residentCapable, bool cot, bool handles) =>
            Enabled && LegacyInstancedSprites.Enabled && legacyWorld && residentCapable && !cot && !handles;
    }
}
