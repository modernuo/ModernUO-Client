# T10 integration report

Completed locally on `bg/integrate-t10`; no push. Base `108bf1e0f` (wave/w1127), incoming `d6887fb3306a043aeaada922be2fb4275fda6dee` (bg/vmeta-t10, including Fix rounds 1–2). One merge commit contains conflict resolution, roof gate unification, this report and the integration log entry; no follow-up commit is needed. The final merge/head hash and commit audit are recorded in `measure/integrate-t10/completion.json`. Worktree and branch are preserved.

## Integration

Resolved five conflicts: retained both appended sections in data-formats, diagnostics, pack-format and poc-log; combined T12 roof and T10 foliage individual-view admission in GameSceneGpuPrepare. All three T10 sorting changes coexist with T12 roof predicates and T13b caster/body queue policy. The auto-merged CoT reference keeps T12 independent roof/CoT creation snapshots and T10 independent foliage traversal, prequeue admission and histories. Profiles schema 3 remains restricted to enclosure profiles; pose schema-2 caster fields remain intact.

`RenderRoofFacts.Connected` now calls `RenderGroupFactResolver.Enabled(index)` and resolves both sources through `TryResolve`. T12's separate master/index gate is removed. Continuity, both enclosure entry points, foliage and roof connectivity share the render_metadata plus enabled/admitted/source-bound/resident/revocation boundary. Roof-role and same-group comparisons, null-anchor compatibility and true when neither source has applicable Roof facts remain unchanged. The old Current.Enabled expression was exactly the effective RenderMetadata setting; the earlier index resolution already refused unadmitted/nonresident bindings. This changes ownership of admission, preserving behavior.

T10 Fix round 1 shared admission and early seed discovery remain; Fix round 2 retains exact member-object geometry and excludes every direct tile at both ScanStep origins. No tile re-walk or global enclosure depth clamp was introduced. T13b static shadow culling, T15a item presentation, T13a phases, T09b placement patches and T04 source-art helpers have no production diff from the starting wave. Settings defaults, gameplay/world-state writes, projection, cache policy and pack content retain their reviewed behavior.

The merge message carries the reviewed T10 implementation summary and both fix rounds, including the existing deferred Quiet edge and live-enclosure limitation.

## Verification

Both explicit client Release builds passed with zero errors. All builds, suites and probes ran sequentially through full-path agentnice, `DOTNET_TieredCompilation=1`, `DOTNET_GCHeapHardLimit=0x200000000`, and default MSBuild/xUnit parallelism. The normal isolated shipping diagnostics guard, write-site budgets and unchanged shared AllocationAssert checks ran. No thresholds, skips, exclusions, allowlists or guard opt-outs changed. Existing compiler/analyzer warnings remain in logs.

| Gate | Passed | Failed | Existing skips |
| --- | ---: | ---: | ---: |
| ClassicUO.UnitTests developer | 12353 | 0 | 16 |
| ClassicUO.UnitTests shipping | 10962 | 0 | 16 |
| Uo.Converter.Tests developer | 414 | 0 | 1 |
| Uo.Converter.Tests shipping | 414 | 0 | 1 |
| Retained T13b/T15a reviewer developer | 53 | 0 | 0 |
| Retained T13b/T15a reviewer shipping | 53 | 0 | 0 |
| Combined checker gate developer | 973 | 0 | 0 |
| Combined checker gate shipping | 699 | 0 | 0 |

All final full-suite skip names equal the previous wave integration's lists. Exact test names, command/cwd/environment/exit receipts, TRX, dependency hashes and source pins are in the evidence. All **1723** pinned source/project/build inputs stayed unchanged through final verification and commits.

### Initial failure retained

The first full developer suite had 12352 passes, one failure and 16 existing skips: `AllocationAssertTests.JitOnAnotherThreadDoesNotDiscardOrChangeBatchBytes(allocate: True)` measured 8000 B against its existing 24 B bound. Both theory cases passed in isolation on unchanged assemblies; a fresh full developer run then passed with default parallelism and no code/test/budget changes. The exact cause of that transient measurement is not established. The initial log, TRX, matrices and receipt remain under `initial-failures/full-dev-final/`; it is not counted as a successful gate. Setup also encountered two mixed-encoding poc-log parsing errors before conflict resolution; these are harness history, not functional RED evidence.

## Retained differentials

All required compatibility comparisons have **zero differences** on the merged tree in both variants. Every standalone run has a fresh working directory; every copied first-party production dependency matches fresh merged test-output hashes. Of 532 retained reviewer/probe C# source files, 528 are exact byte copies and four change only temporary paths from the prior worktree to the current run directory. Project paths point to this worktree. The audit verifies each adaptation; logic and assertions remain unchanged. No new normalization or frozen-reference change was introduced.

- T10: all four metadata/group combinations retain exact pre-T10 records for 20 consumer fallback rows, 280 expanded geometry fallback rows and all 248 legacy foliage seed histories per variant. Complete 24-row consumer and 320-row geometry output files are byte-identical to accepted Fix round 2 results, including authored both-ON controls. Standing/step, source ordering, direct offsets, wrong socket, high/low seeds, source lifecycle, foliage, enclosure and warmed allocation controls pass.
- T12: all eight variant × metadata × group canonical outputs are 4214784 bytes and byte-identical to the pre-T12 reference, SHA-256 `e4404b2827d4c9f63ca9e62a29618197a84cad4abcd532c7b0d47b4336d553d1`. Roof admission tests retain valid, other-role, absent, refused and revoked cases across all four switches.
- T13b: all 26 retained raw comparisons match accepted references, including drawing/seasonal fallback, scene admission, Ground-only reach, margin switches and ring culling. Authored reach and combined shadow/phase controls also pass.
- T15a integration: retained independent/frozen-extractor matrices and phase-aware combined picker tests pass against current assemblies. This includes the exact expanded reviewer sources and their unchanged assertions.
- T04 integration: 994080 source-art/collector/scenery records per variant equal the original 31f2811c4 reference, and all eight original stump rows match. Main/context OFF/no-facts and accepted seed streams retain raw equality against retained accepted outputs.
- Retained T04/T11 probes: 120960 fallback cases, 1536 projectile scenarios / 39168 updates, eight Rows lines and 2125824 seated histories / 80781312 draws per variant match accepted references.

There are 50 retained T13b/T04/T11 raw comparisons in addition to the T10/T12 matrices and T15a assertion matrices. Group, roof, shadow, phase and item checker gates also pass. No requested offline gate was skipped.

## Review, accepted costs and limits

Author integration review only, honoring sequential execution; no new independent review is claimed. No unresolved integration finding remains. Source audit confirms the protected wave paths and incoming direct geometry fixes are unchanged. No new retained fields, arrays, caches, pools or delegates were added by gate unification; additional shared predicate calls have unmeasured CPU cost. Inherited T10 reverse dictionary/enclosure-volume storage and T12 derived roof storage remain as reported by their tasks. Warmed allocation checks establish synthetic helper behavior, not live alloc/frame or GC acceptance.

The existing T10 Resolve.Quiet entirely-below-mobile seed/remote-higher-member discovery edge remains separately documented and unchanged. Live enclosure submission awaits replay T3/T4; explicit live-multi roof connectivity still awaits an attachment contract. Native pixels, replay/device acceptance, live FrameStats/GC, timing and default-on/content acceptance remain separate work, as in the incoming tasks.

## Perf opportunities

None newly established by this integration. Inherited repeated group source/dictionary resolution and roof/CoT fact lookups remain candidates for separately measured work; no speculative optimization was added.

## Evidence and operations

Evidence is in `measure/integrate-t10/`, with a durable mirror under the same relative path in coordinator state. It includes the implementation ledger, exact commands/receipts, logs/TRX, source/dependency pins, original probe sources, raw outputs, comparison summaries, author audit and completion receipt. Missing external contents were copied from the authorized wave worktree after verifying matching FNA/SDL/FileEmbed gitlinks, excluding Git metadata and generated build folders. Gitlinks are unchanged. Generated loose Data, if any, is quarantined in evidence after verification.

Initial rule discovery used the default environment shell before shared agent-rules.md was located; subsequent shell commands use explicit Git Bash. No approval/guard refusal occurred. No game clients/servers, jobs, coordination/account locks, credential operations, remote operations or published-pack writes. No push.
