// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using Uo.Replay;

namespace ClassicUO.Replay;

internal static class ReplayCheckpointHashes
{
    internal static void Require(in ReplayStateHash expected, ulong frame, in ReplayInputDigest actual)
    {
        ReplayAdmission.Require(expected.FrameId == frame, "checkpoint frame");
        for (int i = 0; i < 10; i++)
            if (ReplayHash.Read(expected.Get((ReplayDigestKind)i)) != actual.Get((ReplayDigestKind)i))
                ReplayAdmission.Require(false, "state checkpoint differs in domain " + (ReplayDigestKind)i);
    }

    internal static void Require(in ReplayInputDigest expected, in ReplayInputDigest actual)
    {
        for (int i = 0; i < 10; i++)
            if (expected.Get((ReplayDigestKind)i) != actual.Get((ReplayDigestKind)i))
                ReplayAdmission.Require(false, "transformed checkpoint differs in domain " + (ReplayDigestKind)i);
    }
}
#endif
