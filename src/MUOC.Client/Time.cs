// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

namespace MUOC
{
    internal static class Time
    {
        public static uint Ticks;
        public static float Delta;

        /// <summary>Update calls so far: a key for values taken once per frame.</summary>
        public static uint Frame;

#if MUOC_DEVTOOLS
        // The installed recording boundary owns these fields throughout a callback, in capture as well as replay.
        internal static bool UsesRecordingClock => Utility.ReplayClockSource.Active;
#endif
    }
}
