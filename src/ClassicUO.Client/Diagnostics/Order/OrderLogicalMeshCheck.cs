#if CUO_DEVTOOLS
// Reads retained, visible chunk geometry for CUO_ORDER_CHECK; budgets include object and sprite visits.
// Lifetime: LONG-LIVED; no baking, loading, visibility writes or extra rendering.
using System;
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.OrderDiagnostics;

internal static partial class OrderLogicalFrameCheck
{
    private const int MeshBudget = 8192;
    private static Dictionary<(MeshLayer, int), GameObject> _meshObjects;
    private static Dictionary<(Chunk, uint, int), GameObject> _bakedObjects;
    private static Dictionary<uint, int> _matches;

    private static void CollectMeshes()
    {
        var s = _state;
        _meshObjects ??= new(MeshBudget);
        _bakedObjects ??= new(MeshBudget);
        _matches ??= new(MeshBudget);
        int visits = 0, sprites = 0;
        try
        {
            int chunks = s.Chunks.Count;
            for (int n = 0; n < chunks; n++)
            {
                var chunk = s.Chunks[(_chunkCursor + n) % chunks];
                _matches.Clear();
                for (int cell = 0; cell < 64; cell++)
                for (var obj = TileWalk.Begin(chunk, cell, out var walk); obj != null; obj = walk.Next())
                {
                    if (++visits > MeshBudget) { Miss(OrderMissing.MeshBudget); return; }
                    if (s.Gpu == null)
                    {
                        if (obj.InChunkMesh && obj.MeshSpriteIndex >= 0)
                            _meshObjects.TryAdd((obj is Land ? chunk.Mesh.Land : chunk.Mesh.Statics, obj.MeshSpriteIndex), obj);
                    }
                    else if (obj is Land or Static)
                    {
                        uint key = BakeJob.ObjectKey(((obj.Y & 7) * 8 + (obj.X & 7)), obj is Static, obj.Z,
                            obj is Static st ? st.OriginalGraphic : obj.Graphic);
                        _matches.TryGetValue(key, out int ordinal);
                        _matches[key] = ordinal + 1;
                        if (!_bakedObjects.TryAdd((chunk, key, ordinal), obj)) Miss(OrderMissing.DuplicateMesh);
                    }
                }
                if (s.Gpu == null)
                {
                    LegacyMesh(chunk, chunk.Mesh.Land, ref sprites);
                    LegacyMesh(chunk, chunk.Mesh.Statics, ref sprites);
                }
                else GpuMesh(chunk, ref sprites);
                if (sprites >= MeshBudget) { Miss(OrderMissing.MeshBudget); return; }
            }
        }
        finally
        {
            _chunkCursor++;
            _meshObjects.Clear(); _bakedObjects.Clear(); _matches.Clear();
        }
    }

    private static void LegacyMesh(Chunk chunk, MeshLayer layer, ref int visits)
    {
        if (layer.VertexBuffer == null || layer.VertexBuffer.IsDisposed) return;
        var indices = layer.VisibleIndices;
        for (int i = 0; i < indices.Length; i += 6)
        {
            if (++visits > MeshBudget) return;
            int index = (ushort)indices[i] / 4;
            if (!_meshObjects.TryGetValue((layer, index), out var obj)) { Miss(OrderMissing.MeshSource); continue; }
            ref readonly var q = ref layer.Vertices[index];
            float left = Math.Min(Math.Min(q.Position0.X, q.Position1.X), Math.Min(q.Position2.X, q.Position3.X));
            float top = Math.Min(Math.Min(q.Position0.Y, q.Position1.Y), Math.Min(q.Position2.Y, q.Position3.Y));
            float right = Math.Max(Math.Max(q.Position0.X, q.Position1.X), Math.Max(q.Position2.X, q.Position3.X));
            float bottom = Math.Max(Math.Max(q.Position0.Y, q.Position1.Y), Math.Max(q.Position2.Y, q.Position3.Y));
            LegacyPart(obj, new((int)left - _state.OffX, (int)top - _state.OffY,
                (int)MathF.Ceiling(right - left), (int)MathF.Ceiling(bottom - top)), q.Position0.Z, 0, baked: true, opaque: IsOpaque(q.Hue0));
        }
    }

    private static void GpuMesh(Chunk chunk, ref int visits)
    {
        var s = _state;
        var store = s.Gpu.Chunks;
        if (!store.TryGetReadySlot(chunk.X, chunk.Y, out int slot)) { Miss(OrderMissing.ChunkUnavailable); return; }
        var instances = store.CpuInstances(slot);
        var keys = store.ObjectKeys(slot);
        _matches.Clear();
        // One visibility-table probe per chunk; the table admits complete chunk runs.
        if (!s.ChunkPrefixes.TryGetValue((uint)store.FirstInstance(slot), out uint prefix)) return;
        s.ChunkPrefixes.Remove((uint)store.FirstInstance(slot));
        for (int i = 0; i < instances.Length; i++)
        {
            if (++visits > MeshBudget) return;
            uint key = keys[i];
            // A wobble copy shares its source identity and is not another source occurrence.
            ref readonly var p = ref instances[i];
            bool copy = (p.Flags & SpriteInstance.FlagLit) == 0 && (p.Light & SpriteInstance.LightWobble) != 0;
            _matches.TryGetValue(key, out int ordinal);
            if (copy) ordinal = Math.Max(0, ordinal - 1);
            else _matches[key] = ordinal + 1;
            uint gi = (uint)(store.FirstInstance(slot) + i);
            uint overlay = s.Gpu.DeviceOverride(gi, out bool found);
            if (found && (overlay >> 8 & OverrideEntry.Hidden) != 0) continue;
            if (!_bakedObjects.TryGetValue((chunk, key, ordinal), out var obj)) { Miss(OrderMissing.MeshSource); continue; }
            if (!obj.AllowedToDraw || obj.IsDestroyed || obj.AlphaHue == 0) continue;
            if (s.Gpu.ZHidden(in p, found && (overlay >> 8 & OverrideEntry.ForceShow) != 0)) continue;
            if (!s.Gpu.DeviceIntersectsView(in p)) continue;
            int alpha = found && (overlay >> 8 & OverrideEntry.KeepAlpha) == 0 ? (int)(overlay & 255) : p.Alpha;
            if (alpha == 0) continue;
            float depth = obj.CalculateDepthZ() + .5f;
            Add(obj, new(p.X - s.OffX, p.Y - s.OffY, p.Width, p.Height), depth,
                s.Explicit ? TieDepth.Encode(TieDepth.Primary(p.Depth, false), 0, 0, true) : p.Depth, copy ? 1 : 0,
                gpuSource: (int)gi, baked: true, gpuSequence: prefix + i,
                opaque: !p.Translucent && alpha == 255 && !s.Gpu.CotApplies(in p));
        }
    }
}
#endif
