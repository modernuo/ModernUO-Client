#if CUO_DEVTOOLS
// Captures every mobile/effect observation between explicit ordercheck begin/end checkpoints.
// Controls: the same one-time controls as OrderInvariantCheck. Lifetime: LONG-LIVED invariant evidence.
using System;
using System.Diagnostics;
using ClassicUO.Game.Scenes;
using ClassicUO.Utility.Logging;

namespace ClassicUO.OrderDiagnostics;

internal readonly record struct OrderPoseKey(int Mount, int Body, int Facing, int EffectX,
    int EffectY, int Graphic, bool Gpu, bool Enabled, int Mobile = 0, int ChosenMobile = 0);

internal struct OrderPoseEntry
{
    internal OrderPoseKey Key;
    internal long Checked, Adjusted, Conflict, ConflictNearest, ConflictIntact, Impossible, ResolvedSplit, Blocked, Split, Crossings, Parity;
}

// Fixed storage, reset by count rather than reallocating. Entries remain readable after End.
internal sealed class OrderPoseAccumulator
{
    private readonly OrderPoseEntry[] _entries;
    internal string Id { get; private set; }
    internal bool Active { get; private set; }
    internal int Count { get; private set; }
    internal long Overflow { get; private set; }
    internal long Errors { get; private set; }
    internal ReadOnlySpan<OrderPoseEntry> Entries => _entries.AsSpan(0, Count);

    internal OrderPoseAccumulator(int capacity)
    {
        if (capacity is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(capacity));
        _entries = new OrderPoseEntry[capacity];
    }

    internal bool Begin(string id)
    {
        if (Active) { Errors++; return false; }
        Id = id;
        Active = true;
        Count = 0;
        Overflow = Errors = 0;
        return true;
    }

    internal bool End(string id)
    {
        if (!Active || !string.Equals(Id, id, StringComparison.Ordinal)) { Errors++; return false; }
        Active = false;
        return true;
    }

    internal bool Record(OrderPoseKey key, EffectOrderDecision decision, bool split, int crossings, bool parity)
    {
        if (!Active) return true;
        int slot = 0;
        for (; slot < Count; slot++)
            if (_entries[slot].Key == key) break;
        if (slot == Count)
        {
            if (Count == _entries.Length) { Overflow++; Errors++; return false; }
            _entries[Count++] = new OrderPoseEntry { Key = key };
        }
        ref var c = ref _entries[slot];
        c.Checked++;
        c.Adjusted += decision is EffectOrderDecision.Adjusted or EffectOrderDecision.ConflictResolvedByNearest or EffectOrderDecision.ConflictResolvedIntact ? 1 : 0;
        c.Conflict += decision == EffectOrderDecision.MultiMobileConflict ? 1 : 0;
        c.ConflictNearest += decision == EffectOrderDecision.ConflictResolvedByNearest ? 1 : 0;
        c.ConflictIntact += decision == EffectOrderDecision.ConflictResolvedIntact ? 1 : 0;
        c.Impossible += decision == EffectOrderDecision.ConflictImpossible ? 1 : 0;
        bool resolvedSplit = split && decision is EffectOrderDecision.ConflictResolvedByNearest or EffectOrderDecision.ConflictResolvedIntact;
        c.ResolvedSplit += resolvedSplit ? 1 : 0;
        if (resolvedSplit) Errors++;
        c.Blocked += decision is EffectOrderDecision.ClampBlocked or EffectOrderDecision.LandFloorBlocked ? 1 : 0;
        c.Split += split ? 1 : 0;
        c.Crossings += crossings;
        c.Parity += parity ? 1 : 0;
        return true;
    }
}

internal static partial class OrderInvariantCheck
{
    private static readonly OrderPoseAccumulator _pose = new(4096);

    [Conditional("CUO_DEVTOOLS")]
    internal static void Pose(string[] args)
    {
        if (!On) return;
        if (args == null || args.Length != 2 || !ValidId(args[1]) || args[0] is not ("begin" or "end"))
        {
            PoseError("malformed_command");
            return;
        }
        string id = args[1];
        if (args[0] == "begin")
        {
            if (!_pose.Begin(id)) { PoseError("nested_begin"); return; }
            Log.Info($"[order-check-pose-begin] pose={id}");
            return;
        }
        if (!_pose.End(id)) { PoseError("mismatched_end"); return; }
        foreach (ref readonly var c in _pose.Entries)
        {
            ref readonly var k = ref c.Key;
            Log.Info($"[order-check-pose] pose={id} renderer={(k.Gpu ? "Gpu" : "Legacy")} switch={k.Enabled} mobile={unchecked((uint)k.Mobile)} chosen_mobile={unchecked((uint)k.ChosenMobile)} mount={k.Mount} body={k.Body} facing={k.Facing} effect_x={k.EffectX} effect_y={k.EffectY} graphic=0x{k.Graphic:X4} checked={c.Checked} adjusted={c.Adjusted} conflict={c.Conflict} conflict_nearest={c.ConflictNearest} conflict_intact={c.ConflictIntact} conflict_impossible={c.Impossible} resolved_split={c.ResolvedSplit} clamp_blocked={c.Blocked} split={c.Split} crossings={c.Crossings} parity={c.Parity}");
        }
        Log.Info($"[order-check-pose-end] pose={id} overflow={_pose.Overflow} errors={_pose.Errors}");
    }

    private static bool ValidId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 128) return false;
        foreach (char c in id) if (char.IsWhiteSpace(c)) return false;
        return true;
    }

    private static void PoseError(string reason) =>
        Log.Info($"[order-check-pose-error] pose={_pose.Id ?? "unknown"} error=1 reason={reason}");

    private static void ObservePose(int mount, int body, int facing, int x, int y, int graphic,
        bool gpu, bool enabled, EffectOrderDecision decision, bool split, int crossings, bool parity, int mobile, int chosenMobile)
    {
        if (!_pose.Record(new OrderPoseKey(mount, body, facing, x, y, graphic, gpu, enabled, mobile, chosenMobile), decision, split, crossings, parity)
            && _pose.Overflow == 1)
            PoseError("overflow");
    }
}
#endif
