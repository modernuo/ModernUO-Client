using ClassicUO.Configuration;
using ClassicUO.Loop;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Scenes;

internal partial class GameScene
{
    private bool _landReadyHeld;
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
        bool hold = enabled && _world.Map.DrawPending != 0;
#if CUO_DEVTOOLS
        ClassicUO.Rendering.Diagnostics.LandReadyCheck.Decision(enabled, _world.Map.DrawPending, hold, _drawFrame);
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
