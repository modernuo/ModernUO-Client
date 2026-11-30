// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using Uo.Replay;

namespace ClassicUO.Replay;

internal sealed class ReplayVisualControls : IDisposable
{
    internal static ReplayVisualControls Active { get; private set; }
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly bool _previousMobile = AnimFreeze.On, _previousEffects = AnimFreeze.Effects;
    private readonly ReplayClientActions _actions;
    private bool _disposed, _haveFrame, _fadeObserved;
    private bool _hasFade;
    private ulong _fadeStart, _fadeDuration;
    internal World World { get; }
    internal ulong Frame { get; private set; }
    internal ReplayFreezePolicy Freeze { get; private set; }
    internal bool Held { get; private set; }
    internal bool Ready { get; private set; }
    internal bool Skipped { get; private set; }
    internal bool StaticsFrozen => (Freeze & ReplayFreezePolicy.Statics) != 0;

    internal ReplayVisualControls(World world, ReplayClientActions actions = null, ReplayFreezePolicy freeze = ReplayFreezePolicy.None)
    {
        ReplayAdmission.Require(Active == null, "one visual history owner required");
        World = world; _actions = actions; Freeze = freeze;
        AnimFreeze.On = (freeze & ReplayFreezePolicy.Mobiles) != 0;
        AnimFreeze.Effects = (freeze & ReplayFreezePolicy.Effects) != 0;
        Active = this;
    }

    internal void BeginFrame(ulong frame)
    {
        RequireActive();
        ReplayAdmission.Require(!_haveFrame || frame > Frame, "visual frame order");
        Frame = frame; _haveFrame = true;
        Held = Ready = Skipped = _fadeObserved = false;
    }

    internal void Apply(in ReplayVisualControl control)
    {
        RequireActive();
        if (control.Kind is ReplayVisualKind.FreezeMobiles or ReplayVisualKind.FreezeStatics or ReplayVisualKind.FreezeEffects)
        {
            ReplayAdmission.Require(control.Serial == 0 && control.Generation == 0 && control.Flags == 0 && control.A <= 1 && control.B == 0, "global freeze schema");
            var bit = control.Kind == ReplayVisualKind.FreezeMobiles ? ReplayFreezePolicy.Mobiles :
                control.Kind == ReplayVisualKind.FreezeStatics ? ReplayFreezePolicy.Statics : ReplayFreezePolicy.Effects;
            Freeze = control.A == 0 ? Freeze & ~bit : Freeze | bit;
            AnimFreeze.On = (Freeze & ReplayFreezePolicy.Mobiles) != 0;
            AnimFreeze.Effects = (Freeze & ReplayFreezePolicy.Effects) != 0;
            return;
        }
        ReplayAdmission.Require(World != null, "visual control requires a world");
        switch (control.Kind)
        {
            case ReplayVisualKind.IdlePolicy:
                ReplayAdmission.Require(control.Serial == 0 && control.Generation == 0 && control.Flags == 0 && control.A <= 1 && control.B == 0,
                    "idle-on-spawn policy schema");
                Settings.GlobalSettings.IdleOnSpawn = control.A != 0;
                break;
            case ReplayVisualKind.FixturePose:
                var mobile = World.FindMobile(control.Serial);
                ReplayAdmission.Require(mobile != null && _actions != null && _actions.GenerationOf(mobile) == control.Generation &&
                    control.Flags <= 7 && control.A <= byte.MaxValue && control.B <= byte.MaxValue, "fixture mobile pose identity/schema");
                World.Writer.SetMobileDirection(mobile, (Direction)control.Flags);
                World.Writer.AnimateMobile(mobile, (byte)control.A, frame: (int)control.B, hold: true);
                break;
            case ReplayVisualKind.Season:
                ReplayAdmission.Require(control.Serial == 0 && control.Generation == 0 && control.Flags == 0 && control.A <= 4 && control.B == 0, "season schema");
                World.UpdateSeasonGraphics((Season)control.A);
                break;
            case ReplayVisualKind.Light:
                ReplayAdmission.Require(control.Serial == 0 && control.Generation == 0 && control.Flags == 0 && control.A <= 31 && control.B <= 31, "light schema");
                World.Light.RealOverall = World.Light.Overall = (int)control.A;
                World.Light.RealPersonal = World.Light.Personal = (int)control.B;
                break;
            default: throw new System.IO.InvalidDataException("UNSUPPORTED_INPUT: visual control");
        }
    }

    internal void Observe(in ReplayEvent e)
    {
        RequireActive();
        ReplayAdmission.Require(_haveFrame && e.FrameId == Frame && e.Kind == ReplayEventKind.PresentationDecision, "presentation frame");
        var decision = e.Presentation;
        switch (decision.Kind)
        {
            case ReplayPresentationKind.SemanticReady:
                ReplayAdmission.Require(!Ready, "duplicate semantic-ready observation"); Ready = true; break;
            case ReplayPresentationKind.HeldFrame:
                ReplayAdmission.Require(!Held, "duplicate held observation"); Held = true; break;
            case ReplayPresentationKind.SkippedDraw:
                ReplayAdmission.Require(!Skipped, "duplicate skipped observation"); Skipped = true; break;
            case ReplayPresentationKind.FadeStart:
                ReplayAdmission.Require(!_fadeObserved, "duplicate fade-start observation");
                _fadeObserved = _hasFade = true; _fadeStart = e.TimeUs; _fadeDuration = decision.DurationUs;
                break;
            default: throw new System.IO.InvalidDataException("UNSUPPORTED_INPUT: presentation decision");
        }
    }

    internal float FadeAt(ulong timeUs)
    {
        RequireActive();
        return !_hasFade || _fadeDuration == 0 ? 1f : timeUs <= _fadeStart ? 0f :
            (float)Math.Clamp((timeUs - _fadeStart) / (double)_fadeDuration, 0, 1);
    }

    internal void RequireDraw(in ReplaySchedule schedule, bool exact)
    {
        RequireActive();
        if (exact) ReplayAdmission.Require(Ready && Skipped == schedule.Skipped, "missing/inconsistent semantic-ready/skipped observation");
    }

    internal void RequireBackendOutcome(bool held, bool complete)
    {
        RequireActive();
        if (held != Held || !Held && !complete)
            throw new System.IO.InvalidDataException("INCOMPLETE: backend did not produce the recorded presentation decision");
    }

    internal void SkipDraw(ulong elapsedUs)
    {
        RequireActive();
        if (_hasFade) _fadeStart = checked(_fadeStart + elapsedUs);
    }

    internal void WriteReplayState(ReplayCanonicalBuffer bytes)
    {
        RequireActive();
        bytes.Value((byte)Freeze); bytes.Value(Frame); bytes.Value(Held); bytes.Value(Ready); bytes.Value(Skipped);
        bytes.Value(_hasFade); bytes.Value(_fadeStart); bytes.Value(_fadeDuration);
    }

    private void RequireActive()
    {
        if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Visual history requires the mutation thread");
        if (_disposed || Active != this) throw new ObjectDisposedException(nameof(ReplayVisualControls));
    }

    public void Dispose()
    {
        if (_disposed) return;
        RequireActive(); Active = null; _disposed = true;
        AnimFreeze.On = _previousMobile; AnimFreeze.Effects = _previousEffects;
    }
}
#endif
