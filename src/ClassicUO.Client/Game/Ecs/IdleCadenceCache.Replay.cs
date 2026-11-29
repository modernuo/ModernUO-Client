// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
namespace ClassicUO.Game;

internal sealed partial class IdleCadenceCache
{
    internal void WriteReplayState(Replay.ReplayCanonicalBuffer bytes)
    {
        // Array/hash slots and the free list are implementation storage. Live write order controls eviction.
        bytes.Value(_count); bytes.Value(_expired);
        int count = 0;
        for (int index = _head; index != None; index = _entries[index].Next)
        {
            Replay.ReplayAdmission.Require(++count <= Capacity, "idle cadence list cycle");
            ref var entry = ref _entries[index];
            bytes.Value(entry.Serial); bytes.Value(entry.Body); bytes.Value(entry.Expired);
            bytes.Value(entry.IdleDue); bytes.Value(entry.LastSeen); bytes.Value(index == _firstYoung);
        }
        Replay.ReplayAdmission.Require(count == _count, "idle cadence inventory mismatch");
    }
}
#endif
