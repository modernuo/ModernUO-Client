#if MUOC_DEVTOOLS
// Stress controls for gpu_art_starvation; retire with the switch after default-on validation.
using System;
using System.Diagnostics;
using Uo.Render;

namespace MUOC.Game.Scenes.Diagnostics;

internal static class ArtStarvationControls
{
    [Conditional("MUOC_DEVTOOLS")]
    internal static void Configure(WorldOptions options)
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("MUOC_GPU_ART_START_LAYERS"), out int start) && start > 0)
            options.Layers = start;
        if (int.TryParse(Environment.GetEnvironmentVariable("MUOC_GPU_ART_MAX_LAYERS"), out int max) && max > 0)
            options.LayersMax = max;
        if (int.TryParse(Environment.GetEnvironmentVariable("MUOC_GPU_ANIM_START_LAYERS"), out int animStart) && animStart > 0)
            options.AnimLayers = animStart;
        if (int.TryParse(Environment.GetEnvironmentVariable("MUOC_GPU_ANIM_MAX_LAYERS"), out int animMax) && animMax > 0)
            options.AnimLayersMax = animMax;
        options.ForceExpand = Environment.GetEnvironmentVariable("MUOC_GPU_ART_EXPAND") == "1";
    }
}
#endif
