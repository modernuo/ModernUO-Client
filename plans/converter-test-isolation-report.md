# Converter test isolation

Base: `wave/w1127` at `371b65f4038cc3e99f46bc099c23ddb8534aa752`.
Branch: `bg/converter-test-isolation`. Code tip: `7c6a45ef6` (commits `8dfefa705`, `fee533c5c`, `7c6a45ef6`). The final report/evidence commit follows these code commits.

## Change

`Verify` now keeps its error counter, failure queue and animation-failure flag in an `AsyncLocal` run context. `Reset()` replaces that context rather than clearing a queue another run still uses. Parallel manifest/check workers inherit the same context and retain the existing atomic error count, first-100-message limit and first-30-console-message limit. Existing entry points and CLI messages remain unchanged. Callers of individual verification stages must call `Reset()` before starting a run; `Run()` already does so.

All 16 `ConvertOptions` settings use an execution-flow-local options record. Assignments create a new snapshot, so a child invocation can change threads, facets or output policy while parent/sibling flows retain their settings. Workers inherit the selected snapshot. The `Facets` collection retains its existing API; callers assign a fresh set, as the CLI and current tests do.

The frozen importer still contains source buffers, file handles and codec caches with process lifetimes. Replacing their ownership would require an importer-lifetime redesign beyond the verification fix. `LegacyImportTests`, `BodyChoicesInstallTests`, `ClilocOverridesFoldTests` and `RenderPoseEncodingTests` therefore share `ConverterStateCollection`, with `DisableParallelization=true`. This also prevents unrelated readers from overlapping CLI tests that change remaining global stage configuration. Other classes retain xUnit default parallelism, and the regression tests explicitly run overlapping tasks.

## Static inventory

The baseline declaration inventory is [mutable-static-inventory.txt](../measure/converter-test-isolation/mutable-static-inventory.txt). [static-state-disposition.txt](../measure/converter-test-isolation/static-state-disposition.txt) identifies the test consumers and disposition of every group, including readonly references to mutable collections, fallback sentinels and per-thread scratch state.

The audit covers every C# source file in `tools/Uo.Converter`, `tools/ClassicUO.Assets.Mul` and `tools/ClassicUO.IO.Mul`. It includes `Verify`, conversion policy, `TextConvert`, `AnimConvert`, `PageCodec`, `IndexedPages`, `AudioConvert`, frozen loader buffers/counts and public sentinels. `BodyChoices.Default` and `.Legacy` return new instances; its static arrays and the `BodyPlan` lookup dictionaries are read-only after initialization, rather than a global current body selection.

## Red before green

Two verifications of synthetic loose-file packs overlap through task completion signals, without sleeps. The failing verification reports a missing `prof.txt`; the clean verification resets and completes while the failing run remains active. Before the fix, the first run then sees an empty failure queue. A second test records 40 failures from parallel workers, starts a child run, and shows the parent retaining only the child's one failure before the fix. Both pass with the new context, including continuation after `await`.

The options test changes threads/facets in a child flow and checks that its workers inherit them while the parent retains its own snapshot. Before the fix the parent observes one thread instead of three. The three regression tests passed after the fix. [regression-summary.json](../measure/converter-test-isolation/regression-summary.json) preserves the expected and observed red results; raw red/green logs and TRX files remain in the output folder.

## Validation

Outputs and executable reproduction scripts: `measure/converter-test-isolation/`.

- Initial full suite: 348 passed, 1 skipped, 0 failed, 349 total.
- Requested repeated suites: **20/20 passed in each variant, 40/40 total, zero failures**. Every run has 348 passed and the same one skipped test (349 total). That is 13,920 passing test executions and 40 skips. [repeat-summary.json](../measure/converter-test-isolation/repeat-summary.json) records every invocation; [validation-summary.json](../measure/converter-test-isolation/validation-summary.json) aggregates verified TRX outcomes.
- Repeated test invocations took 119.90 to 170.40 seconds each (5400.06 seconds total). The machine is shared; these are correctness-run durations, not performance comparisons.
- Both Release variants build. Existing nullable/analyzer/package warnings remain; no new warning is introduced by the added tests.
- The skip is `LegacyImportTests.Verify_Fails_A_6144_Wide_Felucca_Built_From_The_7168_Wide_Uoml_Map0`, whose separate legacy install is unavailable. The modern install tests, including the reported equipment-animation case, run.
- `repeat-suite.py` builds each variant once and alternates 20 complete test runs per variant, sequentially, with no xUnit parallelism override. Each invocation writes its own log/TRX, checks exit status and records counters. Every dotnet process uses the required heap cap and the batch runs under `agentnice`.
- `cli-check.py` generates a small synthetic MUL install and metadata pack, then compares the baseline and fixed CLI on that exact pack. Metadata success (exit 0) and unsupported-manifest refusal (exit 1) require raw stdout/stderr byte equality. General `Verify.Run` success (exit 0) and corrupt-manifest verification (exit 2, two failures from the manifest worker) compare all diagnostic bytes with only existing elapsed-time and peak-working-set telemetry masked. A literal whole-output comparison for these timed commands would compare measured runtime/RSS rather than CLI behavior. Both fixed variants passed all four CLI comparison cases. Raw streams are retained locally; comparison hashes are recorded in [cli-comparison-true.json](../measure/converter-test-isolation/cli-comparison-true.json) and [cli-comparison-false.json](../measure/converter-test-isolation/cli-comparison-false.json). A harness rerun initially included its prior corruption fixture twice in the manifest; both binaries refused it with the same exit 1. The harness now removes that fixture before rebuilding the pack, and both complete comparisons were rerun successfully.
- External dependencies were initially empty and were copied from the user-specified source worktree, excluding git metadata and build outputs. No external files are staged.

No clients, jobs, locks, credentials, merge or push are involved. No pack format or runtime client behavior changes.

## Accepted costs

One small results object and queue per reset, plus a small options-record allocation per setting assignment. Options/result reads also perform AsyncLocal lookups; converter-throughput overhead was not benchmarked. These are converter costs, not per-frame client costs. Four test classes intentionally run without overlap because their remaining importer dependencies are global. No performance claim is made.

## Perf opportunities

None proposed in this change. Source-file-keyed animation cache ownership is a correctness/lifetime follow-up, not a measured performance opportunity.
