// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO
{
    /// <summary>
    /// device_recreate: when the client tries to make a new device after a loss. At once, but after a try that failed, or when
    /// there were <see cref="Most"/> new devices within <see cref="Window"/>, only <see cref="Pause"/> after the last try. The times are
    /// those of the frame clock. The host knows how many devices the process may have (GfxHost.CanRecreate).
    /// </summary>
    internal sealed class DeviceRecreateRule
    {
        public const int Most = 3;
        public static readonly TimeSpan Window = TimeSpan.FromSeconds(60), Pause = TimeSpan.FromSeconds(30), Soon = TimeSpan.FromSeconds(10);

        private readonly TimeSpan?[] _made = new TimeSpan?[Most]; // a ring; _next is the oldest
        private int _next;
        private TimeSpan? _tried;
        private bool _failed, _lost;

        /// <summary>The device lived shorter than <see cref="Soon"/>, so the other driver is better.</summary>
        public bool TakesOtherDriver { get; private set; }

        public bool WasUsed => _tried != null;

        /// <summary>In each Update with a lost device.</summary>
        public bool Due(TimeSpan now)
        {
            if (!_lost)
            {
                _lost = true;
                TakesOtherDriver = now - _tried < Soon; // the last try made it
            }

            return _tried is not { } tried || now - tried >= Pause || !_failed && !(now - _made[_next] < Window);
        }

        public void Tried(TimeSpan now, bool made)
        {
            _tried = now;
            _failed = !made;
            TakesOtherDriver = false;

            if (made)
            {
                _lost = false;
                _made[_next] = now;
                _next = (_next + 1) % Most;
            }
        }
    }

    /// <summary>What the title says about a new device while there is none.</summary>
    internal enum DeviceRetry
    {
        /// <summary>device_recreate is off, or the backend has no way back.</summary>
        None,
        Later,

        /// <summary>There were too many (GfxHost.CanRecreate).</summary>
        GivenUp
    }
}
