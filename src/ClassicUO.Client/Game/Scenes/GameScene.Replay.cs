// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using ClassicUO.Network;
using ClassicUO.Replay;

namespace ClassicUO.Game.Scenes;

internal partial class GameScene
{
    internal (int X, int Y, int Z) ReplayCameraCenter()
    {
        var actions = ClassicUO.Utility.ReplayClockSource.Active && ReplaySession.Active?.World == _world ? ReplaySession.Active.Actions : null;
        if (actions == null) return (_world.Player.X, _world.Player.Y, _world.Player.Z);
        var geometry = actions.Geometry;
        if (actions.CameraAnchor == 0) return (geometry.CameraX, geometry.CameraY, geometry.CameraZ);
        var anchor = _world.Get(actions.CameraAnchor);
        ReplayAdmission.Require(anchor != null && !anchor.IsDestroyed && actions.GenerationOf(anchor) == actions.CameraAnchorGeneration,
            "camera anchor retired without a recorded camera action");
        return (anchor.X, anchor.Y, anchor.Z);
    }

    internal void RestoreReplaySelection()
    {
        if (ClassicUO.Utility.ReplayClockSource.Active && ReplaySession.Active?.World == _world) SelectedObject.Object = ReplaySession.Active.Actions.Hover;
    }

    // The input pump, macros and delayed action timers belong to the recorded action timeline.
    internal void ReplayUpdate()
    {
        Replay.ReplayOfflineHost.Active.RequireActive();
        PacketHandlers.SendMegaClilocRequests(_world);
        if (!_world.InGame) return;
        _animatedStaticsManager.Process();
        _world.Update();
        _world.BoatMovingManager.Update();
    }

    internal void WriteReplayVisualState(Replay.ReplayCanonicalBuffer bytes)
    {
        bytes.Value(_alphaTimer); bytes.Value(_drawFrame); bytes.Value(_alphaStepSize); bytes.Value(_alphaChanged);
        bytes.Value(_snapAlphas); bytes.Value(Camera.Bounds); bytes.Value(Camera.Zoom); bytes.Value(Camera.Offset);
        // Backend readiness/settle history is private while ReplayVisualControls supplies common hold/fade decisions.
        _animatedStaticsManager.WriteReplayState(bytes);
    }
}
#endif
