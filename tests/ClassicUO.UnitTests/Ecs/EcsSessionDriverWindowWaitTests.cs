using System;
using System.Diagnostics;
using System.Reflection;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Loop;
using Xunit;

namespace ClassicUO.UnitTests.Ecs;

[Collection(nameof(TimeTicksCollection))]
public class EcsSessionDriverWindowWaitTests
{
    private static readonly Type DriverType = typeof(FrameStats).Assembly.GetType("ClassicUO.Game.EcsSessionDriver");
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;

    private sealed class Driver : IDisposable
    {
        private readonly object _driver;
        private readonly World _world = new World();
        private readonly PlayerMobile _player;
        public Driver(params string[] lines)
        {
            _player = new PlayerMobile(_world, 1);
            _driver = DriverType.GetMethod("FromLines", Static).Invoke(null, new object[] { lines });
        }
        public int Pc => (int)DriverType.GetProperty("ProgramCounter", Instance).GetValue(_driver);
        public uint WaitUntil => (uint)DriverType.GetField("_waitUntil", Instance).GetValue(_driver);
        public void Elapsed(double seconds) => DriverType.GetField("_windowWaitStarted", Instance).SetValue(_driver,
            Stopwatch.GetTimestamp() - (long)(seconds * Stopwatch.Frequency));
        public Func<Func<string, bool>, bool> StepDelegate => DriverType.GetMethod("Step", Instance).CreateDelegate<Func<Func<string, bool>, bool>>(_driver);
        public Action UpdateDelegate
        {
            get
            {
                var update = DriverType.GetMethod("Update", Instance).CreateDelegate<Action<World>>(_driver);
                return () => update(_world);
            }
        }
        public Action DueDelegate => DriverType.GetMethod("NoteLoopDue", Instance).CreateDelegate<Action>(_driver);
        public void NoteLoopDue() => DriverType.GetMethod("NoteLoopDue", Instance).Invoke(_driver, null);
        public bool Execute(string line)
        {
            try
            {
                return (bool)DriverType.GetMethod("Execute", Instance).Invoke(_driver, new object[] { _world, _player, line });
            }
            catch (TargetInvocationException e)
            {
                throw e.InnerException!;
            }
        }
        public bool Step()
        {
            try
            {
                return (bool)DriverType.GetMethod("Step", Instance).Invoke(_driver, new object[] { (Func<string, bool>)Execute });
            }
            catch (TargetInvocationException e)
            {
                throw e.InnerException!;
            }
        }
        public void Dispose() => DriverType.GetMethod("ReleaseMouse", Instance).Invoke(_driver, null);
    }

    private static void Report(string tag, double seconds)
    {
        // The opt-in FrameStats run exercises serialization too; ordinary unit runs only need the completion signal.
        if (!FrameStats.On)
        {
            var reported = (Action<string, double>)typeof(FrameStats).GetField("WindowReported", Static)?.GetValue(null);
            reported?.Invoke(tag, seconds);
            return;
        }
        FrameStats.StartWindow(tag);
        typeof(FrameStats).GetField("_count", Static).SetValue(null, 1);
        typeof(FrameStats).GetField("_windowStart", Static).SetValue(null, Stopwatch.GetTimestamp() - (long)(seconds * Stopwatch.Frequency));
        FrameStats.StopWindow();
    }

    [Fact]
    public void Command_And_Notification_Are_Contained_In_The_DevTools_Variant()
    {
#if CUO_DEVTOOLS
        Assert.NotNull(DriverType);
        Assert.NotNull(typeof(FrameStats).GetEvent("WindowReported", Static));
#else
        Assert.Null(DriverType);
        Assert.Null(typeof(FrameStats).GetEvent("WindowReported", Static));
#endif
    }

    [Fact]
    public void No_Reports_Timeout_And_A_Completed_Wait_Survives_A_Delayed_Update()
    {
        if (DriverType == null) return;
        using (var driver = new Driver("waitwindows missing 1 4.9 25", "wait 1"))
        {
            driver.Step();
            driver.Elapsed(26);
            var error = Assert.Throws<TimeoutException>(() => driver.Step());
            Assert.Contains("completed=0/1", error.Message);
            Assert.Null(typeof(FrameStats).GetField("WindowReported", Static).GetValue(null));
        }
        using (var driver = new Driver("waitwindows art 1 4.9 25", "wait 1"))
        {
            driver.Step();
            Report("art", 4.9);
            driver.Elapsed(26);
            Assert.True(driver.Step());
            Assert.Equal(2, driver.Pc);
        }
    }

    [Fact]
    public void Wait_Holds_The_Line_Until_Three_Matching_Complete_Reports()
    {
        if (DriverType == null) return;
        uint saved = Time.Ticks;
        try
        {
            Time.Ticks = 1000;
            Report("art", 5.1); // Earlier reports do not satisfy a new wait.
            using var driver = new Driver("waitwindows art 3 4.9 25", "wait 1");
            Assert.True(driver.Step());
            Assert.Equal(0, driver.Pc);
            Report("other", 5.1);
            Report("Art", 5.1);
            Report("art", 5.049);
            Report("art", 5.128);
            Report("art", 4.442);
            Assert.True(driver.Step());
            Assert.Equal(0, driver.Pc);
            Time.Ticks += 16000;
            Report("art", 5.01);
            Assert.True(driver.Step());
            Assert.Equal(2, driver.Pc);
        }
        finally
        {
            Time.Ticks = saved;
        }
    }

    [Fact]
    public void Timeout_Aborts_Without_Running_The_Next_Line_Including_A_Late_Report()
    {
        if (DriverType == null) return;
        uint saved = Time.Ticks;
        try
        {
            Time.Ticks = uint.MaxValue - 1000;
            using var driver = new Driver("waitwindows land 1 4.9 25", "wait 1");
            Assert.True(driver.Step());
            Time.Ticks = unchecked(Time.Ticks + 1999);
            Assert.True(driver.Step());
            Assert.Equal(0, driver.Pc);
            driver.Elapsed(26);
            Report("land", 5.1);
            var error = Assert.Throws<TimeoutException>(() => driver.Step());
            Assert.Contains("DRIVER_WAITWINDOWS_TIMEOUT", error.Message);
            Assert.Equal(2, driver.Pc);
            Assert.False(driver.Step());
        }
        finally
        {
            Time.Ticks = saved;
        }
    }

    [Theory]
    [InlineData("waitwindows art 0 4.9 25")]
    [InlineData("waitwindows art 3 NaN 25")]
    [InlineData("waitwindows art 3 4.9 Infinity")]
    [InlineData("waitwindows art 3 4.9 -1")]
    [InlineData("waitwindows art 3 4.9 0")]
    [InlineData("waitwindows art 3 4.9 999999999999")]
    [InlineData("waitwindows art 2147483648 4.9 25")]
    [InlineData("waitwindows art 3 0 25")]
    [InlineData("waitwindows art 3 -1 25")]
    [InlineData("waitwindows art 3 4.9")]
    public void Invalid_Arguments_Fail_Loudly(string line)
    {
        if (DriverType == null) return;
        using var driver = new Driver(line);
        Assert.Throws<ArgumentException>(() => driver.Step());
    }

    [Fact]
    public void Pending_Wait_Preserves_Idle_Waiting_And_Completion_Wakes_The_Driver()
    {
        if (DriverType == null) return;
        using var driver = new Driver("waitwindows art 1 4.9 25");
        try
        {
            driver.Step();
            LoopDue.Begin();
            driver.NoteLoopDue();
            Assert.Equal(LoopDueSource.None, LoopDue.Busy);
            Assert.InRange(LoopDue.NextTick, (long)Time.Ticks, (long)Time.Ticks + 25000);
            driver.Elapsed(26);
            LoopDue.Begin();
            driver.NoteLoopDue();
            Assert.Equal(LoopDueSource.Driver, LoopDue.Busy);
        }
        finally
        {
            LoopDue.Begin();
        }

        using var completed = new Driver("waitwindows art 1 4.9 25");
        try
        {
            completed.Step();
            Report("art", 5.1);
            LoopDue.Begin();
            completed.NoteLoopDue();
            Assert.Equal(LoopDueSource.Driver, LoopDue.Busy);
        }
        finally
        {
            LoopDue.Begin();
        }
    }

    [Fact]
    public void Waiting_Updates_Allocate_Nothing_And_Detach_Releases_The_Observer()
    {
        if (DriverType == null) return;
        using var driver = new Driver("waitwindows art 3 4.9 25");
        driver.Step();
        var step = driver.StepDelegate;
        var update = driver.UpdateDelegate;
        var due = driver.DueDelegate;
        Func<string, bool> unexpected = _ => throw new Exception("Waiting must not dispatch script lines");
        try
        {
            for (int i = 0; i < 100; i++)
            {
                step(unexpected);
                update();
                due();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < 1000; i++)
            {
                step(unexpected);
                update();
                due();
            }

            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        finally
        {
            LoopDue.Begin();
        }
        driver.Dispose();
        Assert.Null(typeof(FrameStats).GetField("WindowReported", Static).GetValue(null));
    }

    [Fact]
    public void A_New_Wait_Requires_New_Reports_And_Unsubscribes_On_Success()
    {
        if (DriverType == null) return;
        using var driver = new Driver("waitwindows art 1 4.9 25", "waitwindows art 1 4.9 25");
        driver.Step();
        Report("art", 5.1);
        Assert.True(driver.Step());
        Assert.Equal(1, driver.Pc);
        Assert.True(driver.Step());
        Assert.Equal(1, driver.Pc);
        Report("art", 5.1);
        Assert.False(driver.Step());
        Assert.Equal(2, driver.Pc);
        Assert.Null(typeof(FrameStats).GetField("WindowReported", Static).GetValue(null));
    }

    [Fact]
    public void Existing_Wait_And_Window_Still_Yield_And_Start_Stop_As_Before()
    {
        if (DriverType == null) return;
        using var driver = new Driver("wait 1");
        uint expected = Time.Ticks + 1000;
        Assert.True(driver.Step());
        Assert.Equal(expected, driver.WaitUntil);
        Assert.Equal(1, driver.Pc);
        if (!FrameStats.On) return;
        Assert.False(driver.Execute("window art"));
        Assert.True(FrameStats.Recording);
        Assert.False(driver.Execute("window stop"));
        Assert.False(FrameStats.Recording);
    }
}
