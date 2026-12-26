using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Utility.Logging;
using Xunit;

namespace ClassicUO.UnitTests.Utility;

// ZeroLog has one manager per process: everything that starts the log runs in this collection.
[Collection("CachePool")]
public sealed class LoggerTests : IDisposable
{
    private sealed class Output : StringWriter
    {
        public readonly ManualResetEventSlim Gate = new(true);
        public readonly ManualResetEventSlim Entered = new();
        public int WriterThread;

        public override void WriteLine(ReadOnlySpan<char> text)
        {
            WriterThread = Environment.CurrentManagedThreadId;
            Entered.Set();
            Gate.Wait();
            base.WriteLine(text);
        }

        public string[] Texts => ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(" | ", 3)[2]).ToArray();
    }

    private readonly TextWriter _console = Console.Out;
    private readonly Output _output = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cuo-logger-" + Guid.NewGuid().ToString("N"));
    private Logger _logger;

    public LoggerTests()
    {
        Log.Stop();
        Console.SetOut(_output);
    }

    public void Dispose()
    {
        _output.Gate.Set();
        _logger?.Stop();
        Log.Stop();
        Console.SetOut(_console);

        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private Logger Started(int capacity = 1024, string directory = null)
    {
        _logger = new Logger(directory, capacity) { LogTypes = LogTypes.All };
        _logger.Start();
        Assert.True(_logger.Flush(5000));

        return _logger;
    }

    private enum Shade { Dark = 3 }

    [Fact]
    public void A_Line_Reads_The_Same_As_The_String_CSharp_Makes()
    {
        Log.Start(LogTypes.All);
        int i = -1234567; uint ui = 4000000000; long l = long.MinValue; ulong ul = ulong.MaxValue; short s = -5; ushort us = 65535; byte b = 200; sbyte sb = -7;
        float f = 0.1f; double d = 1.0 / 3; double big = 1e21; bool yes = true; char c = 'é'; string text = "text", none = null; int? empty = null; int? five = 5;
        var shade = Shade.Dark; var unknown = (Shade)9; decimal m = 1.50m; var time = TimeSpan.FromMilliseconds(1234.5); var date = new DateTime(2026, 12, 25, 1, 2, 3);
        object thing = new Version(1, 2, 3); var id = Guid.Empty; nint ptr = 77;

        Log.Info($"{i} {ui} {l} {ul} {s} {us} {b} {sb}");
        Log.Warn($"{f} {d} {big} {yes} {c} {text}[{none}][{empty}]{five}");
        Log.Error($"{shade} {unknown} {m} {time} {date} {thing} {id} {ptr}");
        Log.Trace($"0x{ui:X8} {i:N0} {d:0.00} {f:F3} {l:X} {shade:D} {time:c} {date:yyyy-MM-dd}");
        Log.Info($"[{i,12}] [{text,-8}] [{d,8:0.0}] {{braces}} [{none,3}] {text.AsSpan(1, 2)}");
        Log.Info($"{i}{i}{i}{i}{i}{i} {f} {none} {shade} {d:0.0} {text,6} {yes}{c}"); // more values than are deferred
        Log.Info($"left {i}" + $" right {text}");
        Log.Info("plain");
        Assert.True(Log.Flush(5000));

        Assert.Equal
        (
            new[]
            {
                $"{i} {ui} {l} {ul} {s} {us} {b} {sb}",
                $"{f} {d} {big} {yes} {c} {text}[{none}][{empty}]{five}",
                $"{shade} {unknown} {m} {time} {date} {thing} {id} {ptr}",
                $"0x{ui:X8} {i:N0} {d:0.00} {f:F3} {l:X} {shade:D} {time:c} {date:yyyy-MM-dd}",
                $"[{i,12}] [{text,-8}] [{d,8:0.0}] {{braces}} [{none,3}] {text.AsSpan(1, 2)}",
                $"{i}{i}{i}{i}{i}{i} {f} {none} {shade} {d:0.0} {text,6} {yes}{c}",
                $"left {i} right {text}",
                "plain"
            },
            _output.Texts
        );
    }

    [Fact]
    public void The_Longest_Deferred_Line_Is_Not_Cut()
    {
        Log.Start(LogTypes.All);
        long l = long.MinValue;
        Log.Info($"a{l:N3}b{l:N3}c{l:N3}d{l:N3}e{l:N3}f{l:N3}g{l:N3}h{l:N3}i{l:N3}j{l:N3}k");
        Assert.True(Log.Flush(5000));
        Assert.Equal($"a{l:N3}b{l:N3}c{l:N3}d{l:N3}e{l:N3}f{l:N3}g{l:N3}h{l:N3}i{l:N3}j{l:N3}k", Assert.Single(_output.Texts));
    }

    [Fact]
    public void A_Very_Long_Text_Is_Split_Not_Cut()
    {
        Logger logger = Started();
        string text = string.Concat(Enumerable.Range(0, 9000).Select(n => $"{n:D5}"));
        logger.Message(LogTypes.Error, text);
        Assert.True(logger.Flush(5000));
        Assert.Equal(3, _output.Texts.Length);
        Assert.Equal(text, string.Concat(_output.Texts));
    }

    [Fact]
    public void The_Line_Format_Is_The_One_Scripts_Read()
    {
        Logger logger = Started();
        logger.Message(LogTypes.Trace, "t");
        logger.Message(LogTypes.Info, "i");
        logger.Message(LogTypes.Warning, "w");
        logger.Message(LogTypes.Error, "e");
        Assert.True(logger.Flush(5000));
        string[] lines = _output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Matches(@"^\d\d/\d\d/\d{4} \d\d:\d\d:\d\d \|   Trace    \| t$", lines[0]);
        Assert.EndsWith(" |   Info     | i", lines[1]);
        Assert.EndsWith(" |   Warning  | w", lines[2]);
        Assert.EndsWith(" |   Error    | e", lines[3]);
        Assert.NotEqual(Environment.CurrentManagedThreadId, _output.WriterThread);
    }

    [Fact]
    public void Simple_Values_And_Ready_Strings_Do_Not_Allocate()
    {
        Log.Start(LogTypes.All);
        int i = 5; double d = 2.5; string text = "text"; bool yes = true;
        Action flush = () => Log.Flush(5000);
        AllocationAssert.Zero(() => Log.Info($"item {i} is {text}, {d:0.0} {yes} {i:X4}"), setup: flush, operationsPerBatch: 100);
        AllocationAssert.Zero(() => Log.Warn("ready"), setup: flush, operationsPerBatch: 100);
    }

    [Fact]
    public void Filtered_Levels_Skip_Their_Values()
    {
        Log.Start(LogTypes.Panic);
        int calls = 0;
        string Argument() { calls++; return new string('x', 100); }
        AllocationAssert.Zero(() => Log.Trace($"{Argument()}"));
        AllocationAssert.Zero(() => Log.Info($"{Argument()}"));
        AllocationAssert.Zero(() => Log.Warn($"{Argument()}"));
        AllocationAssert.Zero(() => Log.Error($"{Argument()}"));
        Assert.Equal(0, calls);
        Assert.True(Log.Flush(5000));
        Assert.Empty(_output.Texts);
    }

    [Fact]
    public void The_Writer_Sleeps_When_Idle()
    {
        Logger logger = Started();

        for (int round = 0; round < 20; round++)
        {
            logger.Message(LogTypes.Info, "line");
            Assert.True(logger.Flush(5000));
            Assert.True(SpinWait.SpinUntil(() => logger.IsParked, 5000));
        }

        // asleep, not between two polls
        for (int n = 0; n < 200; n++)
        {
            Assert.True(logger.IsParked);
            Thread.Sleep(1);
        }

        Assert.Equal(20, _output.Texts.Length);
    }

    [Fact]
    public void A_Line_Logged_While_The_Writer_Falls_Asleep_Is_Written()
    {
        Logger logger = Started();
        var random = new Random(1);

        for (int i = 0; i < 20000; i++)
        {
            logger.Message(LogTypes.Info, "x");
            Thread.SpinWait(random.Next(400));

            if (i % 50 == 0)
            {
                Assert.True(SpinWait.SpinUntil(() => logger.IsParked, 5000), "the writer did not catch up on its own");
            }
        }

        Assert.True(logger.Flush(5000));
        Assert.Equal(20000 - logger.Dropped, _output.Texts.Count(t => t == "x"));
    }

    [Fact]
    public void Lines_Keep_Their_Order_Per_Thread()
    {
        Logger logger = Started(1 << 14);
        Parallel.For(0, 4, new ParallelOptions { MaxDegreeOfParallelism = 4 }, p =>
        {
            for (int i = 0; i < 2000; i++)
            {
                logger.Message(LogTypes.Info, $"{p}:{i}");
            }
        });
        Assert.True(logger.Flush(5000));
        Assert.Equal(0, logger.Dropped);

        for (int p = 0; p < 4; p++)
        {
            Assert.Equal(Enumerable.Range(0, 2000).Select(i => $"{p}:{i}"), _output.Texts.Where(t => t.StartsWith($"{p}:")));
        }
    }

    [Fact]
    public void A_Stalled_Console_Drops_And_Counts_Without_Blocking_Or_Allocating()
    {
        Logger logger = Started(16);
        _output.Gate.Reset();
        logger.Message(LogTypes.Info, "held");
        Assert.True(_output.Entered.Wait(5000));

        for (int i = 0; i < 15; i++)
        {
            logger.Message(LogTypes.Info, "kept");
        }

        Assert.Equal(0, logger.Dropped);
        AllocationAssert.Zero(() => logger.Message(LogTypes.Info, "dropped"), operationsPerBatch: 100);
        long dropped = logger.Dropped;
        Assert.True(dropped >= 100);
        var watch = Stopwatch.StartNew();
        Assert.False(logger.Flush(50));
        Assert.InRange(watch.ElapsedMilliseconds, 40, 4000);

        _output.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => logger.IsParked, 5000));
        Assert.Equal(15, _output.Texts.Count(t => t == "kept"));
        Assert.Equal($"[log] {dropped} line(s) dropped: the writer was too far behind ({dropped} in total)", Assert.Single(_output.Texts, t => t.StartsWith("[log]")));
        logger.Message(LogTypes.Info, "after");
        Assert.True(logger.Flush(5000));
        Assert.Equal("after", _output.Texts[^1]);
        Assert.True(SpinWait.SpinUntil(() => logger.IsParked, 5000));
    }

    [Fact]
    public void After_The_Switch_A_Line_Is_Written_When_The_Call_Returns()
    {
        Logger logger = Started(directory: _folder);
        logger.Message(LogTypes.Info, "before");
        Assert.True(logger.SwitchToSynchronous(5000));

        for (int i = 0; i < 50; i++)
        {
            logger.Message(LogTypes.Error, $"crash {i}");
            Assert.Equal($"crash {i}", _output.Texts[^1]);
            Assert.EndsWith($"crash {i}{Environment.NewLine}", FileText());
        }
    }

    [Fact]
    public void Stop_Writes_The_Queued_Lines_And_A_New_Start_Works()
    {
        for (int round = 0; round < 3; round++)
        {
            Logger logger = Started();

            for (int i = 0; i < 100; i++)
            {
                logger.Message(LogTypes.Info, $"{round}:{i}");
            }

            Assert.True(logger.Stop());
            logger.Message(LogTypes.Info, "stopped");
            Assert.Equal(100 * (round + 1), _output.Texts.Length);
        }
    }

    [Fact]
    public void Stop_Gives_Up_On_A_Stalled_Console()
    {
        Logger logger = Started();
        _output.Gate.Reset();
        logger.Message(LogTypes.Info, "stuck");
        Assert.True(_output.Entered.Wait(5000));
        var watch = Stopwatch.StartNew();
        Assert.False(logger.SwitchToSynchronous(50));
        Assert.False(logger.Stop());
        Assert.InRange(watch.ElapsedMilliseconds, 1500, 10000);
        _output.Gate.Set();
        Assert.True(logger.Shutdown.Join(5000));
        Assert.Equal("stuck", Assert.Single(_output.Texts));
    }

    private string[] Files() => Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();

    private string FileText()
    {
        using var stream = new FileStream(Directory.GetFiles(_folder).Single(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        return new StreamReader(stream, Encoding.UTF8).ReadToEnd();
    }

    [Fact]
    public void The_File_Has_The_Lines_Of_The_Console_And_Names_The_Process()
    {
        Logger logger = Started(directory: _folder);
        logger.Message(LogTypes.Info, "naïve ☃");
        logger.Message(LogTypes.Warning, "second");
        Assert.True(logger.Flush(5000));
        Assert.Equal(_output.ToString(), FileText());
        Assert.Matches($@"^\d{{4}}-\d\d-\d\d_\d\d-\d\d-\d\d_{Environment.ProcessId}_client\.log$", Assert.Single(Files()));
    }

    [Fact]
    public void Old_Files_Of_Clients_Are_Deleted_And_Nothing_Else()
    {
        Directory.CreateDirectory(_folder);

        for (int i = 0; i < 15; i++)
        {
            string old = Path.Combine(_folder, $"2026-01-{i + 1:D2}_00-00-00_1_client.log");
            File.WriteAllText(old, "old");
            File.SetLastWriteTimeUtc(old, new DateTime(2026, 1, i + 1, 0, 0, 0, DateTimeKind.Utc));
        }

        string crash = Path.Combine(_folder, "2020-01-01_00-00-00_1_crash.txt");
        File.WriteAllText(crash, "crash");
        File.SetLastWriteTimeUtc(crash, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Logger logger = Started(directory: _folder);
        logger.Message(LogTypes.Info, "new");
        Assert.True(logger.Flush(5000));
        string[] files = Files();
        Assert.Equal(LogFileAppender.MaxFiles, files.Count(f => f.EndsWith("_client.log")));
        Assert.Contains("2026-01-15_00-00-00_1_client.log", files);
        Assert.DoesNotContain("2026-01-06_00-00-00_1_client.log", files);
        Assert.Contains("2020-01-01_00-00-00_1_crash.txt", files);
    }

    [Fact]
    public void A_Full_File_Is_Continued_In_The_Next()
    {
        Logger logger = Started(directory: _folder);
        string line = new string('x', 15000);

        for (long bytes = 0; bytes <= LogFileAppender.MaxBytes; bytes += line.Length)
        {
            logger.Message(LogTypes.Info, line);

            if (logger.Submitted % 500 == 0)
            {
                Assert.True(logger.Flush(10000));
            }
        }

        logger.Message(LogTypes.Info, "last");
        Assert.True(logger.Flush(10000));
        Assert.Equal(0, logger.Dropped);
        string[] files = Files();
        Assert.Equal(2, files.Length);
        Assert.Single(files, f => f.EndsWith("_client.1.log"));
        Assert.All(files, f => Assert.True(new FileInfo(Path.Combine(_folder, f)).Length < LogFileAppender.MaxBytes + 20000));
    }

    [Fact]
    public void A_Folder_That_Cannot_Be_Written_Leaves_The_Console()
    {
        File.WriteAllText(_folder, "a file where the folder should be");

        try
        {
            Logger logger = Started(directory: _folder);
            logger.Message(LogTypes.Info, "one");
            logger.Message(LogTypes.Info, "two");
            Assert.True(logger.Flush(5000));
            Assert.Equal(new[] { "one", "two" }, _output.Texts);
        }
        finally
        {
            File.Delete(_folder);
        }
    }
}
