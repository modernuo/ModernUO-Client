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
