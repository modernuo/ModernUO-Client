# Order O1 checker extension

Owner order: 2026-12-03. Base: `wave/w1202` / `a259b65c1`. Branch: `bg/order-o1`.
Initial code commit: `d077994fd03a1a3c93375caa3cffa54c6c2ac161`.
Fix round 1 code commit: `54e3fcd7d` (see validation below).

The extension observes real submitted parts for all four requested categories in
the scalar key depth model on GPU and Legacy. Rendering is unchanged. This is a
bounded rectangle/order oracle; unsupported and incomplete observations are
reported explicitly. It does **not** certify every configuration or native pixels.
No client, RF/bench job, push or merge was run for this order.

## Coverage

| Category | Logical identity and real parts | Synthetic evidence |
|---|---|---|
| Multi-tile statics / wide art | Individual placement components, retaining admitted group provenance; no adjacency merge. Full retained quad/instance rectangles include wide art. | Split and allowance with rules OFF/ON; component independence and overlapping-part comparisons; metadata OFF/ON and revocation. |
| Multi components | Component identity within an admitted group or exact existing `House.Components` provenance, including boats. Unknown components remain individual and increment `multi_unbound`. | Distinct components retain the house serial but remain independently ordered; unrelated overlapping component stays separate; category split/allowance OFF/ON. |
| Item stacks | Submitted items on one X/Y/Z tile, including amount duplicates; different heights stay independent. Both ordinary draws and resident GPU/Legacy item caches are observed. | Split/allowance OFF/ON; X/Y/Z identity, packed/explicit intra-stack tie reversals; real GPU effect partner and End submission controls. |
| Mobile equipment + mount | One reference identity for the entire submitted mobile, body, mount and worn layers. Cached depth recipes remain independent of GPU keys. | Intra-part parity catches reversed packed/explicit order and collected mobile depth recipes through End; body-only single-part controls contribute no equipment count. External mobile/cap checks remain under MobileStrips. |

`MobileStrips` continues as a separate category; the richer existing effect/mobile
checker retains its splits, conflict, crossing, per-mount and pose counters.
Two logical units qualify when their union screen rectangles intersect; only
intersecting part pairs affect splits/parity. House/boat and repeated scenery
components may legally draw on opposite sides of a mobile. The intra-unit pass
checks relative CPU/GPU parity within stacks and mobiles under the same budgets.

Legacy CPU precedence comes from the actual mesh index and prepared list stages,
including transparent-opaque splitting and cached item walk positions. GPU
precedence uses packed keys and the actual baked-first/reversed-dynamic submission.
Legacy-frame GPU primary depth is synthesized from CPU depth: its summaries are
labeled `parity_scope=tie-only`, so Legacy parity is not cross-renderer evidence.
GPU frames independently reconstruct the CPU recipe and use
`parity_scope=cross-renderer`. Explicit order uses actual submitted `TieDraw.Primary` **and** `Order`; it does not
copy the CPU answer. Capacity-truncated sources and unavailable references cannot
be accepted as clean. The GPU receipt runs before override/Z/CoT cleanup and
rejects held, upload-only and aborted presentation.

The allow-list is narrow: `mobile_wall_order` requires the actual cap/raise depth
recipe one primary step from the exact partner graphic/X/Y/Z; `mobile_strip_order`
requires a retained compatibility near-strip change, standard strip depths across
both complete mobile units, and a mobile one diagonal ahead. Authored or
wall-clamped ambiguous recipes do not gain this waiver. Raw splits and
parity remain counted. Land/effect allowance vocabulary exists in the pure oracle,
but the extension does not invent a blanket live land/effect exemption. The
existing effect rules retain their own richer evidence.

## Limits and handoff

- GEO and active/requested land-surface clipping have per-pixel depth/coverage;
  samples increment `unsupported_model_samples`. A future per-fragment oracle is
  needed for these configurations.
- Rectangles include transparent pixels, trimmed/untrimmed differences and seated
  enclosures. These can conservatively flag a relation with no opaque-pixel
  overlap. This checker does not prove art coverage, alpha blending or pixels.
- Same-primary ordinary alpha/CoT and explicit effect tie policies are refused
  when the scalar first-writer model is insufficient. Legacy-only baked GPU ties
  are unavailable without an independent GPU table; distinct keys remain useful.
- GPU corpse slices lack an independent retained CPU depth recipe in this
  collector. Their parts report incomplete; existing corpse diagnostics remain.
  GPU FNA-only fallback and lightning also increment missing coverage.
  The world house-placement preview is explicitly unsupported on both paths;
  UI/gumps, weather, shadows and selection overlays are outside these object pairs.
- Source-bound map groups work when already admitted/resident. This does not add
  the missing live-multi metadata attachment consumer. House membership supplies fallback provenance, with per-component order units. Unmatched submitted art-margin chunks and unbound components
  increment missing/incomplete coverage rather than disappearing silently.
- Server-created `Static` fixtures are client `Item`s, not map `Static`s. The seam
  catalogue therefore exercises wide item partners/ties as well as ambient map
  scenery; its fixture name alone does not prove multi-tile map-static membership.
- Equipment counters now describe intra-mobile overlapping-part comparisons; a
  single-part body-only mobile contributes none. Worn/mount identities remain in
  bounded details, and submitted-part parity does not certify asset completeness. The catalogue's current mount driver sets **South only**
  despite its eight-facing description. The recipe below expands that pose sweep.
- Sampler admission favors dynamic capture order and rotates the first chunk.
  Dropped nodes/parts, pair limits, missing observations and unsupported samples
  are not passes. The existing effect/mobile preparation/reference pass keeps its
  pre-O1 cost; the new logical budgets do not cap that retained path.

Remaining live acceptance belongs to the coordinator: witnessed map-static,
house/boat, pile and worn/mount subjects; positive category/membership evidence;
fresh-process switch comparisons; expected OFF splits; zero unexpected ON splits
and parity on complete observed pairs in stable post-warmup windows. Partial samples retain
that evidence, with missing causes and incomplete pairs separately scoped; absent
coverage never becomes a zero-count scene pass.

## Cost and containment

All new diagnostic files, fields, environment access and snapshot APIs compile
only under `CUO_DEVTOOLS`. Production observation hooks are one-line static void
calls marked `[Conditional("CUO_DEVTOOLS")]` inside matching compile guards.
Legacy forwarding implements `IReadOnlySpriteCapture`, balances one-line nested
enter/exit hooks and restores capture in Begin/Abort after exceptions. It preserves
the existing consuming observer and adds no diagnostic exception region. No renderer switch or pack format was
added. Clock inventory classifies three sampling/report reads as telemetry.

The checker OFF path performs no per-frame allocation. Synthetic allocation
controls also cover warmed enabled scene aggregation/evaluation. Enabled storage
is allocated lazily and retained: estimate **under 8 MiB**, primarily two renderer
scene stores (4096 parts plus two scratch spans each) and capped identity/snapshot
dictionaries. This is a storage estimate, not a live heap measurement.

New sample budgets, at most five samples/second:

- 256 component/stack/mobile identity nodes, 4096 parts.
- 4096 house/component membership visits and 4096 list/rank/recipe reference visits;
  at most 4096 new source identities.
- 8192 object visits and 8192 mesh-instance visits; at most 8192 chunk prefixes.
- 32768 pair visits shared by external and intra-unit passes and 65536 part visits; explicit submitted
  order lookup inspects at most another 65536 tie records.
- One detail per sample, at most 64/process; five category summaries plus a budget
  line every two seconds. Log formatting is a bounded enabled-only allocation.

This bounds extra passes independently of scene size. Constant-time disabled or
budget-exhausted hooks still occur at production draw sites. No CPU/GPU timing or
live alloc/frame claim is made; measure cost only in coordinator-scheduled work.
Correctness uses checker numbers; performance runs must disable all checkers.

## Verification

Validation is sequential at BelowNormal priority with
`DOTNET_GCHeapHardLimit=0x200000000`, `MSBUILDDISABLENODEREUSE=1`,
`DOTNET_CLI_USE_MSBUILD_SERVER=0`, `-m:1 -nr:false -p:UseSharedCompilation=false`.
The initial baseline passed **14761**, skipped **26**, total **14787**.
The first 20 new controls failed against empty evaluator/aggregator stubs, then
passed. Later observation controls exposed and fixed serial equality in the
identity dictionary, and cover actual submission/cap/capture paths.

Latest targeted result: **53 passed** (51 O1 controls plus 2 clock audit controls).
The first full dev run had exactly one failure, the clock-site inventory; its
three new telemetry rows are now registered and the targeted audit passes.
The next full dev run passed **14810**, skipped **26**, total **14836**. A final
three-strip control then caught an overly narrow near-band allowance (OFF passed,
ON failed); its corrected whole-unit qualification passed with both states.

Final verification of the committed code, four commands in sequence:

| Variant / command | Result |
|---|---|
| `dotnet build src/ClassicUO.Client/ClassicUO.Client.csproj -c Release -p:CuoDevTools=true` | 0 errors; 13 existing warnings. |
| `dotnet test tests/ClassicUO.UnitTests -c Release -p:CuoDevTools=true` | **14812 passed, 26 skipped, 14838 total**, 0 failed. |
| `dotnet build src/ClassicUO.Client/ClassicUO.Client.csproj -c Release -p:CuoDevTools=false` | 0 errors; 25 existing warnings. |
| `dotnet test tests/ClassicUO.UnitTests -c Release -p:CuoDevTools=false` | **13008 passed, 16 skipped, 13024 total**, 0 failed. |

Each command also used the priority/environment/MSBuild flags above. The normal
nodev release guard remained enabled, including the Conditional-call IL scan.
No release diagnostics allow-list or Class A write budget was changed. Skipped
asset/extra-audit cases retain their existing fixture/build-gate requirements;
these results do not imply native/live acceptance. Code and documentation are
separate commits. All remaining edits after this verification are documentation.

## Exact live recipe (prepared instructions; not executed)

Use a coordinator-leased account/world area and an identified **dev-tools** binary
from this branch. Existing `measure/scenarios` subjects, setup and cleanup remain
the source. Mount and boat creation/cleanup still require the catalogue's subject
admission; missing mounts/boat/equipment are NOT RUN. The previous programme's
reagent, harmful-spell, seated and CoT gaps do not become admissions here.

Set `CUO_ORDER_STATE` to the coordinator's private state repo, `CUO_ORDER_DEV_EXE`
to the identified dev binary, `CUO_ORDER_PACK` to its validated pack, and
`CUO_ORDER_OUT` to a new output directory. Supply the leased `CUO_TEST_USER` and
the existing encrypted-settings runner's `CUO_TEST_PASSWORD` in the environment;
do not put credentials in scripts or reports.

The following preparation only writes number-only derivatives of catalogue
drivers. Each driver retains its GPU and Legacy sections, replaces captures with
12-second observation periods, expands mount poses, and removes live window-size
changes in favor of a 1920x1080 startup window.

```powershell
$state = $env:CUO_ORDER_STATE
$out = $env:CUO_ORDER_OUT
$scenes = @('order-seam-wide', 'order-chunk-stack', 'order-item-pile',
  'order-mount-horse', 'order-mount-warthog', 'water-boat', 'effect-rainbow')
New-Item -ItemType Directory -Path $out -ErrorAction Stop | Out-Null
foreach ($scene in $scenes) {
  $lines = [System.Collections.Generic.List[string]]::new()
  foreach ($line in Get-Content -LiteralPath "$state/measure/scenarios/drivers/$scene.shot.txt") {
    if ($line -match '^(winsize|viewport) ') { continue }
    if ($line -match '^(shot|burst) ') {
      if ($scene -like 'order-mount-*') {
        foreach ($direction in @('North','Right','East','Down','South','Left','West','Up')) {
          $lines.Add("say [self set Direction $direction")
          $lines.Add('wait 3')
        }
      } else { $lines.Add('wait 12') }
    } else { $lines.Add($line) }
  }
  Set-Content -LiteralPath "$out/$scene.numbers.txt" -Value $lines
}
```

Coordinator execution, one client at a time in its normal locked job. Each fresh
process covers both renderers. OFF/ON toggles metadata/group, wall/strip/effect and
Legacy item-cache paths; explicit tie order is independently OFF/ON. The minimal
matrix is 28 processes / 56 renderer cells. Split these into bounded coordinator
jobs as needed; this snippet does not submit RF jobs.

```powershell
$state = $env:CUO_ORDER_STATE
$out = $env:CUO_ORDER_OUT
$scenes = @('order-seam-wide', 'order-chunk-stack', 'order-item-pile',
  'order-mount-horse', 'order-mount-warthog', 'water-boat', 'effect-rainbow')
foreach ($tie in @('false','true')) {
  foreach ($enabled in @('false','true')) {
    foreach ($scene in $scenes) {
      $tag = "$scene.on-$enabled.tie-$tie"
      $arguments = @('-I', "$state/measure/matrix/run_arm.py",
        '--exe', $env:CUO_ORDER_DEV_EXE, '--pack', $env:CUO_ORDER_PACK,
        '--script', "$out/$scene.numbers.txt", '--renderer', 'gpu',
        '--user', $env:CUO_TEST_USER, '--ecscheck', '0', '--fps', '60',
        '--timeout', '360', '--out', "$out/$tag.log", '--status', "$out/$tag.status.json",
        '--env', 'CUO_ORDER_CHECK=1', '--env', 'DOTNET_TieredCompilation=0',
        '--setting', 'depth_model=false', '--setting', 'land_surface_clip=false',
        '--setting', "gpu_tie_order_explicit=$tie",
        '--setting', "render_metadata=$enabled", '--setting', "render_group_metadata=$enabled",
        '--setting', "mobile_wall_order=$enabled", '--setting', "mobile_strip_order=$enabled",
        '--setting', "effect_mobile_order=$enabled", '--setting', "legacy_chunk_items=$enabled",
        '--setting', 'window_size={"X":1920,"Y":1080}', '--setting', 'is_win_maximized=false')
      & python @arguments
      if ($LASTEXITCODE -ne 0) { throw "Failed live cell: $tag" }
    }
  }
}
```

The runner strips inherited `CUO_*` overrides and sets the heap limit itself; only
`CUO_ORDER_CHECK=1` is added here. It launches a fresh process with throwaway
encrypted settings. Preserve binary/pack/driver hashes and the entire log/status.

| Catalogue scene | Required numeric/subject evidence |
|---|---|
| `order-seam-wide`, `order-chunk-stack` | `MultiTileStatics` pairs plus witnessed ambient map-static groups/wide art; fixture-created wide items are separate item evidence. |
| `water-boat` | `MultiComponents` pairs and positive `house_members`, admitted owned boat/multi roster. |
| `order-item-pile` | `ItemStacks` pairs with the intended same-tile items actually present. |
| `order-mount-horse`, `order-mount-warthog` | Mobile external pairs and complete EquipmentLayers intra-part comparisons for each expanded facing; actual mount/worn graphics, no missing assets. |
| `effect-rainbow` | Actual effect, mobile/scenery/stack overlaps; check both the retained `[order-check-*]` and new logical counters. |

Both PowerShell blocks were parsed and all seven number-only drivers were prepared
and checked offline: both renderer sections retained, captures/live resizes absent.
The execution block was **not** invoked.

Read `[order-logical-summary]` and `[order-logical-budget]` together. Compare fresh
OFF/ON processes, preserve raw split/allowed/parity values, and require relevant
positive pair/membership evidence. After warmup require `window_samples>0`,
`window_mixed_switches=false`, zero `window_incomplete_frames` and
`window_unsupported_samples`. Require positive relevant `window_complete_pairs`
and, for stacks/equipment, `window_intra_complete`, with zero
`window_unexpected_cpu`, `window_unexpected_gpu`, `window_parity` and
`window_intra_parity` on that complete evidence. Equipment has intra-unit
coverage rather than duplicated MobileStrips external counts. Legacy parity is
**tie-only**; use GPU summaries for cross-renderer evidence.

`window_partial_samples`, `window_incomplete_pairs` and `window_intra_incomplete`
may be positive in cities/zoomed-out views without discarding complete pairs.
Inspect `missing_by_cause` (last sample) and `window_missing_by_cause` (renderer
window), plus capacities and membership counts. Reference/rank/recipe/mesh/tie
budgets, unavailable CPU recipe/reference, preview/fallback, capture ownership, missing effects/scaled geometry,
unmatched/duplicate/unavailable/unvisited mesh sources, submission, object/part
capacity and membership/unbound multi are separate causes. Missing submission or
truncated known units taint their own pairs. Omitted objects are outside complete
observed evidence, and require a scoped disposition or another sample; never
certify the whole scene from partial coverage. Preserve startup holds/drops as
history. Details use category bits 1=MobileStrips, 2=MultiTileStatics, 4=ItemStacks,
8=EquipmentLayers (intra-mobile), 16=MultiComponents.
Investigate only flagged cases with captures. These runs are correctness runs;
do not interpret their duration as a rendering benchmark.


## Fix round 1

H1/L2: compare intersecting parts only; house/boat and authored scenery retain
component identities, repeated wall/floor adjacency merging is removed, and
item stacks include Z. Metadata/house provenance remains observable without
imposing whole-building uniformity. Regression probes run ordinary inside-house,
on-boat, repeated-wall and floor/table-item scenes through real Begin/observation/
End on both renderers and require zero unexpected CPU/GPU splits and parity.

M1: a separate intra-unit pass compares the relative CPU tie/depth and actual GPU
order of overlapping stack and mobile parts. It shares the existing budgets,
reports complete/incomplete/parity counts separately, and preserves the two
witness parts in details. EquipmentLayers no longer duplicates external
MobileStrips counts; a single observed body part yields no equipment comparisons.
Tests reverse stack ties in both encodings and mobile layer primaries through
GpuObject/End, with passing controls using the retained CPU depth recipes.

M2/L3/L6: one-line Conditional enter/exit hooks replace diagnostic try/finally
wrappers, including normal early returns. Enabled state remembers the batcher;
Begin/Abort restores its previous capture if an exception skipped Exit. Entry/exit
use inlineable read-once OFF gates. Effect references reset on Begin/Abort and
completed Legacy effects; Exit accepts null/inactive state after an enabled sample.
Tests inspect draw-method exception regions and exercise capture recovery,
within-frame/cross-frame stale effects and null Exit with retained state.

M3/L5: tests drive End with populated Legacy/GPU state, visible mesh indices,
retained GPU instances/object keys, item caches and actual explicit TieDraws.
They cover missing ties/submission, unmatched mesh sources, duplicate bake-map
keys and repeated-key ordinals with wobble copies. Duplicate mapping uses TryAdd
and counts DuplicateMesh instead of throwing. The unsafe adjacency JoinStatic
path was removed; component independence is exercised through real collection.
L4 has a part-cap/partless-join regression, including off-origin geometry.

M4: incomplete status belongs to affected pairs. Complete external and intra-unit
counts remain available alongside missing observations. Submitted partial
samples are distinct from aborted frames; last-sample and renderer-window missing
counts name their causes, including capacity and membership budgets. Tests prove
that unrelated complete pairs and intra-stack comparisons survive partial data.
L1: every Legacy category summary says parity_scope=tie-only; only GPU frames
claim cross-renderer parity. N1: fixed storage, capped dictionaries/scans and log
rate limits remain. N2: public diagnostic/runbook links now point to durable dev
docs and describe the private report by name without a plans path.

Sequential validation uses agentnice.py, DOTNET_GCHeapHardLimit=0x200000000 and
-m:1 -nr:false -p:UseSharedCompilation=false, with the release guard enabled:

| Command | Fix round 1 result |
|---|---|
| Client build, CuoDevTools=true | 0 errors; 13 warnings |
| Full ClassicUO.UnitTests, CuoDevTools=true | 14834 passed, 26 skipped, 14860 total; 0 failed |
| Client build, CuoDevTools=false | 0 errors; 37 warnings (including rebuilt dependencies) |
| Full ClassicUO.UnitTests, CuoDevTools=false | 13008 passed, 16 skipped, 13024 total; 0 failed |

Code and documentation are separate commits. No client, benchmark, push or merge
was run. The full live recipe remains a coordinator handoff; headless synthetic
geometry does not certify native pixels, equipment assets or omitted city regions.

All 22 new fix regressions passed in the full dev suite, without skips. Full-suite TRX and build/test log copies are retained beside the private review. The nodev warning total includes a cold dependency rebuild; no guard or write-budget exceptions were added.

## Fix round 2

External unexpected CPU/GPU splits and parity, plus intra-unit parity, retain
witnessed failures even when another observation is missing or the unit is
truncated. Completeness still qualifies coverage and claims of a clean pair.
Regressions reproduce the reviewer's three-row partial-split probe, external
partial parity, truncated intra parity and two real End/summary windows with
nonzero failure deltas and zero complete coverage.

All 15 logical Conditional hooks now inline a static readonly enabled check and
delegate enabled work to non-inlined cold bodies. All 31 production hook lines
also guard argument evaluation. With the control and both aliases unset,
optimized OffCalls collapses from eight checker calls/218 bytes to a one-byte
ret, including the five additional hook paths now covered by the probe. The
warmed zero-allocation assertion passes for both unset and explicit-zero controls.
This is code-generation evidence, not a timing measurement. Enabled work/storage
bounds are unchanged; the clock inventory only renames the existing cold owners.

The L2 regression uses a comparable disjoint part with conflicting CPU/GPU
orders inside intersecting union bounds. It requires parity zero and retains
the separate unknown-part control. A headless evaluator transplant from
07884fc43 fails the same parity-zero assertion; the current evaluator passes.

Targeted checks: 135 passed, zero failed/skipped, including normal release guard
and clock-site audits. Full dev suite: 14843 passed, 26 skipped, 14869 total,
zero failed. Full nodev suite: 13008 passed, 16 skipped, 13024 total, zero failed.
Both client variants build with zero errors. All commands use agentnice.py and
the 8-GiB GC hard limit; validation is sequential. All 33 release diagnostics
checks pass in each full suite. No wall-clock failure required a rerun.
Artifacts and the finding-by-finding response are beside the
private rereview under order-o1-fix-2. A read-only source review found no new
actionable issues. No client, benchmark, push or merge was run.

Code commit: 17451125b. Documentation is committed separately.
