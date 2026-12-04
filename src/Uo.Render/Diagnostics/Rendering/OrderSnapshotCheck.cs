#if MUOC_DEVTOOLS
// Read-only submitted order snapshot for the client's MUOC_ORDER_CHECK.
// Lifetime: LONG-LIVED; no order construction, admission or rendering changes.
using System;
using System.Diagnostics;

namespace Uo.Render;

public sealed unsafe partial class WorldRenderer
{
    public Action<WorldRenderer, bool> OrderCheckSubmission { get; set; }
    public ReadOnlySpan<ChunkDraw> OrderCheckChunks => _table.AsSpan(0, _chunkCount);
    public ReadOnlySpan<TieDraw> OrderCheckTies => ExplicitTieOrder && _tieMerge != null
        ? _tieFrame.AsSpan(0, _tieMerge.Count) : default;
    public uint OrderCheckDynamicFirst => _dynFirst;
}

internal static class OrderSnapshotCheck
{
    [Conditional("MUOC_DEVTOOLS")]
    internal static void Observe(WorldRenderer world, in Renderer.FrameInput frame, bool ok) =>
        world.OrderCheckSubmission?.Invoke(world, ok && !frame.StreamOnly && !frame.Hold && !world.Pages.ArtHeld);
}
#endif
