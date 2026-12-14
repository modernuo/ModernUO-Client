#if CUO_DEVTOOLS
// Runs the walk's pick by bare base key and the pick by drawn depth (PickDrawnOrder) side by side and compares their final
// picks once per walk; switch pick_drawn_order, CUO_PICK_ORDER_CHECK=1. Lifetime: TEMPORARY; delete with the bare-key
// compare and the pick_drawn_order switch.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.OrderDiagnostics;

internal static class PickOrderCheck
{
    private static readonly bool s_env = Environment.GetEnvironmentVariable("CUO_PICK_ORDER_CHECK") == "1";

    /// <summary>Tests: the check (null: the environment).</summary>
    internal static bool? OverrideForTests;

    internal static bool On => OverrideForTests ?? s_env;

    private const int MAX_LOGGED = 40, MAX_PAIRS = 1024;

    // this walk: each chain's winner (the drawn chain keeps its winner's depth, as PickDrawnOrder does) and the hits
    private static GameObject _old, _drawn;
    private static float _drawnDepth;
    private static int _hits;

    // walks with at least one hit, hits, walks whose final picks differ, walks whose selection is not the switch's chain;
    // the distinct (bare, drawn) pairs logged
    private static long _frames, _picks, _mismatchFrames, _chainErrors;
    private static int _logged;
    private static long _nextSummary;
    private static readonly HashSet<long> _pairs = new HashSet<long>();

    internal static long Frames => _frames;
    internal static long Picks => _picks;
    internal static long MismatchFrames => _mismatchFrames;
    internal static long ChainErrors => _chainErrors;
    internal static int DistinctPairs => _pairs.Count;
    internal static int Logged => _logged;

    [Conditional("CUO_DEVTOOLS")]
    internal static void BeginWalk()
    {
        if (!On)
        {
            return;
        }

        _old = _drawn = null;
        _hits = 0;
    }

    /// <summary>A hit under the cursor: both chains take it as their compare decides.</summary>
    [Conditional("CUO_DEVTOOLS")]
    internal static void Hit(GameObject obj)
    {
        if (!On)
        {
            return;
        }

        _hits++;

        if (_old == null || obj.CalculateDepthZ() >= _old.CalculateDepthZ())
        {
            _old = obj;
        }

        float d = PickDrawnOrder.DrawnDepth(obj, SelectedObject.TranslatedMousePositionByViewport);

        if (_drawn == null || d >= _drawnDepth)
        {
            _drawn = obj;
            _drawnDepth = d;
        }
    }

    /// <summary>End of the walk: the two final picks compared, and the selection against the chain of the switch state.</summary>
    [Conditional("CUO_DEVTOOLS")]
    internal static void EndWalk(GameObject selected, bool switchOn)
    {
        if (!On || _hits == 0)
        {
            return;
        }

        _frames++;
        _picks += _hits;
        _hits = 0;
        GameObject expected = switchOn ? _drawn : _old;

        if (!ReferenceEquals(selected, expected))
        {
            _chainErrors++;

            if (_logged++ < MAX_LOGGED)
            {
                Log.Warn($"[pick-order] CHAIN selection {Describe(selected)} is not the {(switchOn ? "drawn-depth" : "bare-key")} pick {Describe(expected)} (pick_drawn_order={switchOn})");
            }
        }

        if (!ReferenceEquals(_old, _drawn))
        {
            _mismatchFrames++;
            long pair = (long)RuntimeHelpers.GetHashCode(_old) << 32 | (uint)RuntimeHelpers.GetHashCode(_drawn);

            // one line per (bare, drawn) pair: a conflict that stays under the cursor is logged once
            if (_pairs.Count < MAX_PAIRS && _pairs.Add(pair) && _logged++ < MAX_LOGGED)
            {
                Point mouse = SelectedObject.TranslatedMousePositionByViewport;
                Log.Warn($"[pick-order] MISMATCH bare key picks {Describe(_old)} (key {_old.CalculateDepthZ():0.00}, drawn {PickDrawnOrder.DrawnDepth(_old, mouse):0.00}), " +
                         $"drawn depth picks {Describe(_drawn)} (key {_drawn.CalculateDepthZ():0.00}, drawn {_drawnDepth:0.00}) (pick_drawn_order={switchOn})");
            }
        }

        _old = _drawn = null;
        long now = Environment.TickCount64;

        if (now >= _nextSummary)
        {
            _nextSummary = now + 5000;
            Log.Info(Summary(switchOn));
        }
    }

    /// <summary>The summary line: walks with a pick, hits, walks whose final picks differ (distinct pairs), walks whose
    /// selection is not the switch's chain, and the switch state.</summary>
    internal static string Summary(bool switchOn) =>
        $"[pick-order] summary pick_drawn_order={(switchOn ? "on" : "off")} walks {_frames} picks {_picks} mismatched walks {_mismatchFrames} (pairs {_pairs.Count}) chain errors {_chainErrors}";

    private static string Describe(GameObject o) => o == null ? "none" :
        $"{o.GetType().Name} 0x{(o as Entity)?.Serial ?? 0:X8} graphic 0x{o.Graphic:X4} at {o.X},{o.Y},{o.Z}";

    /// <summary>Tests: back to the start state.</summary>
    internal static void Reset()
    {
        _old = _drawn = null;
        _drawnDepth = 0;
        _hits = 0;
        _frames = _picks = _mismatchFrames = _chainErrors = 0;
        _logged = 0;
        _nextSummary = 0;
        _pairs.Clear();
        OverrideForTests = null;
    }
}
#endif
