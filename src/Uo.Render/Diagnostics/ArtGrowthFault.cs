#if MUOC_DEVTOOLS
// Growth-failure stress injection; MUOC_GPU_ART_FAIL_GROW=1. TEMPORARY: retire with gpu_art_starvation.
using System.Diagnostics;

namespace Uo.Render.Diagnostics;

internal static class ArtGrowthFault
{
    static readonly bool Fail = Environment.GetEnvironmentVariable("MUOC_GPU_ART_FAIL_GROW") == "1";
    [Conditional("MUOC_DEVTOOLS")]
    internal static void Inject(ref bool fail, bool art) => fail = art && Fail;
}
#endif
