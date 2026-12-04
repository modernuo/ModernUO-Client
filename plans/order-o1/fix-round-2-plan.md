# Order O1 fix round 2 implementation plan

**Goal:** Preserve witnessed failures under partial coverage and remove disabled dev hook calls.
**Spec:** External `plans/order-o1/checker-ext-brief.md`, `fix-round-1.md`, and `reviews/order-o1-rereview-1.md`.
**Architecture:** Completeness qualifies coverage; observed failures remain cumulative and flow into existing window deltas. Conditional hook wrappers inline a static readonly gate and isolate enabled work in cold bodies.
**Constraints:** Developer-only, bounded enabled work, one-line production hooks, separate code/docs commits, no push/merge/client/bench runs. All builds/tests use agentnice and the 8 GiB GC hard limit.

- [x] Add partial split table, external parity, truncated intra parity, and real End/window regressions in `OrderLogicalFixTests.cs`; observe failures before changing counters.
- [x] Remove completeness suppression from witnessed failure counters in `OrderLogicalScene.cs`; verify regressions.
- [x] Retain the unknown disjoint control and add a comparable disjoint parity regression; verify the latter fails with the baseline overlap guard removed.
- [x] Capture baseline optimized `OffCalls` output; split all Conditional logical hooks into aggressive-inline gates and non-inline cold bodies; retain zero allocation and inspect optimized output with all controls unset.
- [x] Build/test the complete ClassicUO unit suite in both variants sequentially; rerun timing failures before investigation. Keep normal release diagnostics guard enabled.
- [x] Review the diff, commit code/tests, update diagnostic semantics and private review response, write the five-line summary, commit docs separately.


Verification: initial selected run 5 failed/3 passed; corrected targeted run 135 passed. Full dev 14843 passed/26 skipped; nodev 13008 passed/16 skipped; zero failed. Both client variants built; all 33 release guard checks passed in each suite. OFF JIT is one-byte ret with zero-allocation probe pass. L2 parity assertion failed on the extracted 07884fc43 evaluator and passed on current code. Read-only source review found no new actionable issues. Code commit 17451125b; documentation follows separately.
