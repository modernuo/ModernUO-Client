# Effect/mobile conflict policy

Owner decision: 2026-11-26. Switch: `effect_mobile_order` (default off).

The ordinary common-envelope resolver runs first. If overlapping mobile units have no common
legal depth, select the effect's live mobile source when that mobile overlaps the effect.
Lightning keeps its mobile attachment identity separately from its ordinary gump draw input;
drag effects use proximity, since their source is only a light source.

Otherwise minimize squared Euclidean screen distance between the effect draw anchor and the
mobile composite anchor. Exact distance ties choose the smaller **unsigned** mobile serial.
Use the same current integer draw coordinate system for both anchors: mobile `GeoAnchor`
includes movement and seated offsets, without the mount's rider-only offset. Ordinary effect
anchors are the selected art draw point plus `(22,22)`, including the effect's offsets;
lightning uses its gump draw point. Camera translation cancels from the distance. Sprite sizes,
trimming and enumeration order do not affect the metric.

Resolve against every strip of the chosen mobile, including strips outside the overlap
rectangle. Keep its original anchor-side comparison: equal quantized depths put the mobile in
front (option A). Place the effect one scalar quantum (`0.01`) or packed-key step beyond the
appropriate whole-unit endpoint. The ordinary scenery and GPU window/saturation guards still
apply. An already-correct endpoint is a valid resolution.

Before accepting, check every strip of every overlapping mobile for a uniform pass result.
Other mobiles may be wholly misordered. If the chosen endpoint splits another mobile, or its
endpoint is blocked by scenery/window constraints, return an unresolved `MultiMobileConflict`
with the chosen and blocking mobile serials. Do not flip the chosen mobile's anchor-side
decision. This uses the owner's explicit “or report it” provision; an unresolved report remains
a failing acceptance gate and never becomes a zero-split exemption.

`ConflictResolvedByNearest` uses the same explicit GPU-key submission marker as `Adjusted`.
Checker aggregates count it as adjusted and separately as `conflict_nearest`; `conflict` counts
only unresolved cases. These are mobile/effect observation counts, rather than unique effects.
Pose aggregates preserve observed and chosen serials. The detector binds target coverage to
the driver's `player_serial`, so another mount with the same appearance cannot satisfy target
overlap. Ambient observations retain their own counters and all invariant failures.

The contiguous per-mobile scans from `d853af8f1` remain. Conflict selection and validation add a
fixed number of linear scans, with no resolver allocation. Snapshot records retain eight extra
bytes per piece capacity, across both mobile and scenery arrays. Devtools fixed checker tables
grow by approximately 80 KiB. CPU/frame cost and device allocations remain unmeasured.

Unit fixtures include the recorded overlapping depths from mount-016-legacy:13019–13020 and
frame metadata from the current pack for the three missing poses (3E94/facing3/behind,
3EBD/facing7/behind, 3EE4/facing0/own), with rider/NPC and two-mounted variants. Logged strips
did not contain bounds or nonoverlapping pieces; that captured regression explicitly uses a
controlled overlap rectangle. Pack-derived fixtures prove CPU geometry overlap, not device
coverage. The next coordinator batch must repeat all 63 mount geometries, conflict fixtures,
OFF decoded-pixel parity and warmed allocation/GC checks on both renderers. Needs are appended
to the external batch-next needs file. No client/bench jobs were run by this builder.
