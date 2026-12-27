using ClassicUO.Renderer;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class WorldRecoveryTests
{
    [Fact]
    public void RequiredMissBlocksCommitAndDeadlineShowsLoadingUntilComplete()
    {
        var recovery = new WorldRecovery();
        recovery.Begin(10, true);
        Assert.False(recovery.EndAttempt(false, 1509));
        Assert.False(recovery.Loading);
        Assert.False(recovery.EndAttempt(false, 1510));
        Assert.True(recovery.Loading);
        Assert.True(recovery.EndAttempt(true, 1511));
        Assert.False(recovery.Active);
        Assert.False(recovery.Loading);
    }

    [Fact]
    public void NoPreviousFrameAndResizeNeverPresentInvalidPixels()
    {
        var recovery = new WorldRecovery();
        recovery.Begin(0, false);
        Assert.True(recovery.Loading);
        recovery.Resize();
        Assert.False(recovery.EndAttempt(false, 1));
        Assert.True(recovery.Loading);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALostFrameReopensTheAttemptThatWasComplete(bool haveFrame)
    {
        var recovery = new WorldRecovery();
        recovery.Begin(0, haveFrame);
        Assert.True(recovery.EndAttempt(true, 1));
        recovery.Reopen(5000);
        Assert.Equal((true, !haveFrame), (recovery.Active, recovery.Loading));
        Assert.False(recovery.EndAttempt(false, 6499)); // the whole time again
        Assert.Equal(!haveFrame, recovery.Loading);
        Assert.False(recovery.EndAttempt(false, 6500));
        Assert.True(recovery.Loading);
        Assert.True(recovery.EndAttempt(true, 6501));
        Assert.Equal((false, false), (recovery.Active, recovery.Loading));
    }

    [Fact]
    public void TwoFailedAllocationsAreTerminal()
    {
        var recovery = new WorldRecovery();
        recovery.Begin(0, true);
        Assert.True(recovery.AllocationFailed());
        Assert.True(recovery.Loading);
        Assert.False(recovery.AllocationFailed());
        Assert.False(recovery.AllocationFailed());
        recovery.Resize();
        Assert.False(recovery.AllocationFailed());
    }
}
