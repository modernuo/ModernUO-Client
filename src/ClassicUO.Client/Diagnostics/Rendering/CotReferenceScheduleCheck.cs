#if CUO_DEVTOOLS
using System;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Map;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private sealed partial class CotShadowCheck
        {
            private static ulong ReferenceWalkTiles(GameScene scene, Chunk chunk)
            {
                bool gpu = scene._gpuWorld != null;
                var bands = FillDiamond.ComputeBands(scene._offset.X, scene._offset.Y, scene._minPixel, scene._maxPixel,
                    gpu, scene._gpuView, gpu ? FillDiamond.MaxStaticArtHeight(scene._gpuArt) : 0);
                // The fill bands precede mesh rebuild, which can shrink WalkZ. FillZ is the saved
                // input range for this fill, not a production participation/admission result.
                bool captured = chunk.FillSeq == scene._fillSeq;
                ulong tiles = FillDiamond.ChunkMasks(gpu, chunk.X, chunk.Y, bands,
                    captured ? chunk.FillZLo : chunk.WalkZLo, captured ? chunk.FillZHi : chunk.WalkZHi, out _);
                tiles = scene.WalkChunkMask(chunk, chunk.X, chunk.Y, tiles);
                if (scene._vmRing && scene._vmWalk)
                    tiles = ViewMargin.RingTiles(tiles, FillDiamond.ChunkMask(chunk.X, chunk.Y, scene._vmViewBounds), chunk.ReachCells, chunk.Dynamic?.Cells ?? 0);
                return tiles;
            }

            // Rebuild the delegation decision from inputs, never GpuFullMask/GpuWalkMask, skipBaked,
            // observed alpha, emitted instances or submission results. Capture precedes GpuPrepareChunk.
            private void CaptureReferenceSchedule(GameScene scene, Chunk chunk, int fresh)
            {
                bool settled = scene._gpuSkipEnabled && scene._gpuFullSteps == 0 && fresh == 0;
                ulong full = 0;
                int halfWidth = 22, height = 44, low = int.MaxValue, high = int.MinValue;
                ulong merge = TileWalk.MergeCells(chunk);
                for (int cell = 0; cell < 64; cell++)
                for (var obj = TileWalk.Open(chunk, cell, merge, out var walk, out bool merged, out var list);
                     obj != null; obj = merged ? walk.Next() : list = list?.TNext)
                {
                    if (!obj.InChunkMesh || obj is not (Static or Land)) continue;
                    bool needsWalk = !obj.AllowedToDraw || obj.TextContainer != null && !obj.TextContainer.IsEmpty;
                    if (obj is Static st)
                    {
                        ref var data = ref st.ItemData;
                        int top = obj.PriorityZ;
                        CalculateObjectHeight(ref top, ref data);
                        needsWalk |= !CotReferenceBaked(obj, scene, 255) || data.IsLight || top > GPU_WALK_MAX_Z;
                        int graphic = SeasonManager.GetSeasonGraphic(scene._world.Season, st.OriginalGraphic);
                        var pack = scene._gpuWorld?.World?.Pack;
                        if (pack != null && (uint)graphic < (uint)pack.Statics.Length)
                            needsWalk |= data.IsTranslucent != ((pack.Statics[graphic].Flags & Uo.Render.TileFlags.Translucent) != 0);
                        Client.Game.UO.FileManager.Arts.TrySize(st.Graphic + 0x4000, out int w, out int h);
                        halfWidth = Math.Max(halfWidth, (w >> 1) + 1);
                        height = Math.Max(height, h + 1);
                        low = Math.Min(low, obj.Z);
                        high = Math.Max(high, obj.Z);
                    }
                    else if (obj is Land land)
                    {
                        needsWalk |= obj.PriorityZ > GPU_WALK_MAX_Z;
                        low = Math.Min(low, land.IsStretched ? Math.Min(land.Z, land.MinZ) : land.Z);
                        high = Math.Max(high, land.IsStretched
                            ? Math.Max(land.Z, Math.Max(Math.Max(land.YOffsets.Top, land.YOffsets.Bottom), Math.Max(land.YOffsets.Left, land.YOffsets.Right)) >> 2)
                            : land.Z);
                    }
                    if (needsWalk) full |= 1UL << cell;
                }
                ulong tiles = ReferenceWalkTiles(scene, chunk);

                for (int cell = 0; cell < 64; cell++)
                {
                    var first = TileWalk.First(chunk, cell >> 3, cell & 7);
                    bool hasStatic = false;
                    for (var obj = chunk.HeadAt(cell); obj != null; obj = obj.TNext)
                        hasStatic |= obj is Static && obj.InChunkMesh;
                    if (!hasStatic || first == null) continue;
                    int x = (chunk.X << 3) + (cell >> 3), y = (chunk.Y << 3) + (cell & 7);
                    int sx = (x - y) * 22 - scene._offset.X - 22, sy = (x + y) * 22 - scene._offset.Y - 22;
                    bool pick = scene._gpuMouse.X >= sx + 22 - halfWidth && scene._gpuMouse.X <= sx + 22 + halfWidth
                        && scene._gpuMouse.Y >= sy - (high << 2) + 44 - height && scene._gpuMouse.Y <= sy - (low << 2) + 44;
                    bool delegated = settled && (full & (1UL << cell)) == 0 && !pick;
                    for (var obj = TileWalk.Open(chunk, cell, merge, out var walk, out bool merged, out var list);
                         obj != null; obj = merged ? walk.Next() : list = list?.TNext)
                    {
                        if (!_old.TryGetValue(obj, out var h)) continue;
                        h.Scheduled = true;
                        h.ScheduleFrame = scene._drawFrame;
                        h.Delegated = delegated;
                        h.WalkRequired = !delegated && (tiles & (1UL << cell)) != 0;
                        _old[obj] = h;
                    }
                    // Replay before the production invocation can be omitted or given a wrong skip flag.
                    WalkReferenceTile(scene, first, GPU_WALK_MAX_Z, chunk, delegated, false, (merge & (1UL << cell)) != 0);
                }
            }
        }
    }
}
#endif
