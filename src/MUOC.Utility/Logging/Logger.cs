// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

namespace MUOC.Utility.Logging
{
    // A log call only enqueues (the text, the time and the indent); a background thread writes to the console. The
    // queue is bounded: when the writer falls behind (a console stalled by a QuickEdit selection), lines are dropped
    // and counted rather than blocking the caller or growing without limit, and the writer reports the count.
    public class Logger
    {
        // 32 B a slot: 256 KB, about a second of a stalled console at the startup log rate
        public const int DEFAULT_CAPACITY = 8192;

        private readonly LogQueue _queue;
        private readonly ILogSink _sink;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly object _syncObject = new object();

        private int _indent;
        private volatile bool _isLogging;
        private volatile bool _stopping;
        private volatile bool _synchronous;
        private int _parked;
        private long _dropped;
        private long _droppedReported;
        private long _written;
        private bool _writerExited;
        private Thread _thread;

        public Logger() : this(new ConsoleLogSink(), DEFAULT_CAPACITY)
        {
        }

        internal Logger(ILogSink sink, int capacity)
        {
            _sink = sink;
            _queue = new LogQueue(capacity);
        }

        public LogTypes LogTypes { get; set; }

        /// <summary>Lines dropped because the queue was full.</summary>
        public long Dropped => Interlocked.Read(ref _dropped);

        internal int Capacity => _queue.Capacity;

        internal bool IsSynchronous => _synchronous;

        public bool IsEnabled(LogTypes type) => _isLogging && (LogTypes & type) == type;

        public void Start(LogFile logFile = null)
        {
            _isLogging = true;

            lock (_syncObject)
            {
                if (_thread == null && !_synchronous)
                {
                    _stopping = false;
                    _thread = new Thread(Run)
                    {
                        IsBackground = true,
                        Name = "MUOC_LOG"
                    };
                    _thread.Start();
                }
            }
        }

        /// <summary>
        /// Stops logging; lines already queued are written first (up to 2 s). False when the writer did not finish in time
        /// (a stalled console): it then keeps running and writes the rest when the console frees up.
        /// </summary>
        public bool Stop()
        {
            _isLogging = false;

            return StopWriter(2000);
        }

        public void Message(LogTypes logType, string text)
        {
            if (IsEnabled(logType))
            {
                Enqueue(LogEntryKind.Line, logType, text);
            }
        }

        public void NewLine()
        {
            if (_isLogging)
            {
                Enqueue(LogEntryKind.NewLine, LogTypes.None, string.Empty);
            }
        }

        public void Clear()
        {
            Enqueue(LogEntryKind.Clear, LogTypes.None, null);
        }

        public void PushIndent()
        {
            _indent++;
        }

        public void PopIndent()
        {
            _indent--;

            if (_indent < 0)
            {
                _indent = 0;
            }
        }

        /// <summary>
        /// Waits until every line logged before the call is written, or the timeout passes (a stalled console).
        /// False on a timeout, with no writer running, and when called from the writer itself.
        /// </summary>
        public bool Flush(int timeoutMs)
        {
            long target = _queue.Tail;

            if (Volatile.Read(ref _written) >= target)
            {
                return true;
            }

            if (_synchronous)
            {
                lock (_syncObject)
                {
                    DrainInline();
                }

                return true;
            }

            Thread thread = _thread;

            if (thread == null || thread == Thread.CurrentThread)
            {
                return false;
            }

            _wake.Set();
            long deadline = Stopwatch.GetTimestamp() + timeoutMs * Stopwatch.Frequency / 1000;
            var spin = new SpinWait();

            while (Volatile.Read(ref _written) < target)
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
        /// Flushes, stops the writer and from then on writes every line on the caller's thread: for process exit and crash
        /// handlers, so lines logged after them (other exit handlers) are not left in a queue nobody drains. False when the
        /// writer did not finish in time (a stalled console); logging then stays asynchronous and the writer keeps running.
        /// </summary>
        public bool SwitchToSynchronous(int timeoutMs)
        {
            if (_synchronous)
            {
                return true;
            }

            if (!StopWriter(timeoutMs))
            {
                return false;
            }

            lock (_syncObject)
            {
                _synchronous = true;
                // pairs with the producer's enqueue-then-check: either it sees the switch or this drain sees its line
                Interlocked.MemoryBarrier();
                DrainInline();
            }

            return true;
        }

        private bool StopWriter(int timeoutMs)
        {
            Thread thread;

            lock (_syncObject)
            {
                thread = _thread;

                if (thread == null)
                {
                    return true;
                }

                // the writer cannot join itself; return before _stopping is set so it keeps draining
                if (thread == Thread.CurrentThread)
                {
                    return false;
                }

                _stopping = true;
            }

            _wake.Set();
            bool joined = thread.Join(timeoutMs);

            lock (_syncObject)
            {
                if (!joined && !_writerExited)
                {
                    // the writer is stuck in the sink: let it carry on as the async writer instead of leaving a logger
                    // that queues lines nobody drains
                    _stopping = false;

                    return false;
                }

                if (_thread == thread)
                {
                    _thread = null;
                    _writerExited = false;
                }
            }

            return true;
        }

        private void Enqueue(LogEntryKind kind, LogTypes type, string text)
        {
            var entry = new LogEntry
            {
                UtcTicks = DateTime.UtcNow.Ticks,
                Text = text,
                Type = type,
                Kind = kind,
                Indent = _indent
            };

            if (_synchronous)
            {
                lock (_syncObject)
                {
                    DrainInline();
                    WriteOne(in entry);
                }

                return;
            }

            if (!_queue.TryEnqueue(in entry))
            {
                Interlocked.Increment(ref _dropped);

                return;
            }

            // the slot is published with a release store; without a full fence the loads of _synchronous and _parked below
            // can pass it (x64 store buffer, ARM64), and the writer could park on a non-empty queue or a racing
            // SwitchToSynchronous could miss the line
            Interlocked.MemoryBarrier();

            if (_synchronous)
            {
                // the switch happened while this line was being queued: the writer is gone, so drain it here
                lock (_syncObject)
                {
                    DrainInline();
                }

                return;
            }

            if (Volatile.Read(ref _parked) != 0 && Interlocked.Exchange(ref _parked, 0) != 0)
            {
                _wake.Set();
            }
        }

        // The caller holds _syncObject and the writer thread has stopped: the queue has one consumer at a time.
        private void DrainInline()
        {
            while (_queue.TryDequeue(out LogEntry entry))
            {
                ReportDropped();
                WriteOne(in entry);
                Volatile.Write(ref _written, _queue.Head);
            }

            ReportDropped();
        }

        private void Run()
        {
            while (true)
            {
                while (_queue.TryDequeue(out LogEntry entry))
                {
                    ReportDropped();
                    WriteOne(in entry);
                    Volatile.Write(ref _written, _queue.Head);
                }

                ReportDropped();

                if (_stopping)
                {
                    // decided under the lock so a timed-out StopWriter either sees the exit or keeps this writer running
                    lock (_syncObject)
                    {
                        if (_stopping && _queue.IsEmpty)
                        {
                            _writerExited = true;

                            return;
                        }
                    }

                    continue;
                }

                // park; a producer that sees the flag after its enqueue wakes us, and the recheck covers one that did not
                Interlocked.Exchange(ref _parked, 1);

                if (!_queue.IsEmpty || _stopping)
                {
                    Volatile.Write(ref _parked, 0);

                    continue;
                }

                _wake.WaitOne();
                Volatile.Write(ref _parked, 0);
            }
        }

        private void ReportDropped()
        {
            long dropped = Interlocked.Read(ref _dropped);

            if (dropped == _droppedReported)
            {
                return;
            }

            long lost = dropped - _droppedReported;
            _droppedReported = dropped;
            var entry = new LogEntry
            {
                UtcTicks = DateTime.UtcNow.Ticks,
                Text = string.Format(CultureInfo.InvariantCulture, "[log] {0} line{1} dropped: the log queue ({2}) was full ({3} in total)",
                    lost, lost == 1 ? "" : "s", _queue.Capacity, dropped),
                Type = LogTypes.Warning,
                Kind = LogEntryKind.Line
            };
            WriteOne(in entry);
        }

        private void WriteOne(in LogEntry entry)
        {
            try
            {
                _sink.Write(in entry);
            }
            catch
            {
                // a closed or failing console must not stop the writer: the queue would fill and every later line drop
            }
        }
    }
}
