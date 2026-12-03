# Order O1 checker extension

Owner order: 2026-12-03. Base: `wave/w1202` / `a259b65c1`. Branch: `bg/order-o1`.
Code commit: `d077994fd03a1a3c93375caa3cffa54c6c2ac161`.

The extension observes real submitted parts for all four requested categories in
the scalar key depth model on GPU and Legacy. Rendering is unchanged. This is a
bounded rectangle/order oracle; unsupported and incomplete observations are
reported explicitly. It does **not** certify every configuration or native pixels.
No client, RF/bench job, push or merge was run for this order.

## Coverage

| Category | Logical identity and real parts | Synthetic evidence |
|---|---|---|
| Multi-tile statics / wide art | Admitted placement group first; otherwise adjacent same-original-graphic/same-Z map statics. Full retained quad/instance rectangles include wide art. | Split and allowance with rules OFF/ON; joins retain both ends; metadata OFF/ON and revocation. |
| Multi components | Active explicit binding when available; otherwise exact existing `House.Components` membership, including boats. Unknown components remain individual and increment `multi_unbound`. | Distinct graphics/positions in one house group; unrelated overlapping component stays separate; category split/allowance OFF/ON. |
| Item stacks | All submitted items on one X/Y tile, including amount duplicates and different Z. Both ordinary draws and resident GPU/Legacy item caches are observed. | Split/allowance OFF/ON; same tile versus neighboring tile identity; real GPU effect partner of a synthetic stack. |
| Mobile equipment + mount | One reference identity for the entire submitted mobile, body, mount and worn layers. Cached depth recipes remain independent of GPU keys. | Split/allowance OFF/ON; duplicate serial instances stay distinct; corrupted GPU key differs from independent CPU recipe; real cap evidence matches only the named source. |

`MobileStrips` continues as a separate category; the richer existing effect/mobile
checker retains its splits, conflict, crossing, per-mount and pose counters.
Two logical units qualify when their union screen rectangles intersect. The
oracle compares their whole units, including a part outside the immediate
intersection, matching the retained whole-mobile invariant.

Legacy CPU precedence comes from the actual mesh index and prepared list stages,
including transparent-opaque splitting and cached item walk positions. GPU
precedence uses packed keys and the actual baked-first/reversed-dynamic submission.
Explicit order uses actual submitted `TieDraw.Primary` **and** `Order`; it does not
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
  the missing live-multi metadata attachment consumer. House membership is the
  existing fallback. Unmatched submitted art-margin chunks and unbound components
  increment missing/incomplete coverage rather than disappearing silently.
- Server-created `Static` fixtures are client `Item`s, not map `Static`s. The seam
  catalogue therefore exercises wide item partners/ties as well as ambient map
  scenery; its fixture name alone does not prove multi-tile map-static membership.
- Equipment category counts include body-only mobiles. Worn/mount identities are
  included in bounded flagged details, but counts alone do not certify a complete
  equipment asset fixture. The catalogue's current mount driver sets **South only**
  despite its eight-facing description. The recipe below expands that pose sweep.
- Sampler admission favors dynamic capture order and rotates the first chunk.
  Dropped nodes/parts, pair limits, missing observations and unsupported samples
  are not passes. The existing effect/mobile preparation/reference pass keeps its
  pre-O1 cost; the new logical budgets do not cap that retained path.

Remaining live acceptance belongs to the coordinator: witnessed map-static,
house/boat, pile and worn/mount subjects; positive category/membership evidence;
fresh-process switch comparisons; expected OFF splits; zero unexpected ON splits
and parity in fully computable post-warmup windows. Unsupported/incomplete windows need a scoped
disposition or follow-up implementation, never a zero-count pass.

## Cost and containment

All new diagnostic files, fields, environment access and snapshot APIs compile
only under `CUO_DEVTOOLS`. Production observation hooks are one-line static void
calls marked `[Conditional("CUO_DEVTOOLS")]` inside matching compile guards.
Legacy forwarding implements `IReadOnlySpriteCapture`, balances nested hooks and
preserves the existing consuming observer. No renderer switch or pack format was
added. Clock inventory classifies three sampling/report reads as telemetry.

The checker OFF path performs no per-frame allocation. Synthetic allocation
controls also cover warmed enabled scene aggregation/evaluation. Enabled storage
is allocated lazily and retained: estimate **under 8 MiB**, primarily two renderer
scene stores (4096 parts plus two scratch spans each) and capped identity/snapshot
dictionaries. This is a storage estimate, not a live heap measurement.

New sample budgets, at most five samples/second:

- 256 identity nodes, 4096 parts; joining statics does not recycle identity slots.
- 4096 house/component membership visits and 4096 list/rank/recipe reference visits;
  at most 4096 new source identities.
- 8192 object visits and 8192 mesh-instance visits; at most 8192 chunk prefixes.
- 32768 candidate object pairs and 65536 part-pair comparisons; explicit submitted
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
| `order-mount-horse`, `order-mount-warthog` | Mobile/Equipment pairs for each expanded facing; actual mount/worn graphics, no missing assets. |
| `effect-rainbow` | Actual effect, mobile/scenery/stack overlaps; check both the retained `[order-check-*]` and new logical counters. |

Both PowerShell blocks were parsed and all seven number-only drivers were prepared
and checked offline: both renderer sections retained, captures/live resizes absent.
The execution block was **not** invoked.

Read `[order-logical-summary]` and `[order-logical-budget]` together. Compare fresh
OFF/ON processes, preserve raw split/allowed/parity values, and require relevant
positive pair/membership evidence. After warmup require `window_samples>0`,
`window_mixed_switches=false`, zero `window_incomplete_frames` and
`window_unsupported_samples`, positive category `window_pairs`, and zero
`window_unexpected_cpu`, `window_unexpected_gpu`, `window_parity` and
`window_incomplete_pairs`. Preserve cumulative startup holds/drops as history;
never reinterpret incomplete samples as passes. Details use category bits
1=MobileStrips, 2=MultiTileStatics, 4=ItemStacks, 8=EquipmentLayers, 16=MultiComponents.
Investigate only flagged cases with captures. These runs are correctness runs;
do not interpret their duration as a rendering benchmark.
