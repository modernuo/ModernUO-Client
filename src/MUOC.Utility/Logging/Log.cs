// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Diagnostics;

namespace MUOC.Utility.Logging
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

        private const int MaxWarnKeysPerSite = 128;
        private const int WarnSites = 8;
        private static readonly System.Collections.Generic.HashSet<uint>[] _warned = new System.Collections.Generic.HashSet<uint>[WarnSites];
        private static readonly int[] _warnSuppressed = new int[WarnSites];

        /// <summary>
        /// For a warning a packet can repeat every time: true the first time a (site, key) pair is seen, so the caller formats
        /// and logs the line once per key. Each site (0-7) has its own budget of <see cref="MaxWarnKeysPerSite"/> keys, so one
        /// flooding site cannot silence the others; past it the site's warnings are only counted (<see cref="WarnSuppressed"/>).
        /// </summary>
        public static bool FirstWarn(int site, uint key)
        {
            var set = _warned[site];

            if (set == null)
            {
                System.Threading.Interlocked.CompareExchange(ref _warned[site], new System.Collections.Generic.HashSet<uint>(), null);
                set = _warned[site];
            }

            lock (set)
            {
                if (set.Contains(key))
                {
                    return false;
                }

                if (set.Count >= MaxWarnKeysPerSite)
                {
                    _warnSuppressed[site]++;

                    return false;
                }

                set.Add(key);

                return true;
            }
        }

        /// <summary>Warnings of <paramref name="site"/> dropped because its key budget was spent.</summary>
        public static int WarnSuppressed(int site) => _warnSuppressed[site];

        internal static void ResetWarnOnce(int site)
        {
            var set = _warned[site];

            if (set != null)
            {
                lock (set)
                {
                    set.Clear();
                    _warnSuppressed[site] = 0;
                }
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
