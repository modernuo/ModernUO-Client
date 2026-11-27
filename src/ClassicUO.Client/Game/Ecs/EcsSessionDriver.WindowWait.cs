// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.Globalization;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game
{
    internal sealed partial class EcsSessionDriver
    {
        private string _windowWaitTag;
        private int _windowWaitCount, _windowWaitTarget;
        private double _windowWaitMinimum;
        private long _windowWaitStarted, _windowWaitTimeout;

        // waitwindows <tag> <count> <minSeconds> <timeoutSeconds>: reports completed since this line starts.
        private void StartWindowWait(string[] args)
        {
            if (args.Length != 4
                || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count <= 0
                || !double.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double minimum)
                || !double.IsFinite(minimum) || minimum <= 0
                || !double.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double timeout)
                || !double.IsFinite(timeout) || timeout <= 0 || timeout > int.MaxValue / 1000.0)
            {
                const string message = "DRIVER_WAITWINDOWS_INVALID: expected waitwindows <tag> <positive count> <positive minSeconds> <positive timeoutSeconds (<= 2147483.647)>";
                Log.Error(message);

                throw new ArgumentException(message);
            }

            _windowWaitTag = args[0];
            _windowWaitTarget = count;
            _windowWaitCount = 0;
            _windowWaitMinimum = minimum;
            _windowWaitStarted = Stopwatch.GetTimestamp();
            _windowWaitTimeout = (long)Math.Ceiling(timeout * Stopwatch.Frequency);
            FrameStats.WindowReported += OnWindowReported;
            _pc--;
        }

        private void OnWindowReported(string tag, double seconds)
        {
            // A report after the deadline cannot turn a timed-out scene into a successful measurement.
            if (Stopwatch.GetTimestamp() - _windowWaitStarted < _windowWaitTimeout
                && _windowWaitCount < _windowWaitTarget
                && string.Equals(tag, _windowWaitTag, StringComparison.Ordinal) && seconds >= _windowWaitMinimum)
            {
                _windowWaitCount++;
            }
        }

        private bool PollWindowWait()
        {
            if (_windowWaitTag == null)
            {
                return false;
            }

            if (_windowWaitCount >= _windowWaitTarget)
            {
                Log.Info($"[ECS] driver: DRIVER_WAITWINDOWS_COMPLETE tag={_windowWaitTag} count={_windowWaitCount}");
                CancelWindowWait();
                _pc++;

                return false;
            }

            if (Stopwatch.GetTimestamp() - _windowWaitStarted >= _windowWaitTimeout)
            {
                string message = FormattableString.Invariant($"DRIVER_WAITWINDOWS_TIMEOUT tag={_windowWaitTag} completed={_windowWaitCount}/{_windowWaitTarget} minSeconds={_windowWaitMinimum} timeoutSeconds={_windowWaitTimeout / (double)Stopwatch.Frequency} framestats={FrameStats.On}");
                _pc = _lines.Length;
                ReleaseMouse();
                Log.Error(message);

                throw new TimeoutException(message);
            }

            return true;
        }

        private void CancelWindowWait()
        {
            if (_windowWaitTag != null)
            {
                FrameStats.WindowReported -= OnWindowReported;
                _windowWaitTag = null;
            }
        }

        private void NoteWindowWaitDue()
        {
            long remaining = _windowWaitTimeout - (Stopwatch.GetTimestamp() - _windowWaitStarted);

            if (_windowWaitCount >= _windowWaitTarget || remaining <= 0)
            {
                ClassicUO.Loop.LoopDue.Now(ClassicUO.Loop.LoopDueSource.Driver);
            }
            else
            {
                // Keep the normal idle/draw cadence while measuring; only completion or timeout needs an Update.
                long milliseconds = (long)Math.Ceiling(remaining * 1000.0 / Stopwatch.Frequency);
                ClassicUO.Loop.LoopDue.At((long)Time.Ticks + milliseconds - 1, ClassicUO.Loop.LoopDueSource.Driver);
            }
        }
    }
}
#endif
