#if MUOC_DEVTOOLS
using System;
using MUOC.Replay;

namespace MUOC.Network;

sealed partial class PacketHandlers
{
    internal void WriteReplayState(ReplayCanonicalBuffer bytes, Span<uint> keys)
    {
        bytes.Value(_requestedGridLoot);
        _oplList.WriteReplayState(bytes, keys);
        bytes.Value(_oplQueue != null); _oplQueue?.WriteReplayState(bytes, keys);
        bytes.Value(_customHouseRequests.Count);
        foreach (uint serial in _customHouseRequests) bytes.Value(serial);
    }
}
#endif
