using System.Diagnostics;
using ClassicUO.Configuration;
using ClassicUO.UnitTests.TestSupport;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

[Collection("CachePool")]
public class PerformanceLogTests
{
    private static long Ticks(double ms) => (long) (ms * Stopwatch.Frequency / 1000);

    [Fact]
    public void Off_By_Default() => Assert.False(new Settings().PerformanceLog);

    [Fact]
    public void Default_Settings_Name_Nothing() => Assert.Equal("none", PerformanceLog.ChangedSettings(new Settings()));

    [Fact]
    public void Changed_Switches_Are_Named_And_Private_Ones_Are_Not()
    {
        const string secret = "secret-text";
        var settings = new Settings
        {
            PerformanceLog = true, OwnWindow = true, GraphicsBackend = "sdlgpu",
            Username = secret, Password = secret, IP = secret, Port = 4321, LastServerName = secret, LastServerNum = 77,
            UltimaOnlineDirectory = secret, ProfilesPath = secret, PackDirectory = secret, OverrideFile = secret, WindowDisplay = secret, PackKeys = [secret]
        };

        string text = PerformanceLog.ChangedSettings(settings);

        Assert.Contains("own_window=true", text);
        Assert.Contains("graphics_backend=\"sdlgpu\"", text);
        Assert.DoesNotContain(secret, text);
        Assert.DoesNotContain("4321", text);
        Assert.DoesNotContain("77", text);
    }

    [Fact]
    public void Percentiles_Round_Up_To_A_Step_And_The_Longest_Is_Exact()
    {
        var times = new PerformanceLog.FrameTimes();
        Assert.Equal("none", times.Text());

        for (int i = 0; i < 98; i++)
        {
            times.Add(Ticks(2.1));
        }

        times.Add(Ticks(20.1));
        times.Add(Ticks(400));

        Assert.Equal(100, times.Count);
        Assert.Equal(2.25, times.Percentile(0.5));
        Assert.Equal(20.25, times.Percentile(0.99));
        Assert.Equal(400, times.Percentile(1), 1);

        times.Clear();
        Assert.Equal(0, times.Count);
    }

    [Fact]
    public void A_Frame_Allocates_Nothing()
    {
        var times = new PerformanceLog.FrameTimes();
        AllocationAssert.Zero(() => times.Add(Ticks(3)), operationsPerBatch: 100);
    }
}
