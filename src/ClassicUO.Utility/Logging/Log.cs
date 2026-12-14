// SPDX-License-Identifier: BSD-2-Clause

using System.Diagnostics;

namespace ClassicUO.Utility.Logging
{
    public class Log
    {
        private static Logger _logger;

        public static bool IsEnabled(LogTypes type) => _logger?.IsEnabled(type) == true;

        public static void Start(LogTypes logTypes, LogFile logFile = null)
        {
            _logger = _logger ?? new Logger
            {
                LogTypes = logTypes
            };

            _logger.Start(logFile);
        }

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

        private const int MaxWarnKeys = 512;
        private static readonly System.Collections.Generic.HashSet<ulong> _warned = new System.Collections.Generic.HashSet<ulong>();

        /// <summary>
        /// For a warning a packet can repeat every time: true the first time a (site, key) pair is seen, so the caller formats
        /// and logs the line once per key. The set is bounded; past <see cref="MaxWarnKeys"/> keys new ones stay silent.
        /// </summary>
        public static bool FirstWarn(int site, uint key)
        {
            lock (_warned)
            {
                return _warned.Count < MaxWarnKeys && _warned.Add(((ulong)(uint)site << 32) | key);
            }
        }

        internal static void ResetWarnOnce()
        {
            lock (_warned)
            {
                _warned.Clear();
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
