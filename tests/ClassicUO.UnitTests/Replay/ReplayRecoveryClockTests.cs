#if CUO_DEVTOOLS
using System;
using System.Reflection;
using System.Threading;
using ClassicUO.Game.Scenes;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed class ReplayRecoveryClockTests
{
    [Theory]
    [InlineData(ReplayClockMode.Capture)]
    [InlineData(ReplayClockMode.Replay)]
    public void RecoveryPolicyReadsOnlyTheLatchedBoundary(ReplayClockMode mode)
    {
        using var clock = new ReplayClock(ReplayClockTests.Header(), mode);
        clock.Latch(1234567);
        var controller = typeof(GameController).GetProperty("ArtClockMs", BindingFlags.Static | BindingFlags.NonPublic);
        var scene = typeof(GameScene).GetProperty("ArtNowMs", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.Equal(1234L, controller.GetValue(null));
        Assert.Equal(1234L, scene.GetValue(null));
        Thread.Sleep(15);
        Assert.Equal(1234L, controller.GetValue(null));
        Assert.Equal(1234L, scene.GetValue(null));
        var pages = typeof(Uo.Render.PageResidency).GetProperty("RecoveryClockMs", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(pages);
        Assert.Equal(1234L, pages.GetValue(null));
    }
}
#endif
