// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Host
{
    /// <summary>The clock of the frames, with FNA's rule for a variable step. It starts when it is made.</summary>
    internal sealed class FrameClock
    {
        // a longer pause (a breakpoint, a sleeping PC) counts as this much
        private const long MaxElapsedTicks = 500 * TimeSpan.TicksPerMillisecond;

        private readonly Func<long> _ticks;
        private long _last;
        private TimeSpan _total;

        /// <param name="ticks">A clock that never goes back, in ticks of <see cref="TimeSpan"/>.</param>
        public FrameClock(Func<long> ticks)
        {
            _ticks = ticks;
            _last = ticks();
        }

        /// <summary>Once per turn.</summary>
        public FrameTime Advance()
        {
            long now = _ticks();
            TimeSpan elapsed = TimeSpan.FromTicks(Math.Min(now - _last, MaxElapsedTicks));
            _last = now;
            _total += elapsed;

            return new FrameTime(_total, elapsed);
        }
    }
}
