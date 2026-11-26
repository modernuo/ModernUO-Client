using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class ArtRecoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyCapacityEpisodeHoldsAndSettleExpiryCannotReleaseIt(bool enabled)
    {
        var recovery = new ArtRecovery();
        Assert.False(recovery.Observe(enabled, false, 2, ArtFallbackReason.None, 0));
        Assert.Equal(enabled, recovery.Observe(enabled, true, 1, ArtFallbackReason.None, 100));
        Assert.Equal(enabled, recovery.Observe(enabled, false, 1, ArtFallbackReason.None, 1599));
        Assert.Equal(ArtFallbackReason.None, recovery.Reason);
        Assert.Equal(enabled, recovery.Observe(enabled, false, 1, ArtFallbackReason.None, 1600));
        Assert.Equal(enabled ? ArtFallbackReason.GrowthRecoveryTimeout : ArtFallbackReason.None, recovery.Reason);
    }

    [Fact]
    public void SuccessfulRecoveryEndsEpisodeButTerminalFailureIsLatched()
    {
        var recovery = new ArtRecovery();
        Assert.True(recovery.Observe(true, true, 3, ArtFallbackReason.None, 0));
        Assert.False(recovery.Observe(true, false, 0, ArtFallbackReason.None, 1499));
        Assert.False(recovery.Active);
        Assert.True(recovery.Observe(true, false, 0, ArtFallbackReason.GrowthAllocationFailed, 2000));
        Assert.True(recovery.Observe(true, false, 0, ArtFallbackReason.None, 4000));
        Assert.Equal(ArtFallbackReason.GrowthAllocationFailed, recovery.Reason);
    }
}
