#if CUO_DEVTOOLS
// Checks the live Legacy land replay and reports predicate candidates; CUO_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System;
using System.Diagnostics;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Scenes;

internal static class LandClipCheck
{
    private static readonly string Env = Environment.GetEnvironmentVariable("CUO_LAND_CLIP_CHECK");
    internal static readonly bool Enabled = Env == "every" || int.TryParse(Env, out int n) && n > 0;
    private static readonly int Period = Env == "every" ? 1 : int.TryParse(Env, out int n) && n > 1 ? n : 300;
    private static long _frames, _objects, _candidates, _mismatches;
    private static bool _surface;

    [Conditional("CUO_DEVTOOLS")]
    internal static void BeginLegacy()
    {
        if (!Enabled) return;
        _surface = false;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void SurfaceSubmitted()
    {
        if (!Enabled) return;
        _surface = true;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Object(bool active, bool include = true)
    {
        if (!Enabled || !include) return;
        _objects++;
        if (active) _candidates++;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void BeginObject(ClassicUO.Game.GameObjects.GameObject obj)
    {
        if (!Enabled) return;
        bool effect = obj is ClassicUO.Game.GameObjects.GameEffect;
        ClassicUO.Graphics.GfxBlend? blend = obj is ClassicUO.Game.GameObjects.LightningEffect ? ClassicUO.Graphics.GfxBlend.Additive
            : obj is ClassicUO.Game.GameObjects.GameEffect e && obj is not ClassicUO.Game.GameObjects.DragEffect
                ? ClassicUO.Game.GameObjects.GameEffect.BlendStateOf(e.Blend) : null;
        ClassicUO.Renderer.UltimaBatcher2D.LandQueueCheck.Object($"{obj.GetType().Name}:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj):X8}@{obj.X},{obj.Y},{obj.Z}", effect, blend ?? ClassicUO.Graphics.GfxBlend.AlphaBlend);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void EndObject()
    {
        if (Enabled) ClassicUO.Renderer.UltimaBatcher2D.LandQueueCheck.EndObject();
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Frame(bool gpu, bool active, bool requested)
    {
        if (!Enabled) return;
        if (!gpu) ClassicUO.Renderer.UltimaBatcher2D.LandBatchCheck.Frame(requested, active);
        if (!gpu && active && !_surface)
        {
            if (++_mismatches <= 20) Log.Warn($"[land-clip-check] path=Legacy ordinal=land/object-boundary requested={requested} active={active} surface=missing expected=submitted");
        }
        if (++_frames == 1 || _frames % Period == 0)
            Log.Info($"[land-clip-check] renderer={(gpu ? "Gpu" : "Legacy")} requested={requested} active={active} frames={_frames} objects={_objects} land_predicate_objects={_candidates} mismatches={_mismatches}");
    }
}
#endif
