#if MUOC_DEVTOOLS
// Checks the live Legacy land replay and reports predicate candidates; MUOC_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System;
using System.Diagnostics;
using MUOC.Utility.Logging;

namespace MUOC.Game.Scenes;

internal static class LandClipCheck
{
    private static readonly string Env = Environment.GetEnvironmentVariable("MUOC_LAND_CLIP_CHECK");
    internal static readonly bool Enabled = Env == "every" || int.TryParse(Env, out int n) && n > 0;
    private static readonly int Period = Env == "every" ? 1 : int.TryParse(Env, out int n) && n > 1 ? n : 300;
    private static long _frames, _objects, _candidates, _mismatches;
    private static bool _surface;

    [Conditional("MUOC_DEVTOOLS")]
    internal static void BeginLegacy()
    {
        if (!Enabled) return;
        _surface = false;
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void SurfaceSubmitted()
    {
        if (!Enabled) return;
        _surface = true;
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void Object(bool active, bool include = true)
    {
        if (!Enabled || !include) return;
        _objects++;
        if (active) _candidates++;
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void BeginObject(MUOC.Game.GameObjects.GameObject obj)
    {
        if (!Enabled) return;
        bool effect = obj is MUOC.Game.GameObjects.GameEffect;
        MUOC.Graphics.GfxBlend? blend = obj is MUOC.Game.GameObjects.LightningEffect ? MUOC.Graphics.GfxBlend.Additive
            : obj is MUOC.Game.GameObjects.GameEffect e && obj is not MUOC.Game.GameObjects.DragEffect
                ? MUOC.Game.GameObjects.GameEffect.BlendStateOf(e.Blend) : null;
        MUOC.Renderer.UltimaBatcher2D.LandQueueCheck.Object($"{obj.GetType().Name}:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj):X8}@{obj.X},{obj.Y},{obj.Z}", effect, blend ?? MUOC.Graphics.GfxBlend.AlphaBlend);
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void EndObject()
    {
        if (Enabled) MUOC.Renderer.UltimaBatcher2D.LandQueueCheck.EndObject();
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void Frame(bool gpu, bool active, bool requested)
    {
        if (!Enabled) return;
        if (!gpu) MUOC.Renderer.UltimaBatcher2D.LandBatchCheck.Frame(requested, active);
        if (!gpu && active && !_surface)
        {
            if (++_mismatches <= 20) Log.Warn($"[land-clip-check] path=Legacy ordinal=land/object-boundary requested={requested} active={active} surface=missing expected=submitted");
        }
        if (++_frames == 1 || _frames % Period == 0)
            Log.Info($"[land-clip-check] renderer={(gpu ? "Gpu" : "Legacy")} requested={requested} active={active} frames={_frames} objects={_objects} land_predicate_objects={_candidates} mismatches={_mismatches}");
    }
}
#endif
