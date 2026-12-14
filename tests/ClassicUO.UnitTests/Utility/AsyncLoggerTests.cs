using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Utility.Logging;
using Xunit;

namespace ClassicUO.UnitTests.Utility;

public class AsyncLoggerTests
{
    private sealed class RecordingSink : ILogSink
    {
        public readonly List<string> Lines = new();
        public readonly List<int> Threads = new();
        public ManualResetEventSlim Gate;
        public readonly ManualResetEventSlim Entered = new(false);

        public void Write(in LogEntry entry)
        {
            Entered.Set();
            Gate?.Wait();

            lock (Lines)
            {
                Lines.Add(entry.Text);
                Threads.Add(Environment.CurrentManagedThreadId);
            }
        }

        public string[] Snapshot()
        {
            lock (Lines)
            {
                return Lines.ToArray();
            }
        }
    }

    private sealed class CountingSink : ILogSink
    {
        public long Count;

        public void Write(in LogEntry entry) => Interlocked.Increment(ref Count);
    }

    private static Logger Started(ILogSink sink, int capacity)
    {
        var logger = new Logger(sink, capacity) { LogTypes = LogTypes.All };
        logger.Start();

        return logger;
    }

    [Fact]
    public void Full_Queue_Drops_And_Counts_Without_Blocking_The_Caller()
    {
        var sink = new RecordingSink { Gate = new ManualResetEventSlim(false) };
        var logger = Started(sink, 16);

        try
        {
            logger.Message(LogTypes.Info, "held");
            Assert.True(sink.Entered.Wait(5000), "the writer took the first line");

            // the writer is stuck in the sink (a console under a QuickEdit selection); the caller must not wait for it
            // a dedicated thread: a starved thread pool under the parallel suite must not look like a blocked enqueue
            var fill = new Thread(() =>
            {
                for (int i = 0; i < 26; i++)
                {
                    logger.Message(LogTypes.Info, "line " + i);
                }
            });
            fill.Start();

            Assert.True(fill.Join(10000), "logging into a full queue returned");
            Assert.Equal(16, logger.Capacity);
            Assert.Equal(10, logger.Dropped);

            sink.Gate.Set();
            Assert.True(logger.Flush(5000));
            string[] lines = sink.Snapshot();
            Assert.Equal("held", lines[0]);
            Assert.Contains(lines, line => line.StartsWith("[log] 10 lines dropped", StringComparison.Ordinal));
            Assert.Equal(Enumerable.Range(0, 16).Select(i => "line " + i), lines.Where(line => line.StartsWith("line ", StringComparison.Ordinal)));
        }
        finally
        {
            sink.Gate.Set();
            logger.Stop();
        }
    }

    [Fact]
    public void Lines_Keep_Their_Order_Per_Producer()
    {
        var sink = new RecordingSink();
        var logger = Started(sink, 1 << 16);

        try
        {
            const int PER_THREAD = 5000;
            var producers = Enumerable.Range(0, 4).Select(t => Task.Run(() =>
            {
                for (int i = 0; i < PER_THREAD; i++)
                {
                    logger.Message(LogTypes.Info, t + ":" + i);
                }
            })).ToArray();
            Task.WaitAll(producers);
            Assert.True(logger.Flush(10000));
            Assert.Equal(0, logger.Dropped);
            string[] lines = sink.Snapshot();
            Assert.Equal(4 * PER_THREAD, lines.Length);

            for (int t = 0; t < 4; t++)
            {
                string prefix = t + ":";
                Assert.Equal(Enumerable.Range(0, PER_THREAD).Select(i => prefix + i), lines.Where(line => line.StartsWith(prefix, StringComparison.Ordinal)));
            }

            for (int i = 0; i < 100; i++)
            {
                logger.Message(LogTypes.Info, "single " + i);
            }

            Assert.True(logger.Flush(5000));
            Assert.Equal(Enumerable.Range(0, 100).Select(i => "single " + i), sink.Snapshot().Skip(4 * PER_THREAD));
        }
        finally
        {
            logger.Stop();
        }
    }

    [Fact]
    public void Writes_Happen_On_The_Writer_Thread_Not_The_Caller()
    {
        var sink = new RecordingSink();
        var logger = Started(sink, 64);

        try
        {
            logger.Message(LogTypes.Warning, "away");
            Assert.True(logger.Flush(5000));
            Assert.NotEqual(Environment.CurrentManagedThreadId, sink.Threads.Single());
        }
        finally
        {
            logger.Stop();
        }
    }

    [Fact]
    public void Stop_Writes_The_Queued_Lines_First()
    {
        var sink = new RecordingSink { Gate = new ManualResetEventSlim(false) };
        var logger = Started(sink, 4096);
        logger.Message(LogTypes.Info, "first");
        Assert.True(sink.Entered.Wait(5000));

        for (int i = 0; i < 1000; i++)
        {
            logger.Message(LogTypes.Info, "queued " + i);
        }

        sink.Gate.Set();
        Assert.True(logger.Stop());
        Assert.Equal(1001, sink.Snapshot().Length);
        Assert.Equal("queued 999", sink.Snapshot()[^1]);
        Assert.False(logger.IsEnabled(LogTypes.Info));
    }

    [Fact]
    public void Switch_To_Synchronous_Flushes_Then_Writes_On_The_Caller()
    {
        var sink = new RecordingSink();
        var logger = Started(sink, 4096);

        try
        {
            for (int i = 0; i < 500; i++)
            {
                logger.Message(LogTypes.Info, "async " + i);
            }

            Assert.True(logger.SwitchToSynchronous(5000));
            Assert.True(logger.IsSynchronous);
            Assert.Equal(500, sink.Snapshot().Length);

            // a later exit handler's line is written before the call returns
            logger.Message(LogTypes.Error, "exit handler");
            Assert.Equal("exit handler", sink.Snapshot()[^1]);
            Assert.Equal(Environment.CurrentManagedThreadId, sink.Threads[^1]);
            Assert.True(logger.Flush(0));
        }
        finally
        {
            logger.Stop();
        }
    }

    [Fact]
    public void A_Line_Logged_To_An_Idle_Writer_Always_Wakes_It()
    {
        var sink = new CountingSink();
        var logger = Started(sink, 64);

        try
        {
            for (int i = 0; i < 20000; i++)
            {
                // let the writer park on the empty queue, so the next line has to wake it
                if ((i & 63) == 0)
                {
                    Thread.Sleep(0);
                }

                logger.Message(LogTypes.Info, "wake");

                // wait on the sink, not Flush: Flush sets the wake event itself and would hide a lost wakeup
                long deadline = Environment.TickCount64 + 2000;

                while (Interlocked.Read(ref sink.Count) < i + 1)
                {
                    Assert.True(Environment.TickCount64 < deadline, $"line {i} was left in the queue by a parked writer");
                    Thread.Yield();
                }
            }

            Assert.Equal(20000, Interlocked.Read(ref sink.Count));
        }
        finally
        {
            logger.Stop();
        }
    }

    [Fact]
    public void A_Timed_Out_Stop_Or_Switch_Leaves_The_Writer_Running()
    {
        var sink = new RecordingSink { Gate = new ManualResetEventSlim(false) };
        var logger = Started(sink, 64);

        try
        {
            logger.Message(LogTypes.Info, "stuck");
            Assert.True(sink.Entered.Wait(5000));
            Assert.False(logger.SwitchToSynchronous(50));
            Assert.False(logger.IsSynchronous);

            logger.Message(LogTypes.Info, "after switch");
            sink.Gate.Set();
            Assert.True(logger.Flush(5000));
            Assert.Equal(new[] { "stuck", "after switch" }, sink.Snapshot());

            sink.Gate.Reset();
            sink.Entered.Reset();
            logger.Message(LogTypes.Info, "stuck again");
            Assert.True(sink.Entered.Wait(5000));
            Assert.False(logger.Stop());
            sink.Gate.Set();
            logger.Start();
            logger.Message(LogTypes.Info, "after stop");
            Assert.True(logger.Flush(5000));
            Assert.Equal("after stop", sink.Snapshot()[^1]);
        }
        finally
        {
            sink.Gate.Set();
            logger.Stop();
        }
    }

    [Fact]
    public void Flush_Times_Out_On_A_Stalled_Writer()
    {
        var sink = new RecordingSink { Gate = new ManualResetEventSlim(false) };
        var logger = Started(sink, 64);

        try
        {
            logger.Message(LogTypes.Info, "stuck");
            logger.Message(LogTypes.Info, "behind");
            Assert.True(sink.Entered.Wait(5000));
            var watch = Stopwatch.StartNew();
            Assert.False(logger.Flush(50));
            Assert.InRange(watch.ElapsedMilliseconds, 40, 4000);
        }
        finally
        {
            sink.Gate.Set();
            logger.Stop();
        }
    }

    [Fact]
    public void Filtered_Types_Are_Not_Queued()
    {
        var sink = new CountingSink();
        var logger = new Logger(sink, 64) { LogTypes = LogTypes.Error };
        logger.Start();

        try
        {
            logger.Message(LogTypes.Info, "filtered");
            logger.Message(LogTypes.Error, "kept");
            Assert.True(logger.Flush(5000));
            Assert.Equal(1, Interlocked.Read(ref sink.Count));
        }
        finally
        {
            logger.Stop();
        }
    }

    [Fact]
    public void Enqueue_Of_A_Cached_Message_Does_Not_Allocate()
    {
        const string MESSAGE = "cached message";
        var sink = new CountingSink();
        var logger = Started(sink, 1 << 16);

        try
        {
            AllocationAssert.Zero(() => logger.Message(LogTypes.Info, MESSAGE), setup: () => logger.Flush(5000), operationsPerBatch: 100);
            AllocationAssert.Zero(() => logger.NewLine(), setup: () => logger.Flush(5000), operationsPerBatch: 100);
        }
        finally
        {
            logger.Stop();
        }
    }

    [Fact]
    public void Dropping_Into_A_Full_Queue_Does_Not_Allocate()
    {
        var sink = new RecordingSink { Gate = new ManualResetEventSlim(false) };
        var logger = Started(sink, 16);

        try
        {
            logger.Message(LogTypes.Info, "held");
            Assert.True(sink.Entered.Wait(5000));

            for (int i = 0; i < 16; i++)
            {
                logger.Message(LogTypes.Info, "fill");
            }

            AllocationAssert.Zero(() => logger.Message(LogTypes.Info, "dropped"), operationsPerBatch: 100);
            Assert.True(logger.Dropped >= 100);
        }
        finally
        {
            sink.Gate.Set();
            logger.Stop();
        }
    }
}
