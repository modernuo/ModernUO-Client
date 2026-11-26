using System;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Uo.Render;

namespace ClassicUO;

internal unsafe partial class GameController
{
    private ArtCapacityOutcome _pendingArtFallback;
    internal bool ArtFallbackActive { get; private set; }

    internal void RequestArtFallback(ArtCapacityOutcome outcome)
    {
        if (outcome.Reason != ArtFallbackReason.None && _pendingArtFallback.Reason == ArtFallbackReason.None)
            _pendingArtFallback = outcome;
    }

    internal void ApplyPendingArtFallback(GameScene scene, RenderTargets targets)
    {
        if (_pendingArtFallback.Reason == ArtFallbackReason.None) return;
        var outcome = _pendingArtFallback;
        _pendingArtFallback = default;
        ArtFallbackActive = true;
        var gpu = _gpuWorld;
        _gpuWorld = null;
        try { gpu?.Dispose(); }
        catch (Exception ex)
        {
            GpuDeviceLost.Report("art fallback drain", ex.Message);
            return;
        }
        RendererStartup.UseCompatibility(outcome.Reason);
        scene.BeginArtCompatibility(targets, outcome.Reason);
        Log.Warn($"[art-starvation] Compatibility reason={outcome.Reason} tier={GraphicsTiers.Detect(Settings.GlobalSettings)} " +
            $"required={outcome.RequiredPages} missing={outcome.MissingPages} layers={outcome.Layers} target={outcome.TargetLayers} " +
            $"requiredBytes={outcome.RequiredBytes} liveBytes={outcome.LiveBytes} retiringBytes={outcome.RetiringBytes}");
    }
}
