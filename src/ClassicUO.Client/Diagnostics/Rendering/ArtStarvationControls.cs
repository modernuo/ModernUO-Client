#if CUO_DEVTOOLS
// Stress controls for gpu_art_starvation; retire with the switch after default-on validation.
using System;
using System.Diagnostics;
using Uo.Render;

namespace ClassicUO.Game.Scenes.Diagnostics;

internal static class ArtStarvationControls
{
    [Conditional("CUO_DEVTOOLS")]
    internal static void Configure(WorldOptions options)
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("CUO_GPU_ART_START_LAYERS"), out int start) && start > 0)
            options.Layers = start;
        if (int.TryParse(Environment.GetEnvironmentVariable("CUO_GPU_ART_MAX_LAYERS"), out int max) && max > 0)
            options.LayersMax = max;
        options.ForceExpand = Environment.GetEnvironmentVariable("CUO_GPU_ART_EXPAND") == "1";
    }
}
#endif
