using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class ArtRetryPolicyTests
{
    [Fact]
    public void RequiresSustainedCompleteDemandMarginAndBackoff()
    {
        var retry = new ArtRetryPolicy();
        retry.FellBack(0);
        for (int i = 0; i < 119; i++) Assert.False(retry.Observe(8, 10, true, 5000, 0));
        Assert.True(retry.Observe(8, 10, true, 5000, 0));
        retry.FellBack(5000);
        for (int i = 0; i < 120; i++) Assert.False(retry.Observe(8, 10, true, 14999, 0));
        Assert.True(retry.Observe(8, 10, true, 15000, 0));
    }

    [Theory]
    [InlineData(9, true, 0)] // fits, but insufficient margin
    [InlineData(8, false, 0)] // chunks/required look incomplete
    [InlineData(8, true, 1)] // changed facet/season/geometry
    public void SceneOrDemandDiscontinuityResetsConsecutiveFrames(int required, bool complete, int scene)
    {
        var retry = new ArtRetryPolicy();
        retry.FellBack(0);
        for (int i = 0; i < 119; i++) Assert.False(retry.Observe(8, 10, true, 5000, 0));
        Assert.False(retry.Observe(required, 10, complete, 5000, scene));
        Assert.False(retry.Observe(8, 10, true, 5000, 0));
    }

    [Fact]
    public void RepeatedFailuresBackOffToSixtySecondsAndStableRecoveryResetsStrikes()
    {
        var retry = new ArtRetryPolicy();
        for (int i = 0; i < 20; i++) retry.FellBack(100);
        Assert.Equal(60100, retry.NotBeforeMs);
        retry.Recovered(1000);
        retry.FellBack(31000);
        Assert.Equal(36000, retry.NotBeforeMs);
    }

    [Fact]
    public void CannotRetryZeroCapacityAndThresholdUsesIntegerFloor()
    {
        var retry = new ArtRetryPolicy();
        retry.FellBack(0);
        for (int i = 0; i < 200; i++) Assert.False(retry.Observe(0, 0, true, 60000, 0));
        for (int i = 0; i < 200; i++) Assert.False(retry.Observe(5, 6, true, 60000, 0));
        for (int i = 0; i < 119; i++) Assert.False(retry.Observe(4, 6, true, 60000, 0));
        Assert.True(retry.Observe(4, 6, true, 60000, 0));
    }
}
