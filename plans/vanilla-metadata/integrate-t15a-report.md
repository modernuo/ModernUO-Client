# T15a integration report

Complete: merge, conflict resolution, both client builds, full suites and required review differentials passed. Local work on `bg/integrate-t15a`; no push. Worktree preserved.

Base: `51ef6ba7dbb90fa6ae90dc9e01c357256ac6c161` (wave/w1127). Incoming: `1d9ba181fea74f330f189169aaf4d6cc712cbfe5` (bg/vmeta-t15a, including Fix round 1). Merge/code commit: `8708a1860059402805d5ac11960c6a8cf8a7e224`. The sole follow-up commit contains this report and the integration poc-log entry.

## Integration

Resolved all six expected conflicts, retaining both diagnostics sections and both poc-log entries.

Both extractor Art calls carry original ItemSpriteInput identity into T13a phase selection, including the translated duplicate. T15a amount variants, signed stack offsets, item field class/replacement, canonical stackability, preview alpha and boat offsets remain intact. Picking retains the phase adapter on its fallback branch and uses shared DrawnFrame for authored appearances. DrawnFrame uses the single ItemVisualRules.DrawnBase adapter, then applies phase selection once.

Multi items keep the enabled resolver for original-graphic World/static field facts, explicit None and clears. They retain canonical replacement art/hue and exclude item presentation and drawn-art-only field rows, as in T15a Fix round 1. Multi phase exclusion remains intact.

The two light-source fallback callers share StaticRenderFacts.SourceFrame. Static, Multi and effect fallbacks use their source Graphic; items without applicable presentation use canonical DisplayedGraphic. Animation follows that selection with the retained uint arithmetic. Authored item presentation uses its selected world frame. Authored light points, facing/extents and final effect-point handling remain intact.

T09b placement-last ResolveStatic and its admitted provider are unchanged. T15b body/weapon selection and canonical RNG replay are unchanged. Existing signatures, protocol/inventory readers, world-state writes, presets and switch defaults remain intact. No duplicate admission/table or frame-selection implementation was added.

## Verification

All builds, suites and probes ran sequentially through full-path agentnice in Release, with DOTNET_TieredCompilation=1, DOTNET_GCHeapHardLimit=0x200000000 and default MSBuild/xUnit parallelism. No single-node flags, sequential runsettings, guard opt-outs, relaxed assertions, new skips, diagnostic allowances or write-budget changes were used. Existing compiler warnings remain visible.

| Final gate | Passed | Failed | Existing skips |
| --- | ---: | ---: | ---: |
| Client build, developer / shipping | both; zero errors | 0 | - |
| Full ClassicUO.UnitTests, developer | 11513 | 0 | 16 |
| Full ClassicUO.UnitTests, shipping | 10392 | 0 | 16 |
| Full Uo.Converter.Tests, developer | 393 | 0 | 1 |
| Full Uo.Converter.Tests, shipping | 393 | 0 | 1 |
| Focused combined/phase/source-art/reviewer gate | 41 | 0 | 0 |
| Item and phase checkers enabled, developer | 92 | 0 | 0 |

The initial full developer run passed 11506 tests with 16 existing skips. Seven added tests then passed in the focused gate; both final full suites include them. All final client skip names match the initial run, and converter skip names match between variants. The normal isolated shipping diagnostics guard passed.

Three new combined cases cover amount variants, item field replacement and stack offsets with phase off/on, matching extraction/preparation/source-light frames, stable identity/amount, and warmed shared AllocationAssert.Zero. The expanded T15a reviewer source is retained as an exact byte copy. No functional RED is claimed for these added controls.

### Review differentials

All 24 standalone comparisons have zero differences. Probe logic is retained; temporary paths, source paths and line endings were adapted. Every run has a fresh working directory. All ten copied production dependencies per probe/variant match fresh test-output hashes.

- T15a: the actual-109365ee2 frozen extractor covers 864 original inputs, 4800 static-policy inputs, two critical multi cases and 16896 reviewer-expanded inputs: **22562 inputs per variant, zero differences**. Complete shared Legacy records, GPU bytes, pick extents and light outputs are compared, including both switch states, absent/default facts, amounts, multis, fields, previews, offsets and animation controls.
- T13a: every original reviewer test passed on the merged tree, **76 developer / 75 shipping**, including exact OFF/absent/false/clear/lower-tier fallbacks, ordinal/frame selection, static picking and bound groups. No reviewed test is missing. The phase checker also ran enabled.
- T04 integration Fix round 1: **994080 source-art/collector/scenery records per variant** exactly match the original 31f2811c4 reference, across canonical tiledata and synthetic flags, five seasons, switches/stump policies, Static/Multi sources, varied art and animation. Eight original stump rows per variant also match exactly.
- T04 main/context streams: every graphic (65536) across five seasons, OFF, no-facts ON and seed modes matches the retained accepted stream byte-for-byte in both variants. Seed comparisons use the accepted seed stream directly; no new normalization was introduced. OFF/no-facts streams require raw byte equality.
- Retained T04/T11: **120960 fallback cases**, **1536 projectile scenarios / 39168 updates / 1536 arrivals**, eight Rows lines and **2125824 seated histories / 80781312 draws per variant** match their original accepted references.

All **1685 final source/test/build pins** stayed unchanged through final verification and the merge commit. The earlier 1704-input snapshot, also covering tracked external assets, stayed unchanged; the two added tests have final pins. Missing externals were copied from the authorized wave worktree after checking matching gitlinks, excluding Git metadata and generated build folders.

## Review, costs and scope

Author integration audit, without delegation or a new independent review. No unresolved integration finding or deferred minor remains. Source-art fallbacks and overlapping behavior were reviewed beyond mechanical conflict resolution.

Accepted costs: no new retained production fields, arrays, caches or pools. The shared light-source adapter adds sparse item-presentation checks; CPU cost is unmeasured. Inherited T15a schema/storage and authored-cache exclusion costs remain as reported for T15a. Warmed allocation assertions pass. No live alloc/frame, GC, timing, device-pixel, replay-reset or default-on acceptance is claimed.

Perf opportunities: no new measured opportunity. Repeated sparse queries remain an inherited profiling candidate; no speculative cache was introduced.

No clients or servers were launched, jobs submitted, coordination/account locks taken, credentials used, remote operations performed or published packs changed. No requested offline check was skipped or denied. Initial guidance discovery used the default shell before external agent-rules.md was located; subsequent commands used Git Bash. Non-gate setup notes are recorded separately.

## Evidence

`measure/integrate-t15a/` contains command/exit receipts, logs/TRX, source/dependency pins, audit, probe provenance, differential-summary.json, t13a-review-coverage.json and verification-summary.json. Verified test binaries with build-info.txt and generated loose Data are retained there. A durable mirror is retained under the same relative path in coordinator state, along with a copy of this report in coordinator-state plans/vanilla-metadata/.
