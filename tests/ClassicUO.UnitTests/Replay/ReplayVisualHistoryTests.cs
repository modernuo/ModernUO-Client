#if CUO_DEVTOOLS
using System;
using System.IO;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplaySessionTests
{
    [Fact]
    public void AnimationAndEffectsFreezeSeparately()
    {
        using var fixture = new SessionFixture();
        var header = HostHeader();
        using var clock = new ReplayClock(header, ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true }); host.Begin(header);
        host.Dispatch(EntryPacket(), 1);
        using var visual = new ReplayVisualControls(host.World);
        var effect = new LightningEffect(host.World, host.World.Effects, 1, 100, 120, 0, 0);
        host.World.Effects.Add(effect);
        Assert.False(Records.IsNull(effect.EcsEntity));
        SetFreeze(visual, ReplayVisualKind.FreezeMobiles, true);
        Assert.True(AnimFreeze.On); Assert.False(AnimFreeze.Effects);
        clock.Latch(1000000); host.World.Effects.Update();
        Assert.True(effect.IsDestroyed);
        var second = new LightningEffect(host.World, host.World.Effects, 1, 100, 120, 0, 0);
        host.World.Effects.Add(second);
        SetFreeze(visual, ReplayVisualKind.FreezeMobiles, false);
        SetFreeze(visual, ReplayVisualKind.FreezeEffects, true);
        Assert.False(AnimFreeze.On); Assert.True(AnimFreeze.Effects);
        clock.Latch(2000000); host.World.Effects.Update();
        Assert.False(second.IsDestroyed);
        SetFreeze(visual, ReplayVisualKind.FreezeEffects, false);
        host.World.Effects.Update();
        Assert.True(second.IsDestroyed);
    }

    [Fact]
    public void PresentationHistoryRetainsHeldFadeAndSkippedDecisions()
    {
        using var history = new ReplayVisualControls(null);
        history.BeginFrame(1);
        Observe(history, ReplayPresentationKind.HeldFrame, 1000, 0);
        Observe(history, ReplayPresentationKind.SemanticReady, 1000, 0);
        Assert.True(history.Held);
        history.BeginFrame(2);
        Observe(history, ReplayPresentationKind.FadeStart, 2000, 10000);
        Observe(history, ReplayPresentationKind.SemanticReady, 2000, 0);
        Assert.False(history.Held);
        Assert.Equal(0f, history.FadeAt(2000));
        Assert.Equal(0f, history.FadeAt(1000));
        Assert.Equal(.5f, history.FadeAt(7000));
        Assert.Equal(1f, history.FadeAt(12000));
        history.BeginFrame(3);
        Observe(history, ReplayPresentationKind.SkippedDraw, 13000, 0);
        Observe(history, ReplayPresentationKind.SemanticReady, 13000, 0);
        history.RequireDraw(new(13000, 1000, 0, 3, 1000, true), true);
        Assert.Throws<InvalidDataException>(() => history.RequireDraw(new(13000, 1000, 0, 3, 1000, false), true));
    }

    [Fact]
    public void RecordedPresentationRejectsUnexpectedBackendHoldAndMissingWorld()
    {
        using var history = new ReplayVisualControls(null); history.BeginFrame(1);
        history.RequireBackendOutcome(false, true);
        Assert.Throws<InvalidDataException>(() => history.RequireBackendOutcome(true, true));
        Assert.Throws<InvalidDataException>(() => history.RequireBackendOutcome(false, false));
        Observe(history, ReplayPresentationKind.HeldFrame, 1000, 0);
        history.RequireBackendOutcome(true, false);
        Assert.Throws<InvalidDataException>(() => history.RequireBackendOutcome(false, true));
    }

    [Fact]
    public void SkippedDrawPausesRecordedFadeWithoutInventingAWorldDraw()
    {
        using var history = new ReplayVisualControls(null); history.BeginFrame(1);
        Observe(history, ReplayPresentationKind.FadeStart, 1000, 10000);
        Assert.Equal(.2f, history.FadeAt(3000));
        history.SkipDraw(5000);
        Assert.Equal(.2f, history.FadeAt(8000));
    }

    [Fact]
    public void PresentationRejectsMissingAndRepeatedObservations()
    {
        using var history = new ReplayVisualControls(null); history.BeginFrame(1);
        Assert.Throws<InvalidDataException>(() => history.RequireDraw(new(1, 1, 0, 1, 1, false), true));
        Observe(history, ReplayPresentationKind.SemanticReady, 1, 0);
        Assert.Throws<InvalidDataException>(() => Observe(history, ReplayPresentationKind.SemanticReady, 1, 0));
    }

    private static void SetFreeze(ReplayVisualControls visual, ReplayVisualKind kind, bool freeze) =>
        visual.Apply(new(kind, 0, 0, 0, freeze ? 1UL : 0UL, 0));

    private static void Observe(ReplayVisualControls visual, ReplayPresentationKind kind, ulong time, ulong duration)
    {
        Span<byte> bytes = stackalloc byte[24];
        int n = ReplayPayloads.Presentation(bytes, kind, 0, 0, duration);
        visual.Observe(new ReplayEvent(ReplayEventKind.PresentationDecision, 10, time, visual.Frame, ReplayPhase.Draw, bytes[..n]));
    }
}
#endif
