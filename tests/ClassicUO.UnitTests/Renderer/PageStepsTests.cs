using System;
using System.Reflection;
using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class PageStepsTests
{
    [Theory]
    [InlineData(false, 9, 24, 16)]
    [InlineData(false, 12, 24, 16)]
    [InlineData(false, 13, 24, 16)]
    [InlineData(false, 17, 24, 20)]
    [InlineData(false, 24, 24, 24)]
    [InlineData(false, 25, 24, 24)]
    [InlineData(false, 40, 24, 24)]
    [InlineData(true, 40, 64, 64)]
    [InlineData(true, 51, 128, 64)]
    [InlineData(true, 80, 128, 96)]
    [InlineData(true, 130, 256, 160)]
    public void SettledCapacityMatchesTheReportedMemoryTable(bool animation, int needed, int off, int on)
    {
        foreach (bool steps in new[] { false, true })
        {
            var policy = new GrowthPolicy();
            int capacity = animation ? GrowthPolicy.AnimLayersStart : steps ? GrowthPolicy.ArtStepsStart : GrowthPolicy.ArtLayersStart;
            int max = animation ? GrowthPolicy.AnimLayersMax : GrowthPolicy.ArtLayersMax;
            int step = steps ? animation ? 32 : 4 : 0;
            if (policy.CheckBatch(0, capacity, max, needed, true, 0, step))
                capacity = GrowthPolicy.NextFor(capacity, max, needed, step);
            if (policy.CheckBatch(needed, capacity, max, 0, true, 1, step))
                capacity = GrowthPolicy.NextFor(capacity, max, needed, step);
            Assert.Equal(steps ? on : off, capacity);
        }
    }

    [Theory]
    [InlineData(9, 16)]
    [InlineData(12, 16)]
    [InlineData(13, 16)]
    [InlineData(17, 20)]
    [InlineData(25, 24)]
    [InlineData(40, 24)]
    public void ArtDemandUsesTheSmallestAdmittedStep(int needed, int expected)
    {
        int layers = GrowthPolicy.ArtStepsStart;
        var policy = new GrowthPolicy();
        if (policy.CheckBatch(0, layers, 24, needed, false, 0, 4))
            layers = GrowthPolicy.NextFor(layers, 24, needed, 4);
        Assert.Equal(expected, layers);
    }

    [Theory]
    [InlineData(40, 64)]
    [InlineData(51, 64)]
    [InlineData(80, 96)]
    [InlineData(130, 160)]
    [InlineData(500, 256)]
    public void AnimationBatchCanCrossSeveralStepsInOneReplacement(int needed, int expected)
        => Assert.Equal(expected, GrowthPolicy.NextFor(32, 256, needed, 32));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoSpareLayersGrowImmediatelyButTwelveOfSixteenNeverDoes(bool hold)
    {
        var policy = new GrowthPolicy();
        for (int f = 0; f < 1000; f++)
        {
            Assert.False(policy.CheckBatch(12, 16, 24, 0, hold, f, 4));
            Assert.False(policy.CheckBatch(13, 16, 24, 0, hold, f, 4));
        }
        Assert.True(policy.CheckBatch(14, 16, 24, 0, hold, 1000, 4));
        policy.Grew();
        Assert.False(policy.CheckBatch(14, 20, 24, 1, hold, 1001, 4));
        Assert.True(policy.CheckBatch(18, 20, 24, 0, hold, 1002, 4));
        Assert.False(policy.CheckBatch(24, 24, 24, 40, hold, 1003, 4));
        Assert.False(policy.CheckBatch(29, 32, 256, 0, hold, 1004, 32));
        Assert.True(policy.CheckBatch(30, 32, 256, 0, hold, 1005, 32));
    }

    [Fact]
    public void FailureAllowsAnotherAttemptOnlyAfterThePause()
    {
        var policy = new GrowthPolicy();
        Assert.True(policy.CanRetry(0));
        policy.Failed(20);
        for (int f = 20; f < 140; f++) Assert.False(policy.CanRetry(f));
        Assert.True(policy.CanRetry(140));
        policy.Failed(140);
        Assert.False(policy.CanRetry(259));
        Assert.True(policy.CanRetry(260));
    }

    [Fact]
    public void SwitchDefaultsOffAndRoundTrips()
    {
        Assert.False(new Settings().GpuPageSteps);
        var settings = JsonSerializer.Deserialize<Settings>("{\"gpu_page_steps\":true}");
        Assert.True(settings.GpuPageSteps);
        Assert.Contains("\"gpu_page_steps\":true", JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void PolicySteadyPathDoesNotAllocate()
    {
        var policy = new GrowthPolicy();
        for (int i = 0; i < 10000; i++) policy.CheckBatch(12, 16, 24, 0, false, i, 4);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) policy.CheckBatch(12, 16, 24, 0, false, i, 4);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
