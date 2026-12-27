using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using ClassicUO.Utility;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal partial class GameScene
{
    private readonly WorldRecovery _artCompatibility = new() { DeadlineMs = ArtAllowance.RecoveryDeadlineMs };
    private RenderedText _compatibilityLoadingText;
    private RenderTargets _artTargets;
    private int _artTargetsVersion;
    private bool _artRetryCommitWaits, _artCompatibilityCommitWaits; // until EndWorldFrame
    private bool _hadWorldFrame = true; // the settle gate had one before this frame
#if CUO_DEVTOOLS
    private long _deviceCompatibilitySince;
    private bool _deviceRetryAdmissionReleased, _deviceCompatibilityReleased;
    internal bool DiagnosticArtCompatibilityActive => _artCompatibility.Active;
#endif

    internal void BeginArtCompatibility(RenderTargets targets, ArtFallbackReason reason, bool notice = true)
    {
#if CUO_DEVTOOLS
        targets.DiagnosticCandidateEvent = DevTools.DeviceAdapterControl.Event;
        DevTools.DeviceAdapterControl.Cancel("retry-admitted", "fallback");
        DevTools.DeviceAdapterControl.Cancel("candidate-ready", "fallback");
        _deviceCompatibilityReleased = false;
        _deviceCompatibilitySince = ArtNowMs;
        DevTools.DeviceAdapterControl.Event("compatibility-begin", targets.HasCompleteWorld ? 1 : 0, _deviceCompatibilitySince);
        if (DevTools.DeviceAdapterControl.NoPrevious)
        {
            targets.ReleasePreservedWorld();
            DevTools.DeviceAdapterControl.Event("no-previous", targets.HasCompleteWorld ? 1 : 0);
        }
#endif
        InvalidateRendererState();
        _artTargets = targets;
        _artTargetsVersion = targets.WorldTargetsVersion;
        _artCompatibility.Begin(ArtNowMs, targets.HasCompleteWorld);
        if (notice) GameActions.Print(_world, RendererMessages.Notice(reason));
    }

    internal void BeginArtGpuRetry(RenderTargets targets)
    {
#if CUO_DEVTOOLS
        targets.DiagnosticCandidateEvent = DevTools.DeviceAdapterControl.Event;
        _deviceRetryAdmissionReleased = false;
        DevTools.TransitionTelemetry.BeginTransition();
        targets.DiagnosticCandidateResize = static (ow, oh, nw, nh) =>
        {
            DevTools.DeviceAdapterControl.Event("resize-rejected", ((long)ow << 32) | (uint)oh, ((long)nw << 32) | (uint)nh);
            DevTools.DeviceAdapterControl.Cancel("candidate-ready", "resize");
        };
        if (DevTools.DeviceAdapterControl.NoPrevious)
        {
            targets.ReleasePreservedWorld();
            DevTools.DeviceAdapterControl.Event("no-previous", targets.HasCompleteWorld ? 1 : 0);
        }
#endif
        InvalidateRendererState();
        _artTargets = targets;
        targets.CancelWorldCandidate();
    }

    // The GPU renderer has drawn a complete world: it stays, at once if the backend cannot tell that the frame was lost.
    private void CompleteArtRetry(RenderTargets targets)
    {
        _artRetryCommitWaits = Client.Game.GraphicsHost.TellsLostFrames;
        if (!_artRetryCommitWaits) Client.Game.CommitArtRetry(targets);
    }

    // Whether this frame holds the picture that the world target has (WorldSettleGate).
    private bool BeginSettle(object pass, ClassicUO.Graphics.GfxTarget target, double x, double y, long rebakes)
    {
        bool hold = _settle.Begin(Time.Ticks, pass, _world.MapIndex, x, y, ReferenceEquals(target, _settleTarget), rebakes);
        _settleTarget = target;
        if (Client.Game.GraphicsHost.TellsLostFrames) _hadWorldFrame = _settle.HasFrame;
        return hold;
    }

    /// <summary>After the present of each frame, and after <see cref="RenderTargets.EndFrame"/>, with a host that tells of lost
    /// frames: what this frame completed counts only now, because a lost one never reached the targets
    /// (<see cref="ClassicUO.Graphics.GfxHost.FrameLost"/>). After a lost one the recovery goes on, with all its time again, and
    /// the next frame draws the pair again.</summary>
    internal void EndWorldFrame(RenderTargets targets, bool lost)
    {
        if (_artRetryCommitWaits)
        {
            _artRetryCommitWaits = false;
            if (lost) Client.Game.RestartArtRetryClock();
            else Client.Game.CommitArtRetry(targets);
        }

        if (_artCompatibilityCommitWaits)
        {
            _artCompatibilityCommitWaits = false;
            if (lost) _artCompatibility.Reopen(ArtNowMs);
        }

        if (lost && !_hadWorldFrame) _settle.ForgetFrame();
        _hadWorldFrame = true; // a frame without a world pass draws nothing that the gate holds
        EndLightBakes(lost);
    }

    private void SurveyArtRetry(UltimaBatcher2D batcher, RenderTargets targets)
    {
        var game = Client.Game;
        var survey = game.ArtSurvey;
        if (!game.ArtFallbackActive || survey == null || _artCompatibility.Active) return;
        var camera = GetGpuCamera(targets.WorldRenderTarget);
        var blocks = survey.FreshViewBlocks(camera, _world.MapIndex);
        for (int x = blocks.X0; x <= blocks.X1; x++)
            for (int y = blocks.Y0; y <= blocks.Y1; y++)
                survey.Scenery(_world.Map.GetChunkForDraw(x, y), _world.Season);
        foreach (var chunk in _visibleChunks)
        {
            survey.Mesh(chunk.Mesh?.Land);
            survey.Mesh(chunk.Mesh?.Statics);
        }
        bool complete = CompleteArtFrame(survey.Complete);
#if CUO_DEVTOOLS
        FrameStats.ArtDemandSample(survey.Demand.Count, survey.Demand.Count * survey.PageBytes, 0, 0, GpuWorldRenderer.ArtSteadyBytes, false);
#endif
        int scene = System.HashCode.Combine(_world.MapIndex, _world.Season, targets.WorldTargetsVersion);
        if (game.ArtRetry.Observe(survey.Demand.Count, survey.Capacity(GpuWorldRenderer.ArtSteadyBytes), complete, ArtNowMs, scene))
            game.RequestArtRetry();
        if (game.ArtRetry.FittingFrames != 0)
        {
            if (game.ArtRetry.FittingFrames < ArtRetryPolicy.SustainedFrames) Loop.VisualDue.Now(Loop.VisualSource.Scene);
            else Loop.VisualDue.At(Time.Ticks + System.Math.Max(1, game.ArtRetry.NotBeforeMs - ArtNowMs), Loop.VisualSource.Scene);
        }
    }

    private static long ArtNowMs =>
#if CUO_DEVTOOLS
        ReplayClockSource.Active ? ReplayClockSource.Milliseconds :
#endif
        (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency));

    private void InvalidateRendererState()
    {
#if CUO_DEVTOOLS
        _legacyItemCheck?.Deactivate();
#endif
        _gpuWorld = null;
        _gpuSkipEnabled = _gpuSkipActive = _gpuSkipWasEnabled = false;
        _gpuFullSteps = 0;
        _gpuMaskGeneration++;
        _gpuItemGeneration++;
        _gpuItemKeyWorld = null;
        _gpuItemKeyPack = null;
        _gpuItemRunCount = _gpuItemRunNext = 0;
        _gpuRemapWorld = null;
        _gpuRemapPack = null;
        _gpuStaticRemap = null;
        _gpuStaticFacts = null;
        _gpuMeshMultis.Clear(); _gpuStatics.Clear(); _gpuStaticsShadowOnly.Clear(); _gpuFoliage.Clear();
        _renderLists.Clear();
        EffectMobileFrame.End();
#if CUO_DEVTOOLS
        if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.Abort();
#endif
        _legacyItemRuns.Clear();
        _legacyGeneration++;
        _legacyItemsOn = false;
        _legacyItemAdmission = default;
        _settle.OnOtherRenderer(true);
        _settleTarget = null;
        _frameLights.BeginFrame(++_lightsFrame, FrameLights.SafetyBound, true);
        SpritePickTable.Reset();
        AnimFrameCount.GpuWorld = false;
        _world.Ecs.MobileExtract.PageResidency = null;
        DisposeLightBake();
        _loTable.Reset();
        UpdateDrawPosition = true;
        foreach (var mobile in _world.Mobiles.Values)
        {
            var cache = mobile.FrameCache;
            if (cache == null) continue;
            cache.Invalidate();
            cache.HoldSince = 0;
            cache.EmitIncomplete = 0;
            cache.Pack = null;
            cache.LegacySource = null;
            cache.Count = cache.LegacyCount = 0;
        }
    }

    private void DrawArtCompatibility(UltimaBatcher2D batcher, ref Matrix matrix, RenderTargets targets)
    {
        Loop.VisualDue.Now(Loop.VisualSource.Scene);
        if (_artTargetsVersion != targets.WorldTargetsVersion)
        {
#if CUO_DEVTOOLS
            DevTools.DeviceAdapterControl.Event("compatibility-resize-rejected", _artTargetsVersion, targets.WorldTargetsVersion);
#endif
            _artTargetsVersion = targets.WorldTargetsVersion;
            _artCompatibility.Resize();
            targets.CancelWorldCandidate();
        }
        if (!targets.TryBeginWorldCandidate(batcher.Gfx, Client.Game.GraphicsHost))
        {
#if CUO_DEVTOOLS
            DevTools.DeviceAdapterControl.Event("allocation-failed", _artCompatibility.AllocationFailures + 1, targets.DiagnosticCandidateGeneration);
#endif
            Utility.Logging.Log.Warn($"[art-starvation] Compatibility candidate allocation failed: {targets.LastCandidateError}");
            targets.ReleasePreservedWorld();
            if (!_artCompatibility.AllocationFailed())
                GpuDeviceLost.FailWorldSetup("Compatibility world/light target allocation failed twice");
            return;
        }
        bool complete = false;
        WorldFrameReadiness.Begin();
        try
        {
            // A rejected candidate ran the full prepare, so the next one must refresh every required lookup too.
            UpdateDrawPosition = true;
            DrawWorld(batcher, ref matrix, targets);
#if CUO_DEVTOOLS
            if (!_landReadyHeld) DevTools.TransitionTelemetry.WorldProduced(targets);
#endif
            if (!_landReadyHeld)
            {
                FrameStats.Begin(FramePhase.Lights);
                PrepareLightsRendering(batcher, ref matrix, targets);
                FrameStats.End(FramePhase.Lights);
            }
            complete = CompleteArtFrame(!WorldFrameReadiness.Incomplete);
#if CUO_DEVTOOLS
            if (complete && !_deviceCompatibilityReleased)
                _deviceCompatibilityReleased = DevTools.DeviceAdapterControl.Poll("compatibility-ready");
            complete &= _deviceCompatibilityReleased;
            complete &= !DevTools.DeviceAdapterControl.Incomplete;
#endif
        }
        finally
        {
            WorldFrameReadiness.End();
            targets.EndWorldCandidate(complete);
        }
        bool committed = _artCompatibility.EndAttempt(complete, ArtNowMs);
        _artCompatibilityCommitWaits = committed && Client.Game.GraphicsHost.TellsLostFrames;
#if CUO_DEVTOOLS
        if (!complete && _artCompatibility.Loading && ArtNowMs - _deviceCompatibilitySince >= _artCompatibility.DeadlineMs)
            DevTools.DeviceAdapterControl.Event("deadline-loading", ArtNowMs - _deviceCompatibilitySince, _artCompatibility.DeadlineMs);
#endif
        targets.WorldLoading = _artCompatibility.Loading;
        targets.WorldFade = 1f;
        FrameStats.WorldHeld = !committed;
        FrameStats.WorldShown = committed;
        if (committed) _settleTarget = targets.WorldRenderTarget;
#if CUO_DEVTOOLS
        DevTools.TransitionTelemetry.WorldLight(targets, committed, !committed);
#endif
    }

    private void DrawArtLoading(UltimaBatcher2D batcher)
    {
        if (_artTargets?.WorldLoading != true) return;
        string message = Client.Game.ArtFallbackActive ? RendererMessages.LoadingCompatibility : RendererMessages.LoadingGpu;
        _compatibilityLoadingText ??= RenderedText.Create(message, 0xFFFF, 3, false,
            FontStyle.BlackBorder, TEXT_ALIGN_TYPE.TS_LEFT);
        if (_compatibilityLoadingText.Text != message) _compatibilityLoadingText.Text = message;
        _compatibilityLoadingText.Draw(batcher, Camera.Bounds.X + (Camera.Bounds.Width - _compatibilityLoadingText.Width) / 2,
            Camera.Bounds.Y + Camera.Bounds.Height / 2, 0f);
    }

    private bool CompleteArtFrame(bool requiredReady, bool dropped = false) => WorldFrameReadiness.CompleteCurrentFrame(requiredReady,
        _world.Map.DrawPending, LookPrefetch.FrameHeld, LookPrefetch.FramePartial, LookPrefetch.FrameFirstSightWait, LookPrefetch.FrameFirstSight, dropped ? 1 : 0);
}
