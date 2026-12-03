using System.IO;
using ClassicUO.Loop;
using ClassicUO.UnitTests.Ecs;
using Xunit;

namespace ClassicUO.UnitTests.Loop;

// The manual FPS cap must pace the same with FrameStats (CUO_FRAMESTATS=1) on or off: a measuring tool that uncaps the frame
// rate measures a different client (prog1201 continuation 5: fps 60 runs drew hundreds of frames per second).
public class FrameDelayTests
{
    [Fact]
    public void SetRefreshRateDoesNotConsultFrameStats()
    {
        string root = WriteSiteScanner.FindRepoRoot();
        string source = WriteSiteScanner.StripCommentsAndStrings(
            File.ReadAllText(Path.Combine(root, "src", "ClassicUO.Client", "GameController.cs")));
        int start = source.IndexOf("public void SetRefreshRate(");
        Assert.True(start >= 0, "SetRefreshRate not found");
        int end = source.IndexOf("private void SetWindowPosition(", start);
        Assert.True(end > start, "end of SetRefreshRate not found");
        string body = source.Substring(start, end - start);

        Assert.DoesNotContain("FrameStats", body);
        Assert.DoesNotContain("Diagnostics", body);
    }

    [Theory]
    [InlineData(0, 0f)]
    [InlineData(-5, 0f)]
    [InlineData(12, 80f)]
    [InlineData(30, 1000f / 30)]
    [InlineData(60, 1000f / 60)]
    [InlineData(1000, 1f)]
    public void FrameDelayDependsOnTheRateOnly(int rate, float expected)
    {
        Assert.Equal(expected, LoopTiming.FrameDelayMs(rate));
    }

    [Fact]
    public void CappedRateLimitsEventLoopDraws()
    {
        // fps 60 on the event loop's accumulator: about 60 draws in a simulated second of 1 ms ticks, never hundreds
        double interval = LoopTiming.FrameDelayMs(60), total = 0;
        int draws = 0;

        for (int ms = 0; ms < 1000; ms++)
        {
            total += 1;

            if (LoopTiming.DrawDue(total, interval, out double carried))
            {
                total = carried;
                draws++;
            }
        }

        Assert.InRange(draws, 58, 62);
    }
}
