using System;
using System.Reflection;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public sealed class LandReadyReleaseTests
{
    [Fact]
    public void ExternalPublicationVetoDoesNotInventAPresentedFrameAfterResize()
    {
        var gate = new WorldSettleGate();
        var pass = new object();
        gate.Begin(0, pass, 0, 0, 0, true); gate.End(true);
        gate.Begin(16, pass, 0, 0, 0, true); gate.End(true);
        long presented = gate.Stats.Presented;
        Assert.False(gate.Begin(32, pass, 0, 0, 0, false));
        gate.End(false, true);
        Assert.Equal(presented, gate.Stats.Presented);
        Assert.True(gate.Holding);
        Assert.Equal(0f, gate.Fade);
        gate.Begin(48, pass, 0, 0, 0, true); gate.End(true);
        Assert.Equal(presented + 1, gate.Stats.Presented);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APreviousLandHoldSnapsAlphasOnLiveAndReplayRelease(bool replay)
    {
        bool snap = GameScene.SnapPublicationAlphas(true, false, replay, false);
        Assert.True(snap);
    }

    [Fact]
    public void NewlySizedTargetsStayLoadingUntilAPublishedWorldLightPairExists()
    {
        var targets = new RenderTargets { HasCompleteWorld = false, WorldLoading = false, WorldFade = 1f };
        GameScene.PreserveCompleteWorld(targets, true, true);
        Assert.True(targets.WorldLoading);
        Assert.Equal(0f, targets.WorldFade);
        targets.HasCompleteWorld = true; targets.WorldLoading = false; targets.WorldFade = 1f;
        GameScene.PreserveCompleteWorld(targets, true, false);
        Assert.False(targets.WorldLoading);
        Assert.Equal(1f, targets.WorldFade);
        GameScene.PreserveCompleteWorld(targets, true, true);
        Assert.False(targets.WorldLoading);
        Assert.Equal(1f, targets.WorldFade);
    }
}
