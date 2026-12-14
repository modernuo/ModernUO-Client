// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;
using ClassicUO.Renderer;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// legacy_flush_lazy and legacy_small_flush (both default off): how the Legacy batcher ends an instance flush
    /// (Batcher2D.LazyPass.cs). Lazy: the instanced technique stays applied until a draw needs the other one. Small flush: an
    /// instance flush of at most that many sprites goes up as the same quads. CUO_LEGACY_FLUSH_LAZY=1|0 and
    /// CUO_LEGACY_SMALL_FLUSH=&lt;n&gt; override the settings in developer builds; CUO_LEGACY_FLUSH_CHECK=1 is the checker.
    /// </summary>
    internal static class LegacyFlush
    {
        /// <summary>Upper bound of legacy_small_flush: above it the instance path's smaller upload outweighs a technique switch pair.</summary>
        public const int MaxSmallFlush = 256;

#if CUO_DEVTOOLS
        private static readonly bool? _lazyEnv = Environment.GetEnvironmentVariable("CUO_LEGACY_FLUSH_LAZY") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };

        private static readonly int? _smallEnv = int.TryParse(Environment.GetEnvironmentVariable("CUO_LEGACY_SMALL_FLUSH"), out int n) ? n : null;
#else
        private static readonly bool? _lazyEnv = null;
        private static readonly int? _smallEnv = null;
#endif

        /// <summary>Tests: the switches (null: the settings).</summary>
        [ThreadStatic] internal static bool? LazyOverrideForTests;
        [ThreadStatic] internal static int? SmallOverrideForTests;

        public static bool Lazy => LazyOverrideForTests ?? _lazyEnv ?? (Settings.GlobalSettings?.LegacyFlushLazy ?? false);

        public static int SmallFlush => Clamp(SmallOverrideForTests ?? _smallEnv ?? (Settings.GlobalSettings?.LegacySmallFlush ?? 0));

        internal static int Clamp(int value) => Math.Clamp(value, 0, MaxSmallFlush);

        /// <summary>Before the Legacy world lists draw.</summary>
        public static void Apply(UltimaBatcher2D batcher)
        {
            batcher.LazyTechniqueRestore = Lazy;
            batcher.SmallFlushInstances = SmallFlush;
        }

#if CUO_DEVTOOLS
        public static void Summary()
        {
            UltimaBatcher2D.LegacyFlushCheck.Summary(Lazy, SmallFlush);
        }
#endif
    }
}
