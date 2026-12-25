// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using ZeroLog;
using ZeroLog.Appenders;
using ZeroLog.Formatting;

namespace ClassicUO.Utility.Logging
{
    // Where ZeroLog's writer thread puts a line: the console and the log file, "<utc time> | <type> | <text>".
    //
    // ZeroLog's writer polls its queue: with the 1 ms timer SDL sets that is a wakeup every millisecond, about 0.8 % of a
    // core for each client. It calls Flush when its queue is empty, on its own thread, so Flush sleeps there until the
    // next line. LoggerTests.The_Writer_Sleeps_When_Idle fails if a later version of ZeroLog changes that.
    internal sealed class LogOutput : Appender
    {
        private static readonly TimeSpan FileRetryDelay = TimeSpan.FromSeconds(15);

        private readonly Logger _logger;
        private readonly LogFileAppender _file;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly char[] _time = new char[64];
        private volatile bool _stopping;
        private volatile Thread _writer;
        private int _parked;
        private long _written;
        private long _flushed;
        private long _flushTarget;
        private long _droppedReported;
        private DateTime _fileRetry;

        public LogOutput(Logger logger, string directory)
        {
            _logger = logger;

            if (directory != null)
            {
                _file = new LogFileAppender(directory);
            }
        }

        /// <summary>Messages written so far (to the console and to the file's buffer).</summary>
        public long Written => Volatile.Read(ref _written);

        /// <summary>Messages written so far that have left the file's buffer.</summary>
        public long Flushed => Volatile.Read(ref _flushed);

        public bool IsWriterThread => Thread.CurrentThread == _writer;

        public bool IsParked => Volatile.Read(ref _parked) != 0;

        public override void Initialize()
        {
            _writer = Thread.CurrentThread;
            _writer.Name = "CUO_LOG";
        }

        public override void WriteMessage(LoggedMessage message)
        {
            if (_written != 0) // the first one only gets the writer going (Logger.Start)
            {
                Try(static (o, m) => o.WriteConsole(m), message);
                WriteFile(message);
            }

            Volatile.Write(ref _written, _written + 1);

            if (Volatile.Read(ref _flushTarget) > _flushed && _written >= Volatile.Read(ref _flushTarget))
            {
                FlushFile();
            }

            ReportDropped();
        }

        public override void Flush()
        {
            FlushFile();

            while (!_stopping)
            {
                Interlocked.Exchange(ref _parked, 1);

                // a caller that sees the flag after it has counted its line wakes us; this covers one that did not
                if (_logger.Submitted != _written || _stopping)
                {
                    Volatile.Write(ref _parked, 0);

                    return;
                }

                _wake.WaitOne();
            }
        }

        public void Wake()
        {
            if (Volatile.Read(ref _parked) != 0 && Interlocked.Exchange(ref _parked, 0) != 0)
            {
                _wake.Set();
            }
        }

        public void RequestFlush(long target)
        {
            Interlocked.Exchange(ref _flushTarget, target);
        }

        public void Stop()
        {
            _stopping = true;
            _wake.Set();
        }

        public override void Dispose()
        {
            Try(static (o, _) => o._file?.Dispose(), null);
        }

        private void ReportDropped()
        {
            long dropped = _logger.Dropped;
            long lost = dropped - _droppedReported;

            if (lost == 0 || _stopping || _logger.IsFull)
            {
                return;
            }

            // as a line of its own, after the ones that were kept
            if (_logger.Acquire(LogTypes.Warning) is { } message)
            {
                _droppedReported = dropped;
                _ = message.Append("[log] ").Append(lost).Append(" line(s) dropped: the writer was too far behind (").Append(dropped).Append(" in total)");
                _logger.Submit(message);
            }
        }

        private void WriteConsole(LoggedMessage message)
        {
            TextWriter output = Console.Out;

            if (message.Timestamp.TryFormat(_time, out int length, default, CultureInfo.InvariantCulture))
            {
                output.Write(_time.AsSpan(0, length));
            }

            output.Write(" | ");
            ConsoleColor color = Console.ForegroundColor;
            Console.ForegroundColor = Color(message.Level);
            output.Write(Name(message.Level));
            Console.ForegroundColor = color;
            output.Write(" | ");
            output.WriteLine(message.Message);
        }

        private void WriteFile(LoggedMessage message)
        {
            if (_file == null || message.Timestamp < _fileRetry)
            {
                return;
            }

            try
            {
                _file.WriteMessage(message);
            }
            catch
            {
                // a folder that cannot be written or a full disk: the console goes on, and the file is tried again later
                _fileRetry = message.Timestamp + FileRetryDelay;
            }
        }

        private void FlushFile()
        {
            Try(static (o, _) => o._file?.Flush(), null);
            Volatile.Write(ref _flushed, _written);
        }

        // a closed or failing console must not stop the writer
        private void Try(Action<LogOutput, LoggedMessage> action, LoggedMessage message)
        {
            try
            {
                action(this, message);
            }
            catch
            {
            }
        }

        internal static string Name(LogLevel level) => level switch
        {
            LogLevel.Trace => "  Trace   ",
            LogLevel.Debug => "  Debug   ",
            LogLevel.Info => "  Info    ",
            LogLevel.Warn => "  Warning ",
            _ => "  Error   "
        };

        private static ConsoleColor Color(LogLevel level) => level switch
        {
            LogLevel.Debug => ConsoleColor.DarkGreen,
            LogLevel.Trace or LogLevel.Info => ConsoleColor.Green,
            LogLevel.Warn => ConsoleColor.Yellow,
            _ => ConsoleColor.Red
        };
    }

    // One file per client start, "<local start time>_<process id>_client.log", continued in "..._client.1.log" and so on
    // when it is full. The oldest are deleted, so all clients of a folder together keep about MaxFiles * MaxBytes.
    internal sealed class LogFileAppender : DateAndSizeRollingFileAppender
    {
        internal const int MaxFiles = 10;
        internal const long MaxBytes = 16 * 1024 * 1024;

        private readonly string _name = $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{Environment.ProcessId}_client";

        public LogFileAppender(string directory) : base(directory)
        {
            MaxFileSizeInBytes = MaxBytes;
            Formatter = new LineFormatter();
        }

        protected override string GetFileName(DateOnly date, int number) => number == 0 ? $"{_name}.log" : $"{_name}.{number}.log";

        protected override void FileOpened()
        {
            try
            {
                foreach (FileInfo old in new DirectoryInfo(Directory).GetFiles("*_client*.log").OrderByDescending(f => f.LastWriteTimeUtc).Skip(MaxFiles))
                {
                    try
                    {
                        old.Delete();
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // in use by another client
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        private sealed class LineFormatter : Formatter
        {
            protected override void WriteMessage(LoggedMessage message)
            {
                Write(message.Timestamp);
                Write(" | ");
                Write(LogOutput.Name(message.Level));
                Write(" | ");
                WriteLine(message.Message);
            }
        }
    }
}
