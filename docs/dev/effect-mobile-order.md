# Effect ordering against mobiles

`effect_mobile_order` is a default-off settings switch for depth-key rendering. It gives each mobile one comparison anchor for effects while retaining its ordinary world strip depths. The anchor is `round(100 * (currentDrawDepth + 1))`; the effect uses its selected extraction depth after source and art offsets. The mobile wins equal anchors. Mount, rider, seated parts and equipment form one unit; shadows are excluded.

The CPU preparation collects current geometry before effects, including mobiles in the transparent list. GPU preparation uses the existing emission/cache/residency path without submitting another draw. Legacy uses current selection or the replayed/held look's depth recipes. Each replay applies the current base depth and tile, including during a step. Preparation and both sinks share one animation-sampling boundary, so uncached random actions keep their chosen state for the draw. Frame-end cleanup releases mobile references while retaining buffer capacity.

Only the strips whose bounds meet the effect's bounds constrain it (tight overlap); strips of the same unit that the effect does not meet cannot show a split. The requested side comes from tile geometry: an effect whose tile diagonal (`x + y`) is ahead of the mobile's tile is in front, one behind it is behind, and on the same diagonal the effect depth is compared with the anchor. An effect already on its requested side of every strip it meets keeps its submitted depth. Otherwise it moves just beyond the requested endpoint of the strips it meets. Legacy uses the rounded endpoint minus or plus `0.01`; GPU uses the endpoint packed key minus or plus one, carrying that key explicitly through effect resolution.

Land floor: an adjustment that lowers an effect below the land of its own tile or of the two tiles one diagonal ahead, which it passed at its original depth, keeps the original depth (`LandFloorBlocked`, counted with clamp-blocked). Without it, an effect moved behind a mount drew under the land ahead and showed a V-shaped bottom. The GPU comparison models the snapped camera and shader saturation. An unreachable boundary keeps the original effect depth and counts as clamp-blocked. Multiple overlapping units must have a common solution inside every unit's strip envelope extended by one quantum; otherwise the original depth is retained as a multi-mobile conflict.

An overlapping scenery candidate that changes its inclusive depth-test outcome in the one-quantum outside gap blocks the adjustment. Scenery inside the unit's strip envelope retains the cheap scalar compromise. Candidate bounds are conservative: animated static art is resolved, stretched land includes its whole quad, item and corpse extraction supplies actual sprite depths/ranks and bounds, Multi supplies boat offsets and custom-house depth adjustments, and baked scenery considers all eight possible tie ranks. These choices may increase clamp-blocked counts. A blocked result can still split and remains a detector failure. Neither a scalar adjustment nor a bounds detector proves visible-pixel ownership or translucent color parity.

With option A composition, ordinary GPU effects promote their tested low key lane so equal-primary opaque ties blend over the body. An explicit mobile-order adjustment instead carries an effect-only `Corners` marker through GPU resolution, preserving the selected endpoint plus or minus one packed key. Unadjusted, blocked and conflicting effects keep option A's ordinary tie rule. The marker excludes other instance layouts and adds no instance bytes. The checker applies the same distinction. This mobile-specific anchor rule can therefore give the mobile equality while the switch-off option A control keeps effect/opaque equality.

With `gpu_tie_order_explicit` effective, effect clamps use the shared `TieDepth` contract: a step is one canonical primary quantum, and late tie promotion is separate metadata rather than low packed bits. The order-preserving signed encoding keeps endpoint arithmetic valid through primary D=0. Ordinary alpha compares the saved opaque winner; an own-body shadow still loses equality. The explicit prototype currently refuses GEO and LAND_SURFACE combinations. See [GPU tie order](gpu-tie-order.md) for admission and remaining device gates.

Effects retain existing submission order, blending and depth-read-only behavior. Lightning still uses the batcher's inclusive comparison in both worlds. The geometric `depth_model` path has its own ordering and does not activate this rule.

## Developer checker

Enable any of `MUOC_ORDER_CHECK=1`, `MUOC_EFFECT_MOBILE_CHECK=1` or `MUOC_EFFECT_SPLIT_DETECT=1` before startup. The checker also prepares geometry with the settings switch off to measure the old split baseline. It is compiled only with `MUOC_DEVTOOLS`; shipping builds omit its state, controls and Conditional call sites.

Phase 1 implements mobile strips paired with effects. The framework names categories for multi-tile statics/multis, item stacks and equipment layers, and partners for effects/items/mobiles/statics. Future implementations must provide actual submitted pieces. The named allowance is scoped exactly to mobile strips paired with statics under `mobile_wall_order`; there is no general mobile exemption.

`[order-check]` records report observation deltas for checked, adjusted, conflict, clamp-blocked (including `land_blocked`), split, outside-gap crossings, land crossings caused by an adjustment (`land_crossings`) and renderer parity. `split` compares only the strips meeting the effect; `split_unit` keeps the earlier whole-unit comparison. Summaries add `frames`, the frames with at least one checked pair. They include renderer, switch, actual mount item/body, rider body, facing and effect tile/graphic/frame/blend. Sampling occurs at most every 200 ms, bounded to 64 ordinary records per sampled frame. The first 64 flagged pairs receive strip/anchor/key details. Cumulative per-mount summaries print every two seconds. For deterministic sweep evidence, driver commands `ordercheck begin <id>` and `ordercheck end <id>` accumulate every observation into a fixed-capacity table and emit complete `[order-check-pose]` records and a matching end marker. Overflow or malformed checkpoints are explicit failures. These records are independent of normal-play log sampling. GPU/Legacy parity compares corresponding per-strip pass outcomes, including uniform pairs with opposite winners.

The checker tests rectangles and strip depth outcomes, not alpha masks. Two met strips with different outcomes are a split even if some transparent pixels hide it in a particular frame.

## Mount sweep

`tools/mount-effect-split/prepare.py` generates all mount-table rows, eight facings, own/front/behind/left/right effects and effect-off baselines. `analyze.py` requires a matching actual-mount dump and target-tile full-pose checker evidence with a complete, overflow-free end marker in every effect pose. It reports the switch-off baseline and fails switch-on splits or outside-gap crossings, and either arm's renderer mismatches. Conflicts and clamp-blocked cases are listed separately. The existing BenchFx rainbow command emits a ray: target coverage is mandatory and failures from the other ray particles also fail the pose.

The scripts use tagged preflight cleanup, explicit cantwalk, immutable packs through CURRENT, pinned drivers, bounded job/client timeouts and the runner's assigned account. Large/small/tall sample screenshots are generated; `job-investigate.sh` replays selected flagged poses for screenshots. Screenshots require review and are not part of detector parity claims.

Configure the tracked scripts with `STATE_ROOT` (driver tools and locks), `MOUNT_SCRATCH_ROOT`, `PACK_ROOT`, and `MUOC_TEST_USER`. Optional values include `WORKTREE_ROOT`, `MOUNT_NEW_BIN`, `MOUNT_BASE_BIN`, `BENCH_ACCOUNT` and `LEGACY_LOCK_ROOT`. Prepare wrappers with `prepare_jobs.py --out <jobs-directory>` and submit through the bench job runner. Jobs never submit other jobs. Allocation scripts compare pinned base/new ABBA arms with checkers off. Timing remains in `job-timing-PARKED.sh` pending quiet-machine authorization.

Local harness verification:

```text
python -I tools/mount-effect-split/test_harness.py
```

Run the normal client builds with both `MuocDevTools=true` and `false`, then the full unit suites. Keep runtime detector and allocation verdicts pending until the submitted jobs have been reviewed.
