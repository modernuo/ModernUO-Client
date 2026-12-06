#if CUO_DEVTOOLS
// Checks mobile-strip/effect splits, outside-endpoint scenery crossings and renderer verdict parity.
// OrderLogicalFrameCheck extends CUO_ORDER_CHECK to scenery, stacks and complete mobile units.
// Controls (read once): CUO_ORDER_CHECK / CUO_EFFECT_MOBILE_CHECK / CUO_EFFECT_SPLIT_DETECT=1.
// Lifetime: LONG-LIVED; retained submitted-geometry invariants.
using System;
using System.Diagnostics;
using System.Text;
using ClassicUO.Game;
using ClassicUO.Ecs;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.OrderDiagnostics;

internal static partial class OrderInvariantCheck
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("CUO_ORDER_CHECK") == "1"
        || Environment.GetEnvironmentVariable("CUO_EFFECT_MOBILE_CHECK") == "1"
        || Environment.GetEnvironmentVariable("CUO_EFFECT_SPLIT_DETECT") == "1";

    // Fixed counter storage and bounded logging; no per-pair strings outside sampled output.
    private struct Counts
    {
        internal int Mount, Body;
        internal bool Gpu, Enabled, Used;
        internal long Checked, Adjusted, Conflict, ConflictNearest, ConflictIntact, Impossible, ResolvedSplit, Blocked, Split, Crossings, Parity,
            SplitUnit, LandBlocked, LandCrossings, Frames;
        internal int Generation;
    }
    private static readonly Counts[] _counts = new Counts[2048];
    private static int _generation = -1, _ordinary, _flags, _details, _summaryCursor;
    private static readonly OrderInvariantMobiles _mobiles = new();
    private static long _nextSample, _nextSummary;
    private static bool _sample;

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(EffectMobileFrame frame, Rectangle bounds, float originalDepth,
        EffectOrderResult result, in EffectSpriteInput input, Point effectAnchor = default, bool lightning = false)
    {
        if (!On || frame == null) return;
        long now = Environment.TickCount64;
        if (_generation != frame.Generation)
        {
            _generation = frame.Generation;
            _ordinary = 0;
            _details = 0;
            _sample = now >= _nextSample;
            if (_sample) _nextSample = now + 200;
        }
        bool gpu = frame.Gpu && !lightning;
        bool enabled = EffectMobileOrder.On;
        frame.Query(bounds, out var strips, out var scenery);
        // A disjoint effect has no invariant pair and needs no opposite-renderer resolve.
        var opposite = strips.IsEmpty ? result : frame.Resolve(bounds, originalDepth, input.X,
            enabled, lightning ? false : !gpu, input.OrderOwner, effectAnchor, input.Y);
        OrderLogicalFrameCheck.EffectReference(gpu, bounds, result, opposite, lightning);
        var original = new EffectOrderResult(originalDepth, EffectMobileOrder.Key(originalDepth, input.X, 7), EffectOrderDecision.Unchanged);
        // A nearest result's scenery envelope belongs to the chosen owner for EVERY observed
        // mobile. Reuse that identical crossing count instead of rescanning scenery U times.
        int chosenCrossings = result.ChosenMobile == 0 ? -1 : OrderInvariantRules.Crossings(
            strips, scenery, result.ChosenMobile, bounds, original, result, gpu, frame.CameraKey);
        foreach (int mobileIndex in _mobiles.Select(frame, strips))
        {
            Mobile mobile = frame.Mobiles[mobileIndex];
            int owner = unchecked((int)mobile.Serial);
            var ownerPieces = frame.OwnerPieces(owner);
            OrderVerdict verdict = OrderInvariantRules.Evaluate(ownerPieces, owner, bounds, result, gpu, frame.CameraKey, tight: true);
            if (verdict == OrderVerdict.Disjoint) continue;
            OrderVerdict unitVerdict = OrderInvariantRules.Evaluate(ownerPieces, owner, bounds, result, gpu, frame.CameraKey);
            OrderVerdict other = OrderInvariantRules.Evaluate(ownerPieces, owner, bounds, opposite, lightning ? false : !gpu, frame.CameraKey, tight: true);
            // Land crossings caused by an adjustment (the land floor should leave none).
            int landCrossings = result.Ordered ? frame.LandCrossing(input.X, input.Y, originalDepth, result.Depth) : 0;
            int crossings = chosenCrossings >= 0 ? chosenCrossings
                : OrderInvariantRules.Crossings(strips, scenery, owner, bounds, original, result, gpu, frame.CameraKey);
            bool parity = !lightning && OrderInvariantRules.ParityMismatch(ownerPieces, owner, bounds, result, opposite, gpu, frame.CameraKey);
            Item mount = mobile.FindItemByLayer(Layer.Mount);
            int mountId = mount?.Graphic ?? 0;
            int body = Body(mobile, mountId);
            ref Counts count = ref Counter(mountId, body, gpu, enabled);
            count.Checked++;
            if (count.Generation != frame.Generation) { count.Generation = frame.Generation; count.Frames++; }
            count.SplitUnit += unitVerdict == OrderVerdict.Split ? 1 : 0;
            count.LandBlocked += result.Decision == EffectOrderDecision.LandFloorBlocked ? 1 : 0;
            count.LandCrossings += landCrossings;
            count.Adjusted += result.Ordered ? 1 : 0;
            count.Conflict += result.Decision == EffectOrderDecision.MultiMobileConflict ? 1 : 0;
            count.ConflictNearest += result.Decision == EffectOrderDecision.ConflictResolvedByNearest ? 1 : 0;
            count.ConflictIntact += result.Decision == EffectOrderDecision.ConflictResolvedIntact ? 1 : 0;
            count.Impossible += result.Decision == EffectOrderDecision.ConflictImpossible ? 1 : 0;
            count.ResolvedSplit += verdict == OrderVerdict.Split && result.Decision is EffectOrderDecision.ConflictResolvedByNearest or EffectOrderDecision.ConflictResolvedIntact ? 1 : 0;
            count.Blocked += result.Decision is EffectOrderDecision.ClampBlocked or EffectOrderDecision.LandFloorBlocked ? 1 : 0;
            count.Split += verdict == OrderVerdict.Split ? 1 : 0;
            count.Crossings += crossings;
            count.Parity += parity ? 1 : 0;
            ObservePose(mountId, body, (byte)mobile.Direction & 7, input.X, input.Y, input.Graphic,
                gpu, enabled, result.Decision, verdict == OrderVerdict.Split, crossings, parity, owner, result.ChosenMobile);
            bool flagged = verdict == OrderVerdict.Split || crossings != 0 || parity || landCrossings != 0
                || result.Decision is EffectOrderDecision.ClampBlocked or EffectOrderDecision.MultiMobileConflict or EffectOrderDecision.ConflictImpossible;
            if (_sample && _ordinary++ < 8)
                Log.Info($"[order-check] renderer={(gpu ? "Gpu" : "Legacy")} switch={enabled} mobile={mobile.Serial} chosen_mobile={unchecked((uint)result.ChosenMobile)} mount={mountId} body={body} rider_body={mobile.Graphic} facing={(byte)mobile.Direction & 7} mobile_x={mobile.X} mobile_y={mobile.Y} mobile_z={mobile.Z} effect_x={input.X} effect_y={input.Y} effect_z={input.Z} graphic=0x{input.Graphic:X4} frame=0x{input.AnimGraphic:X4} blend={input.Blend} checked=1 adjusted={(result.Ordered ? 1 : 0)} conflict={(result.Decision == EffectOrderDecision.MultiMobileConflict ? 1 : 0)} conflict_nearest={(result.Decision == EffectOrderDecision.ConflictResolvedByNearest ? 1 : 0)} conflict_intact={(result.Decision == EffectOrderDecision.ConflictResolvedIntact ? 1 : 0)} conflict_impossible={(result.Decision == EffectOrderDecision.ConflictImpossible ? 1 : 0)} resolved_split={(verdict == OrderVerdict.Split && result.Decision is EffectOrderDecision.ConflictResolvedByNearest or EffectOrderDecision.ConflictResolvedIntact ? 1 : 0)} clamp_blocked={(result.Decision is EffectOrderDecision.ClampBlocked or EffectOrderDecision.LandFloorBlocked ? 1 : 0)} land_blocked={(result.Decision == EffectOrderDecision.LandFloorBlocked ? 1 : 0)} split={(verdict == OrderVerdict.Split ? 1 : 0)} split_unit={(unitVerdict == OrderVerdict.Split ? 1 : 0)} land_crossings={landCrossings} crossings={crossings} parity={(parity ? 1 : 0)}");
            if (flagged && _flags < 64 && _details < 1)
            {
                _flags++;
                _details++;
                Detail(frame, mobile, bounds, originalDepth, result, input, gpu, enabled, verdict, other, crossings);
            }
        }
        if (now >= _nextSummary)
        {
            _nextSummary = now + 2000;
            // Rotate through at most 8 used buckets per interval. Counts/pose evidence are never
            // sampled away; only formatting/output is bounded, even after a long-running session.
            int written = 0;
            for (int visited = 0; visited < _counts.Length && written < 8; visited++)
            {
                ref readonly Counts c = ref _counts[_summaryCursor];
                _summaryCursor = (_summaryCursor + 1) % _counts.Length;
                if (c.Used)
                {
                    written++;
                    Log.Info($"[order-check-summary] renderer={(c.Gpu ? "Gpu" : "Legacy")} switch={c.Enabled} mount={c.Mount} body={c.Body} checked={c.Checked} adjusted={c.Adjusted} conflict={c.Conflict} conflict_nearest={c.ConflictNearest} conflict_intact={c.ConflictIntact} conflict_impossible={c.Impossible} resolved_split={c.ResolvedSplit} clamp_blocked={c.Blocked} land_blocked={c.LandBlocked} split={c.Split} split_unit={c.SplitUnit} land_crossings={c.LandCrossings} crossings={c.Crossings} parity={c.Parity} frames={c.Frames}");
                }
            }
        }
    }

    private static int Body(Mobile mobile, int mount)
    {
        if (mount != 0 && MobileEntityLookup.TryGet(mobile, out var entity))
            return EcsRead.Get<AnimationState>(entity).MountBody;
        return mobile.Graphic;
    }

    private static ref Counts Counter(int mount, int body, bool gpu, bool enabled)
    {
        int slot = (int)((uint)HashCode.Combine(mount, body, gpu, enabled) % (uint)(_counts.Length - 1));
        for (int n = 0; n < _counts.Length - 1; n++)
        {
            ref Counts c = ref _counts[slot];
            if (!c.Used)
            {
                c = new Counts { Used = true, Mount = mount, Body = body, Gpu = gpu, Enabled = enabled };
                return ref c;
            }
            if (c.Mount == mount && c.Body == body && c.Gpu == gpu && c.Enabled == enabled) return ref c;
            slot = (slot + 1) % (_counts.Length - 1);
        }
        // Explicit overflow bucket, never attribute an exhausted table to an unrelated mount.
        _counts[^1].Used = true;
        _counts[^1].Mount = -1;
        return ref _counts[^1];
    }

    private static void Detail(EffectMobileFrame frame, Mobile mobile, Rectangle bounds, float depth,
        EffectOrderResult result, in EffectSpriteInput input, bool gpu, bool enabled,
        OrderVerdict verdict, OrderVerdict other, int crossings)
    {
        var text = new StringBuilder(512);
        text.Append($"renderer={(gpu ? "Gpu" : "Legacy")} switch={enabled} serial={mobile.Serial} chosen_mobile={unchecked((uint)result.ChosenMobile)} blocking_mobile={unchecked((uint)result.BlockingMobile)} mount={mobile.FindItemByLayer(Layer.Mount)?.Graphic ?? 0} body={Body(mobile, mobile.FindItemByLayer(Layer.Mount)?.Graphic ?? 0)} rider_body={mobile.Graphic} facing={(byte)mobile.Direction & 7} mobile=({mobile.X},{mobile.Y},{mobile.Z}) effect=({input.X},{input.Y},{input.Z}) graphic=0x{input.Graphic:X4} frame=0x{input.AnimGraphic:X4} blend={input.Blend} kind={input.Kind} angle={input.Angle} E={depth:R} adjusted_E={result.Depth:R} key={result.Key} decision={result.Decision} verdict={verdict} other_renderer_verdict={other} crossings={crossings} strips=");
        int written = 0;
        foreach (ref readonly var strip in frame.Strips)
        {
            if (strip.Owner != unchecked((int)mobile.Serial)) continue;
            text.Append($"[{strip.Depth:R},x={strip.TileX},rank={strip.Rank},M={strip.Anchor:R},overlap={bounds.Intersects(strip.Bounds)},pass={EffectMobileOrder.Passes(result, strip, gpu, frame.CameraKey)}]");
            if (++written == 64) { text.Append("...bounded"); break; }
        }
        Report(OrderCategory.MobileStrips, OrderPartner.Effect,
            result.Decision == EffectOrderDecision.ConflictImpossible ? "conflict_impossible" : "uniform_effect_order", text.ToString());
    }

    // Named allowances never suppress raw split counts.
    internal static void Report(OrderCategory category, OrderPartner partner, string rule, string detail) =>
        Log.Info($"[order-check-flag] category={category} partner={partner} rule={rule} allowed={OrderInvariantRules.IsAllowed(category, partner, rule)} {detail}");
}
#endif
