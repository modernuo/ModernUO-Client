#if CUO_DEVTOOLS
// Checks placement lookup against the authored directory; render_metadata / CUO_RENDER_PLACEMENT_CHECK=1.
// TEMPORARY: retire with the placement lookup's fallback after default-on acceptance.
using System;
using System.Diagnostics;
using ClassicUO.Game.Map;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.RenderDiagnostics;

internal static class RenderPlacementPatchCheck
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("CUO_RENDER_PLACEMENT_CHECK") == "1";
    private static long _checks, _mismatches;

    internal static bool Matches(RenderPlacementPatchIndex index, in PlacementKey key, RenderContext context, in StaticVisualFacts actual)
    {
        StaticVisualFacts expected = default;
        if (index.IsBlockValid(key.Block))
            foreach (var row in index.Rows)
                if (row.Key == key && row.Context == context) { expected = row.Facts; break; }
        return expected == actual;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(RenderPlacementPatchIndex index, in PlacementKey key, RenderContext context, in StaticVisualFacts actual)
    {
        if (!Enabled) return;
        if (!Matches(index, key, context, actual) && ++_mismatches <= 32)
            Log.Warn($"CUO_RENDER_PLACEMENT_CHECK switch={index.Enabled} key={key} context={context} actual={actual}");
        if ((++_checks & 4095) == 0) Log.Info($"CUO_RENDER_PLACEMENT_CHECK switch={index.Enabled} checks={_checks} mismatches={_mismatches}");
    }
}
#endif
