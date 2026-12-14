// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics;

namespace ClassicUO.Utility.Logging
{
    public class Log
    {
        private static Logger _logger;
        private static bool _exitHooked;

        public static bool IsEnabled(LogTypes type) => _logger?.IsEnabled(type) == true;

        public static void Start(LogTypes logTypes, LogFile logFile = null)
        {
            _logger = _logger ?? new Logger
            {
                LogTypes = logTypes
            };

            _logger.Start(logFile);

            if (!_exitHooked)
            {
                _exitHooked = true;
                // queued lines are written before exit, and lines from later exit handlers are written as they come
                AppDomain.CurrentDomain.ProcessExit += (_, _) => _logger?.SwitchToSynchronous(1000);
            }
        }

        /// <summary>Lines dropped because the log queue was full.</summary>
        public static long Dropped => _logger?.Dropped ?? 0;

        /// <summary>Waits (up to the timeout) until every line logged before the call is written.</summary>
        public static bool Flush(int timeoutMs = 2000) => _logger?.Flush(timeoutMs) ?? true;

        /// <summary>
        /// For crash and exit paths: writes the queued lines, then writes every later line on its caller's thread.
        /// </summary>
        public static bool SwitchToSynchronous(int timeoutMs = 2000) => _logger?.SwitchToSynchronous(timeoutMs) ?? true;

        public static void Stop()
        {
            _logger?.Stop();
            _logger = null;
        }

        public static void Resume(LogTypes logTypes)
        {
            if (_logger != null)
                _logger.LogTypes = logTypes;
        }

        public static void Pause()
        {
            if (_logger != null)
                _logger.LogTypes = LogTypes.None;
        }

        [Conditional("DEBUG")]
        public static void Debug(string text)
        {
            _logger?.Message(LogTypes.Debug, text);
        }

        public static void Info(string text)
        {
            _logger?.Message(LogTypes.Info, text);
        }

        public static void Trace(string text)
        {
            _logger?.Message(LogTypes.Trace, text);
        }

        public static void Trace(ref TraceMessageHandler message)
        {
            if (message.Enabled)
            {
                string text = message.ToStringAndClear();
                _logger?.Message(LogTypes.Trace, text);
            }
        }

        public static void Warn(string text)
        {
            _logger?.Message(LogTypes.Warning, text);
        }

        public static void Error(string text)
        {
            _logger?.Message(LogTypes.Error, text);
        }

        public static void Panic(string text)
        {
            _logger?.Message(LogTypes.Error, text);
        }

        public static void NewLine()
        {
            _logger?.NewLine();
        }

        public static void Clear()
        {
            _logger?.Clear();
        }

        public static void PushIndent()
        {
            _logger?.PushIndent();
        }

        public static void PopIndent()
        {
            _logger?.PopIndent();
        }
    }
}
