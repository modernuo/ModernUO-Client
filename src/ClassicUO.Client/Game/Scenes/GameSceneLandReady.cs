using ClassicUO.Configuration;
using ClassicUO.Loop;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Scenes;

internal partial class GameScene
{
    private bool _landReadyHeld;
    private bool _landReadyPending, _landReadyCapped;
    private uint _landReadyPendingSince;
    // Keep input responsive even when movement continually outruns CPU loading. Teleports use the same
    // short budget; WorldSettleGate independently bounds native GPU discontinuities at 1500 ms.
    internal const uint LandReadyHoldMs = 250;
    private static bool LandReady => Settings.GlobalSettings?.LandReady == true;

    internal static bool SnapPublicationAlphas(bool previousLandHold, bool settleHold, bool replay, bool replayHold)
        => previousLandHold || (replay ? replayHold : settleHold);

    internal static void PreserveCompleteWorld(RenderTargets targets, bool enabled, bool held)
    {
        if (enabled && held && !targets.HasCompleteWorld)
        {
            targets.WorldLoading = true;
            targets.WorldFade = 0f;
        }
    }

    private void BindLegacyWorldTarget(UltimaBatcher2D batcher, RenderTargets targets)
    {
        batcher.GraphicsDevice.SetRenderTarget(
#if CUO_DEVTOOLS
            ClassicUO.Utility.ReplayClockSource.Active && Replay.ReplaySession.Active?.World == _world && Replay.ReplaySession.Active.Visuals.Held ? null :
#endif
            targets.WorldRenderTarget);
        if (targets.WorldRenderTarget.RenderTargetUsage == RenderTargetUsage.PreserveContents)
            batcher.GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Black, 1f, 0);
    }

    private bool KeepWorldUntilChunksReady()
    {
        bool enabled = LandReady;
        bool pending = enabled && _world.Map.DrawPending != 0;
#if CUO_DEVTOOLS
        bool capRelease = false;
#endif
        if (!pending)
        {
            _landReadyPending = _landReadyCapped = false;
        }
        else
        {
            if (!_landReadyPending)
            {
                _landReadyPending = true;
                _landReadyPendingSince = Time.Ticks;
            }
            // Latch expiry until demand drains. Restarting on publication would produce repeated freezes.
            if (!_landReadyCapped && unchecked(Time.Ticks - _landReadyPendingSince) >= LandReadyHoldMs)
            {
                _landReadyCapped = true;
#if CUO_DEVTOOLS
                capRelease = true;
#endif
                FrameStats.Inc(FrameCounter.LandReadyCapReleases);
            }
        }
        bool hold = pending && !_landReadyCapped;
#if CUO_DEVTOOLS
        ClassicUO.Rendering.Diagnostics.LandReadyCheck.Decision(enabled, _world.Map.DrawPending, hold, _drawFrame, Time.Ticks, capRelease, this);
#endif
        if (hold)
        {
            AssetWake.SceneIncomplete = true;
            AssetWake.SceneCauses |= AssetWake.CauseMapDraw;
            VisualDue.Now(VisualSource.Scene);
        }
        return hold;
    }
}
