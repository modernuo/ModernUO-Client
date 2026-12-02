#if MUOC_DEVTOOLS
// MUOC_TIEKEY_CHECK=1: independent Legacy-order winner reference, in either switch state.
// TEMPORARY: retire with the compatibility key only after default-on device acceptance.
using System.Diagnostics;

namespace Uo.Render.Diagnostics;

public static class TieOrderCheck
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("MUOC_TIEKEY_CHECK") == "1";
    struct Winners { public TiePrimitive Reference, Actual; public uint ActualOrder; }
    static Dictionary<int, Winners> Groups;
    static long _frames, _observations, _mismatches, _nextSummary;
    static long _equalKeyMismatches;
    static TieCheckAccounting _accounting;
    public static long Mismatches => _mismatches;
    public static long Observations => _observations;
    public static long EqualKeyMismatches => _equalKeyMismatches;

    // Deliberately independent of LegacyTieKey.CompareTo and the production heap's comparator.
    static bool Later(in LegacyTieKey a, in LegacyTieKey b)
    {
        if (a.Stage != b.Stage) return a.Stage > b.Stage;
        if (a.ChunkX != b.ChunkX) return a.ChunkX > b.ChunkX;
        if (a.ChunkY != b.ChunkY) return a.ChunkY > b.ChunkY;
        if (a.Draw != b.Draw) return a.Draw > b.Draw;
        if (a.Priority != b.Priority) return a.Priority > b.Priority;
        if (a.Kind != b.Kind) return a.Kind > b.Kind;
        if (a.Sequence != b.Sequence) return a.Kind < 2 ? a.Sequence < b.Sequence : a.Sequence > b.Sequence;
        return a.Layer > b.Layer;
    }

    public static int Compare(ReadOnlySpan<TiePrimitive> primitives, ReadOnlySpan<TieDraw> draws, bool explicitOrder, bool log = false)
    {
        if (primitives.Length != draws.Length) throw new ArgumentException("Tie checker roster differs from submitted list");
        Groups ??= new();
        Groups.Clear();
        for (int i = 0; i < primitives.Length; i++)
        {
            var p = primitives[i];
            if (!p.Opaque) continue;
            _observations++;
            if (!Groups.TryGetValue(p.Primary, out var winners))
                winners = new() { Reference = p, Actual = p, ActualOrder = draws[i].Order };
            else
            {
                if (Later(p.Key, winners.Reference.Key)) winners.Reference = p;
                bool wins = explicitOrder ? draws[i].Order > winners.ActualOrder
                    : p.CompatibilityDepth > winners.Actual.CompatibilityDepth ||
                      p.CompatibilityDepth == winners.Actual.CompatibilityDepth && p.CompatibilityOrder < winners.Actual.CompatibilityOrder;
                if (wins) { winners.Actual = p; winners.ActualOrder = draws[i].Order; }
            }
            Groups[p.Primary] = winners;
        }
        int mismatches = 0;
        foreach (var pair in Groups)
        {
            var winners = pair.Value;
            if (winners.Reference.Instance == winners.Actual.Instance) continue;
            mismatches++; _mismatches++;
            bool equalKey = winners.Reference.Key == winners.Actual.Key;
            if (equalKey) _equalKeyMismatches++;
            if (log && _mismatches <= 32)
                Console.Error.WriteLine($"[tiekey-check] switch={explicitOrder} D={pair.Key} object={winners.Actual.Instance} expected_object={winners.Reference.Instance} observed_X={winners.Actual.TileX} expected_X={winners.Reference.TileX} observed_ordinal={winners.Actual.TileOrdinal} expected_ordinal={winners.Reference.TileOrdinal} actual_key={winners.Actual.Key} legacy_key={winners.Reference.Key} packed={winners.Actual.CompatibilityDepth} order={winners.ActualOrder} key_relation={(equalKey ? "equal" : "different")}");
        }
        return mismatches;
    }

    [Conditional("MUOC_DEVTOOLS")]
    public static void RefuseModel(bool requested, bool geo, bool land)
    {
        if (!Enabled) return;
        long now = Environment.TickCount64;
        if (now < _nextSummary) return;
        _nextSummary = now + 5000;
        Console.Error.WriteLine($"[tiekey-check] summary switch=false requested={requested} unsupported_model={(geo ? "GEO" : "LAND_SURFACE")} coverage=incomplete observations=0");
    }

    [Conditional("MUOC_DEVTOOLS")]
    public static void Observe(ReadOnlySpan<TiePrimitive> primitives, ReadOnlySpan<TieDraw> draws, bool explicitOrder,
        long outOfDomain, long missingReference, bool requested = false)
    {
        if (!Enabled) return;
        _frames++;
        long before = _observations, beforeEqual = _equalKeyMismatches;
        int mismatches = Compare(primitives, draws, explicitOrder, true);
        _accounting.Record(requested, explicitOrder, _observations - before, mismatches, _equalKeyMismatches - beforeEqual);
        long now = Environment.TickCount64;
        if (now < _nextSummary) return;
        _nextSummary = now + 5000;
        Console.Error.WriteLine($"[tiekey-check] summary switch={explicitOrder} requested={requested} frames={_frames} observations={_observations} mismatches={_mismatches} out_of_domain={outOfDomain} missing_reference={missingReference} equal_key_identities={_equalKeyMismatches} off={_accounting.Off} transition={_accounting.Transition} effective_on={_accounting.EffectiveOn} interval_mode={_accounting.Category} interval={_accounting.Interval}");
    }
}
#endif
