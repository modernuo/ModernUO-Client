// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using Uo.Replay;

namespace ClassicUO.Replay;

public readonly record struct ReplayFrameToken(string RecordingSha256, ulong Epoch, ulong FrameId, ulong LastSequence,
    ReplayTier Tier, string FeatureArm, string CameraVariant, ReplayFreezePolicy FreezePolicy,
    ulong TimeUs, ulong SessionGeneration, ulong CameraGeneration)
{
    public static ReplayFrameToken From(SnapshotSelector selector, ulong timeUs, ulong sessionGeneration, ulong cameraGeneration)
    {
        ReplayAdmission.ValidateSelector(selector);
        ReplayAdmission.Require(sessionGeneration != 0, "zero session generation");
        return new(selector.RecordingSha256, selector.Epoch, selector.FrameId, selector.LastSequence, selector.Tier,
            selector.FeatureArm, selector.CameraVariant, selector.FreezePolicy, timeUs, sessionGeneration, cameraGeneration);
    }

    public void Require(SnapshotSelector selector, ulong timeUs, ulong sessionGeneration, ulong cameraGeneration)
    {
        ReplayAdmission.Require(this == From(selector, timeUs, sessionGeneration, cameraGeneration), "stale frame token");
    }
}
#endif
