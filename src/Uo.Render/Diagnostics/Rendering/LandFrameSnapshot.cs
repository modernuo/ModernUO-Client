#if MUOC_DEVTOOLS
// Exact used frame-table/translucency/override bytes for MUOC_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System.Runtime.InteropServices;
using Uo.Buffers;

namespace Uo.Render.Diagnostics.Rendering;

public sealed class LandFrameSnapshot
{
    struct Slice
    {
        internal byte[] Bytes;
        internal int Length;
        internal void Capture<T>(ReadOnlySpan<T> source) where T : struct
        {
            Release();
            var bytes = MemoryMarshal.AsBytes(source);
            Length = bytes.Length;
            if (Length == 0) return;
            Bytes = BufferPool.Rent<byte>(Length);
            bytes.CopyTo(Bytes);
        }
        internal string Difference<T>(ReadOnlySpan<T> source, string name) where T : struct
        {
            var bytes = MemoryMarshal.AsBytes(source);
            if (Length != bytes.Length) return $"{name} bytes={bytes.Length}/{Length}";
            for (int i = 0; i < Length; i++)
                if (Bytes[i] != bytes[i]) return $"{name} byte={i} actual={bytes[i]} expected={Bytes[i]}";
            return null;
        }
        internal void Release()
        {
            if (Bytes != null) BufferPool.Return(Bytes);
            Bytes = null; Length = 0;
        }
    }
    Slice _table, _translucent, _runs, _overrides;
    int _transCount;
    public void Capture(in Renderer.FrameInput frame, int maxTranslucent)
    {
        _transCount = Math.Min(maxTranslucent, frame.TranslucentCount);
        _table.Capture<ChunkDraw>(frame.Table.AsSpan(0, frame.ChunkCount));
        _translucent.Capture<uint>(frame.Translucent.AsSpan(0, _transCount));
        _runs.Capture<TransRun>(frame.TransRuns.AsSpan(0, frame.TransRunCount));
        _overrides.Capture<OverrideEntry>(frame.Overrides.AsSpan());
    }
    public string Difference(in Renderer.FrameInput frame) =>
        _table.Difference<ChunkDraw>(frame.Table.AsSpan(0, frame.ChunkCount), "frame-table") ??
        _translucent.Difference<uint>(frame.Translucent.AsSpan(0, _transCount), "translucent-object-ids") ??
        _runs.Difference<TransRun>(frame.TransRuns.AsSpan(0, frame.TransRunCount), "blend-runs") ??
        _overrides.Difference<OverrideEntry>(frame.Overrides.AsSpan(), "overrides");
    public void Release()
    {
        _table.Release(); _translucent.Release(); _runs.Release(); _overrides.Release();
    }
}
#endif
