using System;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using ClassicUO.Utility.Logging;
using Uo.Render;

namespace ClassicUO.Game.Scenes
{
    internal static class LandSurfaceClip
    {
#if CUO_DEVTOOLS
        private static readonly bool? Env = Environment.GetEnvironmentVariable("CUO_LAND_SURFACE_CLIP") switch
        {
            "1" => true, "0" => false, _ => null
        };
#endif
        internal static bool? OverrideForTests;
        public static bool Requested
        {
            get
            {
                if (OverrideForTests.HasValue) return OverrideForTests.Value;
#if CUO_DEVTOOLS
                if (Env.HasValue) return Env.Value;
#endif
                return Settings.GlobalSettings?.LandSurfaceClip == true;
            }
        }

        private static string _legacyReason, _gpuReason;
        public static void Report(bool gpu, string reason, bool requested)
        {
            ref string previous = ref (gpu ? ref _gpuReason : ref _legacyReason);
            string state = reason ?? "active";
            if (previous == state) return;
            previous = state;
            if (requested || state != "disabled")
                Log.Info($"[land-surface-clip] renderer={(gpu ? "Gpu" : "Legacy")} requested={requested} effective={reason == null} reason={state}");
        }

        internal static string LegacyBackendReason(string backend) =>
            backend == "SDLGPU" || RendererSelection.IsOurSdlGpu(backend) ? null : "target format: unvalidated Legacy backend";

        // X/Y identify the north corner; sprite bases lie at the tile centre (+1).
        // Elevation cancels out of q. Only the horizontal walk/effect offset contributes.
        // Phase 2b replaces this receiver; shadows currently use the body's physical anchor.
        public static float ShadowCasterAnchor(GameObject caster) => Anchor(caster);

        public static float Anchor(GameObject obj) => obj.X + obj.Y + 1f + obj.ScreenOffset.Y / 22f;
    }
}
