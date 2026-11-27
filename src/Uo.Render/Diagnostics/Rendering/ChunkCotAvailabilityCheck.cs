#if MUOC_DEVTOOLS
// Captures bake readiness before frame uploads; MUOC_COT_GRADIENT_SHADER_CHECK.
// TEMPORARY: remove with the CPU Gradient path and switch checker.
using System;
namespace Uo.Render;

public sealed unsafe partial class ChunkStore
{
    internal void CotCheckCaptureReady(Span<bool> ready)
    {
        ready.Clear();
        for (int n = 0; n < _activeCount; n++)
        {
            int slot = _active[n];
            ready[slot] = _state[slot] == State.Ready;
        }
    }
}
#endif
