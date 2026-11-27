#if CUO_DEVTOOLS
// Checks the keyed group path against the explicit directory; render_group_metadata / CUO_RENDER_GROUP_CHECK=1.
// TEMPORARY: remove after the group lookup switch completes its default-on proving period.
using System;
using System.Diagnostics;
using ClassicUO.Game.Map;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.RenderDiagnostics;

internal static class RenderGroupIndexCheck
{
    internal static readonly bool Enabled = Environment.GetEnvironmentVariable("CUO_RENDER_GROUP_CHECK") == "1";
    private static long _checks, _mismatches;

    internal static bool Matches(RenderGroupIndex index, in PlacementKey key, bool actual, in RenderGroupBinding binding)
    {
        bool expected = Reference(index, key, out var reference);
        return expected == actual && (!expected || reference == binding);
    }

    private static bool Reference(RenderGroupIndex index, in PlacementKey key, out RenderGroupBinding reference)
    {
        bool expected = false;
        reference = default;
        if (index.IsBlockResident(key.Block))
            foreach (var r in index.CheckPlacements.Records)
                if (r.Key == key)
                {
                    foreach (var t in index.CheckCatalog.Templates)
                        if (t.Id == r.Template)
                            reference = new(new(false, index.Facet, r.Group), r.Template, r.Member, t.Members[r.Member]);
                    expected = true;
                    break;
                }
        return expected;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(RenderGroupIndex index, in PlacementKey key, bool actual, in RenderGroupBinding binding)
    {
        if (!Enabled) return;
        bool expected = Reference(index, key, out var reference);
        if (expected != actual || (expected && reference != binding))
        {
            if (++_mismatches <= 32) Log.Warn($"CUO_RENDER_GROUP_CHECK switch={index.Enabled} key={key} expected={expected}/{reference} actual={actual}/{binding}");
        }
        if ((++_checks & 4095) == 0) Log.Info($"CUO_RENDER_GROUP_CHECK switch={index.Enabled} checks={_checks} mismatches={_mismatches}");
    }
}
#endif
