// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Diagnostics;
using System.Threading;
using ZeroLog;
using ZeroLog.Configuration;

namespace MUOC.Utility.Logging
{
    // The client's use of ZeroLog: a call copies its values into a pooled message, a background thread formats and writes
    // it (LogOutput). When the writer falls behind (a console stalled by a QuickEdit selection), lines are dropped and
    // counted rather than blocking the caller or growing without limit. ZeroLog has one manager per process, so only one
    // Logger can be started at a time.
    public sealed class Logger
    {
        public const int DEFAULT_CAPACITY = 4096;

        // Up to this many values a line keeps them unformatted until the writer runs; a longer one is formatted by the
        // caller. Both sizes below hold the largest such line, so ZeroLog never cuts one.
        internal const int MaxDeferredValues = 10;
        private const int MessageBytes = 256;
        private const int MessageStrings = 48;

        // ZeroLog formats a line in a buffer of 16 K characters and cuts what is longer
        internal const int MaxChars = 15 * 1024;

        private readonly int _capacity;
        private readonly LogOutput _output;
        private ZeroLog.Log _log;
        private volatile bool _isLogging;
        private volatile bool _synchronous;
        private long _submitted;
        private long _dropped;

        /// <param name="directory">Where the log file goes; null for the console only.</param>
        public Logger(string directory = null, int capacity = DEFAULT_CAPACITY)
        {
            _capacity = capacity;
            _output = new LogOutput(this, directory);
        }

        public LogTypes LogTypes { get; set; }

        /// <summary>Lines dropped because the writer was too far behind.</summary>
        public long Dropped => Interlocked.Read(ref _dropped);

        internal long Submitted => Interlocked.Read(ref _submitted);

        internal Thread Shutdown { get; private set; }

        internal bool IsFull => Submitted - _output.Written >= _capacity;

        internal bool IsParked => _output.IsParked;

        public bool IsEnabled(LogTypes type) => _isLogging && (LogTypes & type) == type;

        public void Start()
        {
            if (_log != null)
            {
                _isLogging = true;

                return;
            }

            LogManager.Initialize
            (
                new ZeroLogConfiguration
                {
                    // the slack covers callers that pass the capacity check at the same moment
                    LogMessagePoolSize = _capacity + 64,
                    LogMessageBufferSize = MessageBytes,
                    LogMessageStringCapacity = MessageStrings,
                    NullDisplayString = "",
                    RootLogger =
                    {
                        Level = LogLevel.Trace,
                        LogMessagePoolExhaustionStrategy = LogMessagePoolExhaustionStrategy.DropLogMessage,
                        Appenders = { _output }
                    }
                }
            );

            _log = LogManager.GetLogger("client");
            // the writer polls until it has had one message (LogOutput.Flush); this one is not shown
            Submit(_log.Trace());
            _isLogging = true;
        }

        /// <summary>
        /// Stops logging; lines already queued are written first (up to 2 s). False when the writer did not finish in time
        /// (a stalled console): it then writes the rest when the console frees up.
        /// </summary>
        public bool Stop()
        {
            _isLogging = false;

            if (_log == null)
            {
                return true;
            }

            if (_output.IsWriterThread)
            {
                return false;
            }

            _log = null;
            _output.Stop();

            // ZeroLog waits for its writer without a limit
            Shutdown = new Thread(LogManager.Shutdown) { IsBackground = true, Name = "MUOC_LOG_STOP" };
            Shutdown.Start();

            return Shutdown.Join(2000);
        }

        public void Message(LogTypes logType, string text)
        {
            if (!IsEnabled(logType))
            {
                return;
            }

            text ??= "";
            int start = 0;

            do
            {
                LogMessage message = Acquire(logType);

                if (message == null)
                {
                    return;
                }

                _ = message.Append(text.Length <= MaxChars ? text : text.Substring(start, Math.Min(MaxChars, text.Length - start)));
                Submit(message);
                start += MaxChars;
            }
            while (start < text.Length);
        }

        /// <summary>A message to fill and pass to <see cref="Submit"/>; null when the line is dropped.</summary>
        internal LogMessage Acquire(LogTypes type)
        {
            ZeroLog.Log log = _log;

            if (log == null)
            {
                return null;
            }

            if (IsFull)
            {
                Interlocked.Increment(ref _dropped);

                return null;
            }

            return type switch
            {
                LogTypes.Trace => log.Trace(),
                LogTypes.Debug => log.Debug(),
                LogTypes.Info => log.Info(),
                LogTypes.Warning => log.Warn(),
                _ => log.Error()
            };
        }

        internal void Submit(LogMessage message)
        {
            // counted before it is queued: the writer does not go to sleep on a line that is about to arrive
            Interlocked.Increment(ref _submitted);
            message.Log();
            _output.Wake();

            if (_synchronous && !_output.IsWriterThread && !Flush(2000))
            {
                _synchronous = false;
            }
        }

        /// <summary>
        /// Waits until every line logged before the call is written, in the log file too, or the timeout passes (a stalled
        /// console). False on a timeout, with no writer running, and when called from the writer itself.
        /// </summary>
        public bool Flush(int timeoutMs)
        {
            long target = Submitted;

            if (_output.Flushed >= target)
            {
                return true;
            }

            if (_log == null || _output.IsWriterThread)
            {
                return false;
            }

            _output.RequestFlush(target);
            long deadline = Stopwatch.GetTimestamp() + timeoutMs * Stopwatch.Frequency / 1000;
            var spin = new SpinWait();

            while (_output.Flushed < target)
            {
                if (Stopwatch.GetTimestamp() >= deadline)
                {
                    return false;
                }

                spin.SpinOnce(sleep1Threshold: 20);
            }

            return true;
        }

        /// <summary>
        /// Flushes, and from then on every log call waits until its line is written: for process exit and crash handlers, whose
        /// lines would else be lost with the process. False when the writer did not finish in time (a stalled console);
        /// logging then stays asynchronous.
        /// </summary>
        public bool SwitchToSynchronous(int timeoutMs)
        {
            if (_log == null || !Flush(timeoutMs))
            {
                return false;
            }

            _synchronous = true;

            return true;
        }
    }
}
