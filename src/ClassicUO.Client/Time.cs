// SPDX-License-Identifier: BSD-2-Clause

namespace ClassicUO
{
    internal static class Time
    {
        public static uint Ticks;
        public static float Delta;

        /// <summary>Update calls so far: a key for values taken once per frame.</summary>
        public static uint Frame;

#if CUO_DEVTOOLS
        // The installed recording boundary owns these fields throughout a callback, in capture as well as replay.
        internal static bool UsesRecordingClock => Replay.ReplayClock.Active != null;
#endif
    }
}
