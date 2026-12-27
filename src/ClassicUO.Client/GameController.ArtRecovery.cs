using System;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Uo.Render;

namespace ClassicUO;

internal unsafe partial class GameController
{
#if CUO_DEVTOOLS
    internal GpuWorldRenderer DiagnosticGpuWorld => _gpuWorld;
#endif
    private ArtCapacityOutcome _pendingArtFallback;
    internal bool ArtFallbackActive { get; private set; }
    internal ArtFallbackReason LastArtReason { get; private set; }
    internal bool ArtRetryActive { get; private set; }
    internal long ArtRetryStartedMs { get; private set; }
    internal ArtRetrySurvey ArtSurvey { get; private set; }
    internal ArtRetryPolicy ArtRetry { get; } = new();
    private bool _pendingArtRetry;
    private static long ArtClockMs =>
#if CUO_DEVTOOLS
        ClassicUO.Utility.ReplayClockSource.Active ? ClassicUO.Utility.ReplayClockSource.Milliseconds :
#endif
        (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency));

    internal void RequestArtRetry() => _pendingArtRetry = ArtFallbackActive && !ArtRetryActive && Settings.GlobalSettings.GpuArtStarvation;

    /// <summary>The frame that completed the retry was lost: the renderer sends everything again, and gets the whole time for it.</summary>
    internal void RestartArtRetryClock() => ArtRetryStartedMs = ArtClockMs;

    internal void CommitArtRetry(RenderTargets targets)
    {
#if CUO_DEVTOOLS
        DevTools.DeviceAdapterControl.Event("retry-committed", targets.DiagnosticCandidateGeneration,
            ((long)targets.Geometry.WorldWidth << 32) | (uint)targets.Geometry.WorldHeight);
#endif
        ArtRetryActive = ArtFallbackActive = false;
        ArtSurvey = null;
        ArtRetry.Recovered(ArtClockMs);
        RendererStartup.UseGpuAfterArtRecovery();
        Log.Info("[art-starvation] GPU retry committed a complete world/light frame");
    }

    internal void RequestArtFallback(ArtCapacityOutcome outcome)
    {
        if (outcome.Reason != ArtFallbackReason.None && _pendingArtFallback.Reason == ArtFallbackReason.None)
        {
#if CUO_DEVTOOLS
            DevTools.TransitionTelemetry.BeginTransition();
#endif
            _pendingArtFallback = outcome;
        }
    }

    internal void ApplyPendingArtFallback(GameScene scene, RenderTargets targets)
    {
        if (_gpuWorld?.World?.Pages.Allowance is { } allowance && allowance.SteadyBytes != GpuWorldRenderer.ArtSteadyBytes)
        {
#if CUO_DEVTOOLS
            if (ArtRetryActive && GpuWorldRenderer.ArtSteadyBytes < allowance.SteadyBytes)
                DevTools.DeviceAdapterControl.Event("lower-tier-rejected", allowance.SteadyBytes, GpuWorldRenderer.ArtSteadyBytes);
#endif
            RequestArtFallback(_gpuWorld.World.Pages.ArtOutcome with { Reason = ArtFallbackReason.AllowanceChanged });
        }
        if (_pendingArtFallback.Reason == ArtFallbackReason.None)
        {
            if (_pendingArtRetry && ArtFallbackActive && !ArtRetryActive)
            {
                _pendingArtRetry = false;
                var retry = GpuWorldRenderer.TryCreate(GraphicsHost, UO.FileManager, out string error);
                if (retry != null && retry.TryEnsureFacet(UO.World.MapIndex, out error))
                {
                    _gpuWorld = retry;
                    ArtRetryActive = true;
                    ArtRetryStartedMs = ArtClockMs;
#if CUO_DEVTOOLS
                    DevTools.DeviceAdapterControl.Event("retry-admitted", targets.Geometry.WorldWidth, targets.Geometry.WorldHeight);
                    DevTools.DeviceAdapterControl.Event("retry-started", ArtRetryStartedMs, ArtAllowance.RecoveryDeadlineMs);
#endif
#if CUO_DEVTOOLS
                    FrameStats.ArtTransition(true);
#endif
                    scene.BeginArtGpuRetry(targets);
                    Log.Info("[art-starvation] warming GPU after sustained fitting demand");
                }
                else
                {
                    try { retry?.Dispose(); }
                    catch (Exception ex) { GpuDeviceLost.Report("art retry teardown", ex.Message); }
                    ArtRetry.FellBack(ArtClockMs);
                    Log.Warn($"[art-starvation] GPU retry creation failed: {error}; backoff until {ArtRetry.NotBeforeMs}");
                }
            }
            return;
        }
        var outcome = _pendingArtFallback;
        LastArtReason = outcome.Reason;
        _pendingArtFallback = default;
        _pendingArtRetry = false;
        bool wasRetry = ArtRetryActive;
        ArtRetryActive = false;
        ArtFallbackActive = true;
        var gpu = _gpuWorld;
        string format = gpu?.World?.Pages.FormatDescription ?? "unavailable";
        long requestedBytes = checked((long)outcome.TargetLayers * (gpu?.World?.Pages.ChainBytes ?? 0));
        if (!wasRetry && gpu?.World?.Pages.Allowance != null) ArtSurvey = new ArtRetrySurvey(gpu.World.Pack, gpu.World.Pages);
        _gpuWorld = null;
        try { gpu?.Dispose(); }
        catch (Exception ex)
        {
            GpuDeviceLost.Report("art fallback drain", ex.Message);
            return;
        }
        ArtRetry.FellBack(ArtClockMs);
#if CUO_DEVTOOLS
        FrameStats.ArtTransition(false);
#endif
        RendererStartup.UseCompatibility(outcome.Reason);
        scene.BeginArtCompatibility(targets, outcome.Reason, !wasRetry);
        Log.Warn($"[art-starvation] Compatibility reason={outcome.Reason} tier={GraphicsTiers.Detect(Settings.GlobalSettings)} " +
            $"required={outcome.RequiredPages} missing={outcome.MissingPages} layers={outcome.Layers} target={outcome.TargetLayers} " +
            $"format={format} requiredBytes={outcome.RequiredBytes} requestedBytes={requestedBytes} grantBytes={GpuWorldRenderer.ArtSteadyBytes} liveBytes={outcome.LiveBytes} retiringBytes={outcome.RetiringBytes}");
    }
}
