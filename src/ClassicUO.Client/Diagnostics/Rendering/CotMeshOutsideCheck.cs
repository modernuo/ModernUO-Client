#if CUO_DEVTOOLS
// Checks cot_gradient_mesh_outside: each Legacy Gradient routing of a meshed piece against the old path's alpha, computed
// independently (Uo.Render.CotGradient from the profile radius), and that a piece the switch keeps on the chunk mesh is
// drawn there opaque with no shader circle. With the switch off it counts what the switch would move.
// Control (read once): CUO_COT_MESH_OUTSIDE_CHECK=1.
// Lifetime: TEMPORARY; delete with the transparent-list routing of outside pieces once the switch has been default on.
using System;
using System.Diagnostics;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Scenes;

internal partial class GameScene
{
    internal static class CotMeshOutsideCheck
    {
        internal static bool On = Environment.GetEnvironmentVariable("CUO_COT_MESH_OUTSIDE_CHECK") == "1";

        /// <summary>Tests: where the lines go (null: the log).</summary>
        internal static Action<string> Sink;

        internal static long Routes, Outside, Moved, Mismatches, Frames;
        private static uint _frame;
        private static long _nextSummary;

        /// <summary>A meshed piece took the Gradient branch with <paramref name="alpha"/>; <paramref name="meshed"/>: it stays on the mesh.</summary>
        [Conditional("CUO_DEVTOOLS")]
        internal static void Route(GameScene scene, GameObject obj, byte alpha, bool meshed)
        {
            if (!On)
            {
                return;
            }

            if (scene._drawFrame != _frame)
            {
                _frame = scene._drawFrame;
                Frames++;
                SummaryWhenDue(scene);
            }

            Routes++;
            int radius = ProfileManager.CurrentProfile.CircleOfTransparencyRadius;
            byte old = Uo.Render.CotGradient.Alpha(obj.RealScreenPosition.X, obj.RealScreenPosition.Y - 44,
                scene._cotPlayerScreenPos.X, scene._cotPlayerScreenPos.Y, radius, true);
            bool switchOn = Settings.GlobalSettings.CotGradientMeshOutside;
            bool expected = switchOn && scene._gpuWorld == null && old == 0xFF;

            if (old == 0xFF)
            {
                Outside++;
            }

            if (meshed)
            {
                Moved++;
            }

            if (old != alpha || meshed != expected)
            {
                Mismatch(obj, $"route: old alpha {old}, production alpha {alpha}, meshed {meshed}, expected meshed {expected}, radius {radius}");
            }
        }

        /// <summary>A meshed piece was marked visible; <paramref name="moved"/>: the switch kept it from the transparent list.</summary>
        [Conditional("CUO_DEVTOOLS")]
        internal static void Meshed(GameScene scene, GameObject obj, MeshLayer layer, bool moved)
        {
            if (!On || !moved)
            {
                return;
            }

            ref var v = ref layer.Vertices[obj.MeshSpriteIndex];

            // the old path drew it at alpha 255 through StaticView, whose circle flag has no effect with the Gradient
            // radius uniform at 0; the mesh must draw it fully opaque and unflagged
            if (obj.AlphaHue != 0xFF || v.Hue0.Z != 1f || v.Hue3.Z != 1f)
            {
                Mismatch(obj, $"mesh: alpha {obj.AlphaHue}, vertex alpha {v.Hue0.Z}/{v.Hue3.Z}, expected 255 and 1");
            }
        }

        private static void Mismatch(GameObject obj, string what)
        {
            if (++Mismatches <= 16)
            {
                Write($"[cot-mesh-outside-check] mismatch {obj.GetType().Name} 0x{obj.Graphic:X4} at {obj.X},{obj.Y},{obj.Z}: {what} " +
                      $"(switch {Settings.GlobalSettings.CotGradientMeshOutside})");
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
                Write($"[cot-mesh-outside-check] switch {Settings.GlobalSettings.CotGradientMeshOutside} legacy {scene._gpuWorld == null} " +
                      $"radius {ProfileManager.CurrentProfile.CircleOfTransparencyRadius}: frames {Frames}, gradient routes {Routes} " +
                      $"({Routes / Math.Max(1, Frames)}/frame), outside {Outside} ({Outside / Math.Max(1, Frames)}/frame), " +
                      $"kept on mesh {Moved}, mismatches {Mismatches}");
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

        /// <summary>Tests: clears the counters.</summary>
        internal static void Reset()
        {
            Routes = Outside = Moved = Mismatches = Frames = 0;
            _frame = 0;
            _nextSummary = 0;
        }
    }
}
#endif
