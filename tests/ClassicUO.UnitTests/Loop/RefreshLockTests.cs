using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Loop;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Loop
{
    // vsync_mailbox: the start of the next frame against the monitor's refresh, and present_rate_multiple
    public class RefreshLockTests
    {
        private const long P = 69_495; // 143.89 Hz in 100 ns ticks

        [Fact]
        public void Next_Start_Is_On_The_Grid_And_Half_To_One_And_A_Half_Intervals_Away()
        {
            const long vblank = 5_000_000, build = 7_000;
            long point = vblank + (long)(P * 0.4) - build;

            // before, around and long after the sampled vblank
            for (long now = vblank - 3 * P; now < vblank + 20 * P; now += 997)
            {
                long next = RefreshLock.NextStart(now, vblank, P, build, 0.4);
                ((next - point) % P).Should().Be(0);
                (next - now).Should().BeGreaterThan(P / 2).And.BeLessThanOrEqualTo(P / 2 + P);
            }
        }

        [Fact]
        public void Next_Start_Exactly_Half_An_Interval_Away_Is_Not_Later()
        {
            long point = 1_000 * P;

            foreach (long n in new long[] { -3, 0, 4 })
            {
                long now = point + n * P - P / 2;
                RefreshLock.NextStart(now, point, P, 0, 0).Should().Be(point + (n + 1) * P);
            }
        }

        [Fact]
        public void A_Late_Wake_Does_Not_Move_The_Grid()
        {
            long start = RefreshLock.NextStart(0, 0, P, 7_000, 0.4);
            long onTime = RefreshLock.NextStart(start, 0, P, 7_000, 0.4);
            RefreshLock.NextStart(start + 3_000, 0, P, 7_000, 0.4).Should().Be(onTime);
            RefreshLock.NextStart(start - 3_000, 0, P, 7_000, 0.4).Should().Be(onTime);
            onTime.Should().Be(start + P);
        }

        [Fact]
        public void Build_Time_Follows_Slow_Frames_Fast_And_Quick_Frames_Slowly()
        {
            RefreshLock.SmoothBuild(0, 700).Should().Be(700);
            (RefreshLock.SmoothBuild(700, 2_700) - 700).Should().BeApproximately(500, 0.001);
            (2_700 - RefreshLock.SmoothBuild(2_700, 700)).Should().BeApproximately(40, 0.001);
        }

        [Theory]
        [InlineData(P, P, 0, true)]
        [InlineData(P, 69_512, 0, true)] // the display mode's 143.86 Hz against the measured 143.8945 Hz
        [InlineData(P, 166_667, 0, false)] // the window on a 60 Hz monitor
        [InlineData(0, P, 0, false)] // DWM gave nothing
        [InlineData(P, 0, 0, false)] // no display rate
        [InlineData(P, P, 20_000_000, false)] // a stale vblank
        public void Clock_Is_Used_Only_When_It_Matches_The_Display(long period, long displayPeriod, long age, bool usable)
        {
            RefreshClock.Usable(50_000_000, 50_000_000 - age, period, displayPeriod, 10_000_000).Should().Be(usable);
        }

        [Theory]
        [InlineData("{}", 1)]
        [InlineData("{\"present_rate_multiple\":3}", 3)]
        [InlineData("{\"present_rate_multiple\":0}", 1)]
        [InlineData("{\"present_rate_multiple\":99}", 4)]
        public void Present_Rate_Multiple_Is_Clamped(string json, int expected)
        {
            JsonSerializer.Deserialize(json, SettingsJsonContext.RealDefault.Settings).PresentRateMultiple.Should().Be(expected);
        }
    }
}
