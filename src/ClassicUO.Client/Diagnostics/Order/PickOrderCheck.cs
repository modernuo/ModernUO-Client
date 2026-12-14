#if CUO_DEVTOOLS
// Compares the walk's pick by bare base key with the pick by drawn depth (PickDrawnOrder); switch pick_drawn_order,
// CUO_PICK_ORDER_CHECK=1. Lifetime: TEMPORARY; delete with the bare-key compare and the pick_drawn_order switch.
using System;
using System.Diagnostics;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Utility.Logging;

namespace ClassicUO.OrderDiagnostics;

internal static class PickOrderCheck
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("CUO_PICK_ORDER_CHECK") == "1";

    private const int MAX_LOGGED = 40;
    private static long _compares, _mismatches;
    private static int _logged;
    private static long _nextSummary;

    internal static long Mismatches => _mismatches;

    /// <summary>Two objects under the cursor: whether the later one (<paramref name="obj"/>) takes the selection by bare
    /// key (<paramref name="old"/>) and by drawn depth (<paramref name="drawn"/>), with both drawn depths.</summary>
    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(GameObject obj, GameObject prev, bool old, bool drawn, float objDrawn, float prevDrawn, bool switchOn)
    {
        if (!On)
        {
            return;
        }

        _compares++;

        if (old != drawn)
        {
            _mismatches++;

            if (_logged++ < MAX_LOGGED)
            {
                GameObject oldPick = old ? obj : prev, drawnPick = drawn ? obj : prev;
                Log.Warn($"[pick-order] MISMATCH bare key picks {Describe(oldPick)}, drawn depth picks {Describe(drawnPick)}: " +
                         $"{Describe(obj)} key {obj.CalculateDepthZ():0.00} drawn {objDrawn:0.00} vs {Describe(prev)} key {prev.CalculateDepthZ():0.00} drawn {prevDrawn:0.00} (pick_drawn_order={switchOn})");
            }
        }

        long now = Environment.TickCount64;

        if (now >= _nextSummary)
        {
            _nextSummary = now + 5000;
            Log.Info($"[pick-order] summary pick_drawn_order={(switchOn ? "on" : "off")} compares {_compares} mismatches {_mismatches}");
        }
    }

    private static string Describe(GameObject o) =>
        $"{o.GetType().Name} 0x{(o as Entity)?.Serial ?? 0:X8} graphic 0x{o.Graphic:X4} at {o.X},{o.Y},{o.Z}";

    /// <summary>Tests: zero the counters.</summary>
    internal static void Reset()
    {
        _compares = _mismatches = 0;
        _logged = 0;
        _nextSummary = 0;
    }
}
#endif
