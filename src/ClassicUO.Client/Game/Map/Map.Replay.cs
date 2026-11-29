// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.Replay;

namespace ClassicUO.Game.Map;

internal sealed partial class Map
{
    internal void WriteReplayState(ReplayCanonicalBuffer bytes, IReplayIdentityResolver identities, Span<uint> keys)
    {
        int count = 0;
        foreach (int block in _parked.Keys)
        {
            ReplayAdmission.Require(count < keys.Length, "parked block inventory capacity");
            keys[count++] = checked((uint)block);
        }
        keys[..count].Sort(); bytes.Value(count);
        Span<byte> encoded = stackalloc byte[40];
        for (int i = 0; i < count; i++)
        {
            var parked = _parked[(int)keys[i]];
            bytes.Value(keys[i]); bytes.Value(parked.Count);
            ReplayAdmission.Require(parked.Count <= 65536, "parked placement history capacity");
            // A publication visits newest first. Historical duplicate placements must retain that order.
            foreach (var placement in parked)
            {
                identities.Resolve(placement.Obj).Encode(encoded); bytes.Bytes(encoded);
                bytes.Value(placement.X); bytes.Value(placement.Y);
                bytes.Value(placement.Obj.IsDestroyed); bytes.Value(placement.Obj.PendingBlock);
            }
        }
    }
}
#endif
