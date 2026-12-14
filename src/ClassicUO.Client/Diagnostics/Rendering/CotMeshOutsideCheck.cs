#if CUO_DEVTOOLS
// Checks cot_gradient_mesh_outside on Legacy. For each meshed piece that takes the Gradient branch it computes the old path's
// result (alpha from its own copy of the old formula and the profile radius; the old path queued every piece with alpha
// above 0 on the transparent list) and, after the walk, compares it with what the frame actually produced: the chunk-mesh
// visible bit, the piece's alpha and its vertex alpha. A kept piece (on the mesh) now draws in the mesh pass instead of
// last, so it no longer wins exact equal-depth ties against objects drawn after the mesh pass: the check counts, per kept
// piece, the objects drawn this frame on its tile and the two tiles of equal X+Y beside it whose depth key is exactly
// equal (tie risk, for the live check; not a mismatch). Culled kept pieces are counted apart.
// Control (read once): CUO_COT_MESH_OUTSIDE_CHECK=1.
// Lifetime: TEMPORARY; delete with the transparent-list routing of outside pieces once the switch has been default on.
using System;
using System.Diagnostics;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Scenes;

internal partial class GameScene
{
    internal static class CotMeshOutsideCheck
    {
        private const int CAPACITY = 16384;

        internal static bool On = Environment.GetEnvironmentVariable("CUO_COT_MESH_OUTSIDE_CHECK") == "1";

        /// <summary>Tests: where the lines go (null: the log).</summary>
        internal static Action<string> Sink;

        internal static long Routes, Outside, Kept, Culled, Queued, Mismatches, Frames, Overflow;
        internal static long TieNeighbours, TieMesh, TieList, TieOther, KeptWithTie;
        private static GameObject[] _pieces;
        private static byte[] _oldAlpha;
        private static int _count, _tieLogs;
        private static long _nextSummary;

        /// <summary>A meshed piece takes the Gradient branch, before the production routing.</summary>
        [Conditional("CUO_DEVTOOLS")]
        internal static void Route(GameScene scene, GameObject obj)
        {
            if (!On)
            {
                return;
            }

            _pieces ??= new GameObject[CAPACITY];
            _oldAlpha ??= new byte[CAPACITY];
            Routes++;

            if (_count == CAPACITY)
            {
                Overflow++;

                return;
            }

            _pieces[_count] = obj;
            _oldAlpha[_count++] = OldAlpha(obj, scene._cotPlayerScreenPos.X, scene._cotPlayerScreenPos.Y,
                ProfileManager.CurrentProfile.CircleOfTransparencyRadius);
        }

        // the old GetGradientCotAlpha, kept here with the profile radius as input
        private static byte OldAlpha(GameObject obj, float cx, float cy, int radius)
        {
            float dx = obj.RealScreenPosition.X - cx;
            float dy = obj.RealScreenPosition.Y - 44 - cy;
            float distSq = dx * dx + dy * dy;
            float r2 = (float)radius * radius;

            if (distSq >= r2)
            {
                return 0xFF;
            }

            float ratio = (float)Math.Sqrt(distSq / r2);

            return (byte)(ratio * ratio * ratio * 255f);
        }

        /// <summary>After the walk: compares each recorded piece's actual result with the old path's.</summary>
        [Conditional("CUO_DEVTOOLS")]
        internal static void EndFill(GameScene scene)
        {
            if (!On)
            {
                return;
            }

            Frames++;
            bool flag = scene._cotMeshOutside;

            for (int i = 0; i < _count; i++)
            {
                GameObject obj = _pieces[i];
                byte old = _oldAlpha[i];
                _pieces[i] = null;
                Chunk chunk = scene._world.Map?.PeekChunk(obj.X, obj.Y);
                var layer = chunk?.Mesh.Statics;
                bool visible = layer != null && obj.MeshSpriteIndex >= 0 && obj.MeshSpriteIndex < layer.Count && layer.IsVisible(obj.MeshSpriteIndex);
                bool drawn = obj.DrawnFrame == scene._drawFrame;

                if (old == 0xFF)
                {
                    Outside++;
                }

                if (visible)
                {
                    Kept++;
                    ref var v = ref layer.Vertices[obj.MeshSpriteIndex];

                    // the old path drew it at alpha 255; the mesh must draw it fully opaque, without the circle flag
                    if (!flag || old != 0xFF || obj.AlphaHue != 0xFF || v.Hue0.Z != 1f || v.Hue3.Z != 1f)
                    {
                        Mismatch(obj, flag, $"kept on mesh: old alpha {old}, alpha {obj.AlphaHue}, vertex alpha {v.Hue0.Z}/{v.Hue3.Z}");
                    }

                    CountTies(scene, obj, layer);
                }
                else if (flag && old == 0xFF)
                {
                    // routed to the mesh but margin culled: the old path queued it (the batcher drew nothing visible)
                    Culled++;

                    if (!drawn || obj.AlphaHue != 0xFF)
                    {
                        Mismatch(obj, flag, $"culled: drawn {drawn}, alpha {obj.AlphaHue}");
                    }
                }
                else
                {
                    Queued++;

                    // the transparent list with the old alpha, queued when above 0
                    if (obj.AlphaHue != old || drawn != (old > 0))
                    {
                        Mismatch(obj, flag, $"queued: old alpha {old}, alpha {obj.AlphaHue}, drawn {drawn}");
                    }
                }
            }

            _count = 0;
            SummaryWhenDue(scene);
        }

        private static void CountTies(GameScene scene, GameObject piece, ClassicUO.Renderer.MeshLayer layer)
        {
            float depth = piece.CalculateDepthZ();
            layer.QuadBounds(piece.MeshSpriteIndex, out float x0, out float y0, out float x1, out float y1);
            var box = (x0, y0, x1, y1);
            // the same tile always overlaps; the two tiles of equal X + Y beside it only where the quads overlap
            int found = TiesOnTile(scene, piece, depth, piece.X, piece.Y, box, false)
                        + TiesOnTile(scene, piece, depth, piece.X + 1, piece.Y - 1, box, true)
                        + TiesOnTile(scene, piece, depth, piece.X - 1, piece.Y + 1, box, true);

            if (found > 0)
            {
                KeptWithTie++;
            }
        }

        private static int TiesOnTile(GameScene scene, GameObject piece, float depth, int x, int y,
            (float x0, float y0, float x1, float y1) box, bool needOverlap)
        {
            if (x < 0 || y < 0)
            {
                return 0;
            }

            int found = 0;
            Chunk chunk = scene._world.Map?.PeekChunk(x, y);

            for (GameObject o = TileReader.Open(chunk, (x & 7) << 3 | (y & 7), null, out TileReader reader); o != null; o = reader.Next())
            {
                if (ReferenceEquals(o, piece) || o.DrawnFrame != scene._drawFrame || o is Land || o.CalculateDepthZ() != depth)
                {
                    continue;
                }

                var layer = chunk.Mesh.Statics;
                bool meshed = o.InChunkMesh && o.MeshSpriteIndex >= 0 && o.MeshSpriteIndex < layer.Count;

                if (needOverlap && meshed)
                {
                    layer.QuadBounds(o.MeshSpriteIndex, out float ox0, out float oy0, out float ox1, out float oy1);

                    if (!(ox0 < box.x1 && box.x0 < ox1 && oy0 < box.y1 && box.y0 < oy1))
                    {
                        continue;
                    }
                }

                found++;
                TieNeighbours++;
                // mesh: drawn in the mesh pass too; list: a meshed piece drawn from the transparent list; other: not meshed
                // (mobile, item, unmeshed static), counted without a bounds test
                string kind = !meshed ? "other" : layer.IsVisible(o.MeshSpriteIndex) ? "mesh" : "list";

                if (kind == "mesh")
                {
                    TieMesh++;
                }
                else if (kind == "list")
                {
                    TieList++;
                }
                else
                {
                    TieOther++;
                }

                if (++_tieLogs <= 16)
                {
                    Write($"[cot-mesh-outside-check] tie risk: kept {piece.GetType().Name} 0x{piece.Graphic:X4} at {piece.X},{piece.Y},{piece.Z} " +
                          $"and {o.GetType().Name} 0x{o.Graphic:X4} at {o.X},{o.Y},{o.Z} ({kind}), depth {depth}");
                }
            }

            return found;
        }

        private static void Mismatch(GameObject obj, bool flag, string what)
        {
            if (++Mismatches <= 16)
            {
                Write($"[cot-mesh-outside-check] mismatch {obj.GetType().Name} 0x{obj.Graphic:X4} at {obj.X},{obj.Y},{obj.Z}: {what} (switch {flag})");
            }
        }

        private static void SummaryWhenDue(GameScene scene)
        {
            long now = Time.Ticks;

            if (now < _nextSummary)
            {
                return;
            }

            bool first = _nextSummary == 0;
            _nextSummary = now + 5000;

            if (!first)
            {
                long frames = Math.Max(1, Frames);
                Write($"[cot-mesh-outside-check] switch {scene._cotMeshOutside} (setting {Settings.GlobalSettings.CotGradientMeshOutside}) legacy {scene._gpuWorld == null} " +
                      $"radius {ProfileManager.CurrentProfile.CircleOfTransparencyRadius}: frames {Frames}, gradient routes {Routes} ({Routes / frames}/frame), " +
                      $"outside {Outside} ({Outside / frames}/frame), kept on mesh {Kept}, culled {Culled}, queued {Queued}, overflow {Overflow}, " +
                      $"tie risk: kept pieces {KeptWithTie}, equal-depth neighbours {TieNeighbours} (mesh {TieMesh}, list {TieList}, other {TieOther}), mismatches {Mismatches}");
            }
        }

        private static void Write(string line)
        {
            if (Sink != null)
            {
                Sink(line);
            }
            else
            {
                Log.Warn(line);
            }
        }

        /// <summary>Tests: clears the counters and the frame record.</summary>
        internal static void Reset()
        {
            Routes = Outside = Kept = Culled = Queued = Mismatches = Frames = Overflow = 0;
            TieNeighbours = TieMesh = TieList = TieOther = KeptWithTie = 0;

            if (_pieces != null)
            {
                Array.Clear(_pieces);
            }

            _count = _tieLogs = 0;
            _nextSummary = 0;
        }
    }
}
#endif
