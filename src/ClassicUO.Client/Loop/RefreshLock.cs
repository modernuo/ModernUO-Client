// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ClassicUO.Loop
{
    /// <summary>
    /// vsync_mailbox: starts frames at a fixed point of the monitor's refresh. A mailbox present does not wait for the vblank, so
    /// without this the client's clock drifts against the scanout, and whenever frames finish close to a vblank the wake jitter
    /// decides which refresh gets them (one is shown twice, another never).
    /// </summary>
    internal static class RefreshLock
    {
        /// <summary>
        /// Where in the present interval the frame's CPU work should end. Below the middle: the GPU work that follows also has to
        /// finish before the vblank.
        /// </summary>
        public const double FinishPoint = 0.4;

        /// <summary>
        /// The next draw start (ticks): the first one more than half an interval after <paramref name="now"/> whose frame, taking
        /// <paramref name="build"/>, ends at <paramref name="finishPoint"/> of an interval counted from a vblank.
        /// </summary>
        public static long NextStart(long now, long vblank, long period, long build, double finishPoint)
        {
            long first = vblank + (long)(period * finishPoint) - build;
            long after = now + period / 2 - first;
            long n = after >= 0 ? after / period + 1 : -(-after / period);

            // -after a multiple of the period lands exactly on "after", which is not later than it
            if (first + n * period <= now + period / 2)
            {
                n++;
            }

            return first + n * period;
        }

        /// <summary>
        /// The build time the lock plans with: follows a slower frame quickly and a faster one slowly, so one cheap frame does not
        /// move the start point and with it the time the next frame shows.
        /// </summary>
        public static double SmoothBuild(double smoothed, double sample)
            => smoothed <= 0 ? sample : smoothed + (sample - smoothed) * (sample > smoothed ? 0.25 : 0.02);
    }

    /// <summary>
    /// The monitor's refresh times from DWM (Windows; elsewhere never valid). DWM keeps one clock for the desktop, so it is used
    /// only while its period matches the window's display mode; monitors at different rates fall back to the unlocked schedule.
    /// </summary>
    internal static unsafe class RefreshClock
    {
        // DWM_TIMING_INFO is packed to 1 byte
        private const int InfoSize = 292, PeriodOffset = 12, VBlankOffset = 28;

        private static long _sampledAt;

        /// <summary>A recent vblank and the refresh period, in Stopwatch ticks.</summary>
        public static long VBlank { get; private set; }

        public static long Period { get; private set; }

        /// <summary>Reads DWM at most ten times a second (~14 us a call); whether the result may be used.</summary>
        public static bool Update(long now, long displayPeriod)
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            if (_sampledAt == 0 || now - _sampledAt >= Stopwatch.Frequency / 10)
            {
                _sampledAt = now;
                byte* info = stackalloc byte[InfoSize];
                new Span<byte>(info, InfoSize).Clear();
                *(uint*)info = InfoSize;
                bool ok = DwmGetCompositionTimingInfo(IntPtr.Zero, info) == 0;
                Period = ok ? *(long*)(info + PeriodOffset) : 0;
                VBlank = ok ? *(long*)(info + VBlankOffset) : 0;
            }

            return Usable(now, VBlank, Period, displayPeriod, Stopwatch.Frequency);
        }

        /// <summary>The periods agree within 1 % and the vblank is less than a second away.</summary>
        public static bool Usable(long now, long vblank, long period, long displayPeriod, long frequency)
            => period > 0 && displayPeriod > 0 && Math.Abs(period - displayPeriod) * 100 <= displayPeriod && Math.Abs(now - vblank) < frequency;

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, byte* info);
    }
}
