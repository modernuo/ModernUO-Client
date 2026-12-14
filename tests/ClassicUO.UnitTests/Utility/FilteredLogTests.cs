using System;
using System.IO;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Utility.Logging;
using Xunit;

namespace ClassicUO.UnitTests.Utility;

[Collection("CachePool")]
public class FilteredLogTests
{
    [Fact]
    public void Filtered_Trace_Does_Not_Evaluate_Or_Allocate_Arguments()
    {
        Log.Stop();
        int calls = 0;
        string Argument() { calls++; return new string('x', 100); }
        try
        {
            Log.Start(LogTypes.Info);
            AllocationAssert.Zero(() => Log.Trace($"filtered {Argument()} {42:000}"));
            AllocationAssert.Zero(() => Log.Trace($"left {Argument()}" + $"right {Argument()}"));
            Assert.Equal(0, calls);
            Log.Resume(LogTypes.Trace);
            Assert.True(Log.IsEnabled(LogTypes.Trace));
            Log.Pause();
            Assert.False(Log.IsEnabled(LogTypes.Trace));
            Log.Trace($"paused {Argument()}");
            Log.Stop();
            Log.Trace($"stopped {Argument()}");
            Assert.Equal(0, calls);
        }
        finally { Log.Stop(); }
    }

    [Fact]
    public void Enabled_Trace_Preserves_Formatting_And_Logger_Lifecycle()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            Log.Stop();
            Log.Start(LogTypes.Trace);
            int calls = 0;
            int Argument() => ++calls;
            Log.Trace($"value {Argument(),4:000} {"text",-6} {12.5:0.0}");
            Assert.Equal(1, calls);
            Assert.True(Log.Flush());
            Assert.Contains("value  001 text   12.5", output.ToString());
            Log.Resume(LogTypes.Info | LogTypes.Warning);
            Assert.True(Log.IsEnabled(LogTypes.Info));
            Assert.True(Log.IsEnabled(LogTypes.Warning));
            Assert.False(Log.IsEnabled(LogTypes.Debug));
            Log.Stop();
            Assert.False(Log.IsEnabled(LogTypes.Info));
        }
        finally { Log.Stop(); Console.SetOut(original); }
    }
}
