# T13b integration report

Completed locally on `bg/integrate-t13b`; no push. Base `aed86a5a5` (wave/w1127), incoming `d3bfd6901c6e260e2aa8e725600793ccef24aa31` (bg/vmeta-t13b, including Fix round 1). Merge commit `8883298fe82db5c7b5eb85b35f58c55757891696`. The only follow-up contains this report and the integration log entry; final head is recorded in `measure/integrate-t13b/completion.json`.

## Semantic integration

Resolved all six expected conflicts and retained both documentation/log sides. The two existing DrawStaticAnimated overloads now accept and forward the same optional shadow facts. The source-aware implementation captures the tile anchor before StaticArt changes x/y, and retains StaticArt(source, ...) so both body and shadow use the final T13a-selected frame. StaticView supplies its source and effective shadow facts; MultiView retains its source-aware no-shadow call. No duplicate frame selector was introduced.

GameSceneMarginWalk retains both early returns: T15a item presentation and T13b static shadow reach. The incoming mesh shadow-only marking, opaque body order, settled GPU caster admission, expanded traversal and effective-shadow-field reach correction remain intact. T12 roof/CoT helpers, T13a phase selection, T15a item extraction and T04 source-art light fallback files have no production diff from the wave. Both culling and drawing use the shared final frame adapter. No schema/admission, projection, gameplay, world-state-write, switch-default or tier policy was reinvented.

The merge message carries the reviewed T13b summary and Fix round 1. Eight supplemental numeric draw controls cover metadata OFF/ON, phase OFF/ON and absent/present shadow origins: final frame body position and independent shadow tile pivot agree. These sources are retained in evidence; no red-first claim is made for these additive integration controls.

## Verification

Every build, suite and probe ran sequentially through full-path agentnice, Release, `DOTNET_TieredCompilation=1`, `DOTNET_GCHeapHardLimit=0x200000000`, with default MSBuild/xUnit parallelism. Both explicit client builds passed with zero errors. Existing warnings remain. The normal isolated shipping diagnostics guard and shared AllocationAssert checks ran; no test, threshold, skip, exclusion, guard, allowlist or write budget was weakened.

| Full gate | Passed | Failed | Existing skips |
| --- | ---: | ---: | ---: |
| ClassicUO.UnitTests developer | 12250 | 0 | 16 |
| ClassicUO.UnitTests shipping | 10864 | 0 | 16 |
| Uo.Converter.Tests developer | 404 | 0 | 1 |
| Uo.Converter.Tests shipping | 404 | 0 | 1 |

Exact skip names, focused/checker counts, commands, environment and exit receipts are retained in verification-summary.json and the TRX/logs. All **1703** pinned source/project/build inputs stayed unchanged through final verification.

## Retained review probes

All **50 retained raw differential comparisons** have zero differences on the merged tree, in both variants. Baseline bytes are the accepted retained review outputs. Every run has a fresh working directory; no new normalization is introduced. Probe dependencies match fresh merged test-output hashes.

- T13b: 26 byte-identical comparisons include original and extended fallback drawing, seasonal static/effect records, Ground-only reach, scene admission, ViewMargin/fixed-guard combinations and ring culling. The authored reach controls also pass. Original reviewer source files are exact byte copies; later reviewed extensions are retained.
- T15a integration: the original independent and expanded assertions pass against the merged tree. The regular suites retain the raw-offset frozen extractor; the supplemental reviewer assembly additionally runs the exact phase-aware frozen extractor and actual combined picker from integrate-t15a-review. The two oracle versions and provenance are recorded; assertions are unchanged.
- T04 integration: source-art/collector/scenery matrix matches the original 31f2811c4 reference for **994080 records per variant**, plus all eight original stump rows. Main/context OFF and no-facts streams retain raw byte equality; seed streams use the already accepted reference bytes.
- Retained T04/T11 matrices: fallback, projectile motion, Rows and seated histories match their original accepted references, including the 120960-case fallback matrix and 2125824 seated histories / 80781312 draws per variant.

Author integration audit only, honoring sequential execution; no new independent reviewer is claimed. No unresolved finding from the requested source-art/signature/culling integration audit remains.

## Accepted costs

No integration-specific retained fields, arrays, caches or pools were added. Inherited T13b costs remain: the pose policy byte and CLR padding (previous estimate +4 bytes/fact), lazy per-list shadow membership storage, cold envelope cache and potentially wider authored-static traversal. CPU, resident MB, live alloc/frame and GC costs remain unmeasured. Shared warmed allocation assertions pass. No device-pixel, replay-reset, timing, content-release or default-on acceptance is claimed.

## Perf opportunities

None newly established. Inherited per-chunk shadow reach and repeated effective-fact lookup opportunities remain outside this merge; no speculative optimization was added.

## Evidence and operations

`measure/integrate-t13b/` contains exact command/exit receipts, logs/TRX, source and binary pins, original/adapted probe sources, raw outputs, differential summaries, audit and completion receipt. Probe build-info files identify the merged inputs. Generated loose Data folders are quarantined there when present. Evidence is retained locally outside the commits.

Missing external sources were filled with the required helper after checking gitlinks against the named wave worktree. External code matches that worktree, including SDL3-CS; the FNA .gitmodules repository-metadata difference is recorded separately. No gitlink changed. Initial discovery used the environment's default shell before shared rules were located; subsequent commands used Git Bash. Initial encoding/quoting and probe-setup issues are identified in evidence and are not functional RED evidence. No approval/guard refusal occurred.

No game clients, servers, jobs, coordination/account locks, credentials, remote operations or published-pack writes. No requested offline gate was skipped. Branch and worktree are preserved; no push.
