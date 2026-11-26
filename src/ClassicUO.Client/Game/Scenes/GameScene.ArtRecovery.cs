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

    internal void BeginArtCompatibility(RenderTargets targets, ArtFallbackReason reason)
    {
        InvalidateRendererState();
        _artTargets = targets;
        _artTargetsVersion = targets.WorldTargetsVersion;
        _artCompatibility.Begin(ArtNowMs, targets.HasCompleteWorld);
        GameActions.Print(_world, RendererMessages.Notice(reason));
    }

    private static long ArtNowMs => (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency));

    private void InvalidateRendererState()
    {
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
        _gpuMeshMultis.Clear(); _gpuStatics.Clear(); _gpuStaticsShadowOnly.Clear(); _gpuFoliage.Clear();
        _renderLists.Clear();
        _settle.OnOtherRenderer();
        _settleTarget = null;
        _frameLights.BeginFrame(++_lightsFrame, FrameLights.SafetyBound, true);
        SpritePickTable.Reset();
        AnimFrameCount.GpuWorld = false;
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
            _artTargetsVersion = targets.WorldTargetsVersion;
            _artCompatibility.Resize();
            targets.CancelWorldCandidate();
        }
        if (!targets.TryBeginWorldCandidate(batcher.GraphicsDevice))
        {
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
            FrameStats.Begin(FramePhase.Lights);
            PrepareLightsRendering(batcher, ref matrix, targets);
            FrameStats.End(FramePhase.Lights);
            complete = !WorldFrameReadiness.Incomplete && _world.Map.DrawPending == 0
                && LookPrefetch.FrameHeld == 0 && LookPrefetch.FramePartial == 0 && LookPrefetch.FrameFirstSightWait == 0;
        }
        finally
        {
            WorldFrameReadiness.End();
            targets.EndWorldCandidate(complete);
        }
        bool committed = _artCompatibility.EndAttempt(complete, ArtNowMs);
        targets.WorldLoading = _artCompatibility.Loading;
        targets.WorldFade = 1f;
        FrameStats.WorldHeld = !committed;
        FrameStats.WorldShown = committed;
        if (committed) _settleTarget = targets.WorldRenderTarget;
    }

    private void DrawArtLoading(UltimaBatcher2D batcher)
    {
        if (_artTargets?.WorldLoading != true) return;
        _compatibilityLoadingText ??= RenderedText.Create(RendererMessages.LoadingCompatibility, 0xFFFF, 3, false,
            FontStyle.BlackBorder, TEXT_ALIGN_TYPE.TS_LEFT);
        _compatibilityLoadingText.Draw(batcher, Camera.Bounds.X + (Camera.Bounds.Width - _compatibilityLoadingText.Width) / 2,
            Camera.Bounds.Y + Camera.Bounds.Height / 2, 0f);
    }
}
