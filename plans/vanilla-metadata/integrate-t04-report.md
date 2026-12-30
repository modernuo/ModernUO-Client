# T04 integration into wave/w1127

Completed locally on `bg/integrate-t04`. Merge commit: `388ba62289096b6ef846dbe08de1b024afc9790f`. First parent/base: `31f2811c43cbf3b4f14689c92b289f4051320fca`; T04 parent: `4925468f87e89ea811d936192237a92f9aead9f6`. The documentation follow-up and final clean status are recorded in coordinator-state `measure/integrate-t04/completion.json`. No push.

## What was unified

Kept **T04's `RenderStaticAdmission.Load` → `PackAssets.RenderMetadata.Statics`**. It already admits statics and seasons atomically and independently, preserves admitted-empty presence through `RenderStaticsPresent`/`RenderSeasonsPresent`, and validates schema 1/2, descriptors, inventory, hashes, source sets and dependencies. Its refusal handling includes the old T11 argument/overflow cases. Each refusal reason is logged once at owner construction.

Removed `PackStaticMetadata`, `PackAssets.StaticMetadata`, and the separate static table in `RenderFactResolver`. T04 consumers, T11 effect origins/pivots/contact and chair consumers, and T03b schema-2 fields now read the same immutable table. Resolver enable/disable views retain pack identity. File changes after admission cannot alter the owner. The metadata-preserving pose constructor and T08 clip constructor retain the same static/season table objects, in either composition order. GPU bake inputs remain derived views of those admitted facts.

The single light core now receives the effect emitter and whether its coordinates are already authored final coordinates. Ordinary lights retain their fallback path; held callers retain their pose-anchor flag; effect callers retain the physical source separately from Effect-context facts. Both diagnostic and ordinary collector branches pass those meanings through.

The auto-merge audit also unified clips' original-graphic reads with `StaticRenderFacts.Original` and removed `Multi.ClipOriginalGraphic`. Original-aware prepared static bounds, equipment light availability, both effect sinks, and both held-light cache callers retain the T04/T11 changes together.

## Combined-metadata regression fixes

One independent read-only integration review found three Important interactions beyond the OFF/no-facts probes. All were reproduced before production fixes: **9 failed assertions, 15 passing controls**.

- Seasonal static/multi chairs now resolve the original/drawn pair. The selected chair retains the graphic supplying the effective Chair field, so extraction, picking and cache checks retain authored geometry. Drawn overrides win; drawn clears use drawn canonical fallback. This adds no chair cache fields.
- Final held pose anchors bypass static-art LightPoint replacement while still consuming availability, shape and color facts. Unauthored held requests retain their facing correction and static-point behavior.
- When LightPoint accompanies authored effect origin/pivot/contact geometry, extraction projects the pixel center from the actual rotated sprite position. Both renderers pass the resolved-point flag to prevent a second static-art transform. Standalone T04 light-point and standalone T11 geometry fallbacks are retained.

The initial 24 regression cases passed after the fixes. The expanded actual-collector/clip gate passed **53/53**, including numeric zero/quarter-turn effect positions, original/drawn chair inheritance/override/clear, OFF/absent controls, shape/color retention and warmed shared `AllocationAssert.Zero` checks. The supplemental fixture initially omitted its selected ECS animated graphic; setting that frame corrected two fallback controls without changing production code or expected values. All review findings are addressed; no deferred minors.

## Final verification

All builds, suites and probe runs ran sequentially through full-path agentnice, Release, `DOTNET_TieredCompilation=1`, `DOTNET_GCHeapHardLimit=0x200000000`, with default MSBuild/xUnit parallelism. No assertion, threshold, exclusion, skip, allowlist, write-site budget or release guard was weakened.

| Gate | Passed | Failed | Existing skips |
| --- | ---: | ---: | ---: |
| Client build, developer tools | build passed | 0 | — |
| Client build, shipping | build passed | 0 | — |
| Full ClassicUO.UnitTests, developer tools | 11,329 | 0 | 16 |
| Full ClassicUO.UnitTests, shipping | 10,213 | 0 | 16 |
| Full Uo.Converter.Tests, developer tools | 345 | 0 | 1 |
| Full Uo.Converter.Tests, shipping | 345 | 0 | 1 |
| Collector, chair and clip focused gate | 53 | 0 | 0 |

Fresh final-assembly reviewer probes pass in both variants:

- **T04:** all 14 main/context comparisons have zero semantic differences across 65,536 graphics × five seasons, OFF/no-facts ON/default-seed ON. OFF/no-facts outputs are byte-identical to the original reference. Seed context comparison retains only the reviewer's existing normalization of undefined stump indices when tree=false.
- **T11:** original 120,960-case fallback matrix matches all eight streams; 1,536 projectile scenarios / 39,168 updates / 1,536 arrivals match all five motion streams. All eight Rows lines match. The separate seated extension matches all **2,125,824 histories / 80,781,312 draws per variant**, including canonical/unknown/no chair, eight facings, mounting, missing frames, cache holds and recovery. Every comparison has zero differences.

All ten production dependency hashes match for each of three probes in each variant. All **1,556** tracked code/project/build inputs remained unchanged through final verification. Original reviewer sources and retained baseline outputs are pinned in `probe-provenance.json`; baseline executions were not repeated. T11 uses the exact original review probes plus the unchanged seated extension from its fix. T04 changes only temporary paths/current seed-source references; probe and comparison logic is unchanged.

## Reviewed T04 summary retained

The merge message includes the reviewed T04 report's Fix round 2 summary. Default-off shared static/season/light consumers, independent admission, drawn canonical classification followed by authored overlays, and the seed correction removing compatibility classification/tree fields and seasonal negative-membership closure are retained. Defaults remain **1,198 rows / 62,392 wire bytes**. Regeneration of default tables is separate; no published pack was changed.

## Costs, scope and evidence

Accepted costs: one boolean per effect extractor (plus unmeasured CLR padding), point rotation when effect geometry and light point are both authored, and one additional table lookup to retain an authored chair's supplying row. No new production arrays or per-frame allocation mechanism; the combined collector's warmed synthetic allocation checks pass. The duplicate static admission/table and resolver reference are removed. No measured MB, frame-time or speedup claim is made.

Perf opportunities: none newly established. Prior reports' repeated-fact-lookup opportunities remain outside this integration.

Evidence is in coordinator-state `measure/integrate-t04/`: README, command/exit receipts, logs/TRX, `verification-summary.json`, both differential summaries, source/dependency hashes, provenance and review notes. `pre-review/` preserves the earlier green run; expected RED and fixture failures remain distinct. Three generated loose Data directories were moved into `loose-data/`, leaving none at the worktree root or in test build outputs.

Missing externals were copied from the authorized wave worktree without git links or bin/obj contents. Initial discovery used the environment default shell before the external agent rules were located; subsequent commands used Git Bash. Scratch-helper quoting errors occurred before dotnet execution and were corrected. No approval/guard denials or unfinished requested checks.

No game clients, servers, jobs, bench/account locks, credential operations, remote operations or published-pack writes. Device pixels, live FrameStats/GC, timing and default-on acceptance were outside this task. The worktree and branch are preserved.

## Fix round 1

Start: `0e001eae6db3881c33a28637cb35f1bbacf43a05`, branch `bg/integrate-t04`. Differential reference: `31f2811c43cbf3b4f14689c92b289f4051320fca`. Code commit: `e0a15886769bd7a9eb13ca119c70b5ee1c3decce`.

Restored exact base source-art selection in **GameSceneLightOcclusion.CollectOccluders** and **GameSceneLightAlphaFade.EmitterLightPoint**: items use DisplayedGraphic; every other emitter uses its own Graphic; animation is applied afterwards. A stump presentation alone no longer moves fallback occlusion or circle-fade source geometry. Authored LightPoint, Facing and LightExtent overlays and final effect-point handling remain intact.

Audited every added StaticRenderFacts.Drawn / Original call, plus DrawnFrame and helper-internal calls. The two methods above were the only raw-art substitutions requiring repair. The others use identity for authored resolution or retain an already drawn presentation path: StaticView.TransparentTest / HasOpaqueWorldSprite; EmitterInCot; EffectMobileFrame.CollectScenery; StaticOccluder; GameSceneDrawingSorting shadow classification; ChunkMesh.TryAddStaticLike; Mobile.FindChair; StaticClipResolver.Resolve; RenderClipSummary.Capped; StaticLightAdapter.Apply; RenderStaticMetadataCheck.ObserveEmitter / ObserveEmitterEnabled; StaticRenderFacts.For / CotCapability / DrawnFrame. Full per-call-site dispositions are in coordinator-state `measure/integrate-t04-fix1/audit.md`.

The reviewer's 0x0C95 probe is ported unchanged to retained evidence (GameSeam temporary paths adapted) and into permanent independent point/collector unit tests. Both variants were RED before production edits: four failing stumped cases and four passing no-stump controls in each, across both switch states. GREEN restores point **(112,114)** and **one occluder / hash 447937815** for every case.

All final builds, suites and matrices ran sequentially in Release through full-path agentnice, with DOTNET_TieredCompilation=1 and DOTNET_GCHeapHardLimit=0x200000000; MSBuild/xUnit parallelism stayed at its default.

| Final gate | Passed | Failed | Existing skips |
| --- | ---: | ---: | ---: |
| Client build, developer / shipping | both passed | 0 | — |
| Full ClassicUO.UnitTests, developer | 11,337 | 0 | 16 |
| Full ClassicUO.UnitTests, shipping | 10,221 | 0 | 16 |
| Uo.Converter.Tests, each variant | 345 | 0 | 1 |
| Focused source-art/authored integration, developer / shipping | 58 / 55 | 0 | 0 |

Expanded differential: **994,080 records per variant, zero differences against 31f2811c4**. It covers every canonical pack light/wall/tree graphic (4,222), plus synthetic flag intersections (20,630), five seasons, both switch states, both stump policies, and Static/Multi sources. Records compare actual collector cache targets (point/top/facing/quad), actual alpha-fade points, art frames/positions/sizes/visible bounds, and actual scenery extraction bounds in both renderer modes. Art sizes and animation offsets vary. The pre-fix 0e001eae6 assemblies differ in **906 records in each variant**; the fixed assemblies differ in none. Final source/stump probe runs use separate fresh working directories.

The original reviewer stump probe matches all eight baseline output rows in each variant. The earlier T04 14 main/context comparisons, T11 120,960-case fallback matrix, 1,536 projectile scenarios / 39,168 updates / 1,536 arrivals, eight Rows lines and **2,125,824 seated histories / 80,781,312 draws per variant** all have zero differences. The original seed-context normalization of undefined stump indices when tree=false is unchanged; OFF/no-facts streams require raw byte equality. Outputs also match the reviewer's fresh 31f2811c4 streams. All production dependency hashes match, and all **1,533** pinned source/test/build inputs stayed unchanged during verification. Generated loose Data directories from the worktree and test outputs were retained in evidence.

The initial shipping full run failed 59 cases in ReplaceWornItemsTests from concurrent corruption of the shared OplRequestList dictionary (58 direct InvalidOperationException failures; one expected-ArgumentException assertion received that same exception). All 73 cases passed in isolation on unchanged assemblies. A fresh full shipping run retained default parallelism; the fresh full run passed all 10,221 tests with 16 existing skips. The initial TRX/log, each failed test name/message, and the isolation run are preserved. No test/production changes or exclusions were made for this failure.

Accepted costs: none added to production storage or allocation paths; no timing or memory-benefit claim. Existing authored integration allocation checks are retained. Perf opportunities: none newly established. No tests, guards, budgets, skips or comparisons weakened. No deferred source-art findings; the observed shared-OPL concurrency failure is retained as a separate verification caveat.

Evidence: coordinator-state `measure/integrate-t04-fix1/` contains command/exit receipts, logs/TRX, source and dependency hashes, provenance, audit and verification summaries. The expanded differential uses canonical pack tiledata and synthetic art/flag intersections; it does not claim device-pixel or live FrameStats/GC verification. Initial discovery used the environment default shell before external agent-rules.md was located; subsequent commands use Git Bash. Orchestration syntax errors were corrected before child execution. No guard/approval denials. No clients, servers, jobs, bench/account locks, credentials, remote operations or published-pack writes. Branch/worktree retained; no push.

Probe harness correction: the first earlier-matrix comparison reused loose Data/Client filters created by the expanded canonical-data probe. The mismatches were classification/vegetation fixture contamination; fresh per-run working directories restore exact T04 baseline hashes. Failed comparison evidence is retained under pre-isolation/. Probe logic and comparison rules are unchanged. Expanded probes also use per-run working directories for the final receipts.
