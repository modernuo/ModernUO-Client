// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO
{
    /// <summary>
    /// device_recreate: when the client tries to make a new device after a loss, and the only count of those that were made. At once,
    /// but after a try that failed, or when the loss finds <see cref="Most"/> new devices within <see cref="Window"/>, not before
    /// <see cref="Pause"/> after the last of them, and not before that limit allows it. The device that reaches the limit sets that time,
    /// also for a loss that comes when the limit is over. A device counts as soon as the driver has made it, also if
    /// it is refused then.
    /// </summary>
    /// <param name="clock">One that never goes back and shows every pause, so not that of the frames.</param>
    internal sealed class DeviceRecreateRule(Func<TimeSpan> clock)
    {
        /// <summary><see cref="MostInAll"/> is for the life of the process: each lost one keeps its memory, since nothing may release it.</summary>
        public const int Most = 3, MostInAll = 8;
        public static readonly TimeSpan Window = TimeSpan.FromSeconds(60), Pause = TimeSpan.FromSeconds(30), Soon = TimeSpan.FromSeconds(10);

        private readonly TimeSpan[] _made = new TimeSpan[Most]; // the last ones, a ring
        private int _count;
        private TimeSpan? _tried;
        private TimeSpan _next;
        private TimeSpan _held; // the time that a device set which reached the limit
        private bool _lost;

        /// <summary>The device lived shorter than <see cref="Soon"/>, or the last try failed: then its first driver may be the
        /// only one that was tried.</summary>
        public bool TakesOtherDriver { get; private set; }

        public bool GivenUp => _count == MostInAll;

        private TimeSpan Allowed => _count < Most ? TimeSpan.MinValue : _made[_count % Most] + Window;

        /// <summary>The two limits allow another device now.</summary>
        public bool MayMake => !GivenUp && clock() >= Allowed;

        /// <summary>A try is due.</summary>
        public bool Due => !GivenUp && clock() >= _next;

        /// <summary>In each Update with a lost device.</summary>
        /// <returns>True once for each loss.</returns>
        public bool NoteLoss()
        {
            if (_lost)
            {
                return false;
            }

            _lost = true;
            TimeSpan now = clock();
            TakesOtherDriver = now - _tried < Soon; // the last try made it
            _next = Later(now, _held);

            return true;
        }

        public void DeviceMade()
        {
            TimeSpan now = _made[_count++ % Most] = clock();

            if (now < Allowed)
            {
                _held = Later(now + Pause, Allowed);
            }
        }

        public void Tried(bool succeeded)
        {
            TimeSpan now = clock();
            _tried = now;
            TakesOtherDriver = _lost = !succeeded;
            _next = Later(now + Pause, Allowed);
        }

        private static TimeSpan Later(TimeSpan a, TimeSpan b) => a > b ? a : b;
    }

    /// <summary>What the title says about a new device while there is none.</summary>
    internal enum DeviceRetry
    {
        /// <summary>device_recreate is off, or the backend has no way back.</summary>
        None,
        Later,

        /// <summary>There were too many (<see cref="DeviceRecreateRule.GivenUp"/>).</summary>
        GivenUp
    }
}
