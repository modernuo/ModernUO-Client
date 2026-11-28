# Shared allocation assertion report

Base: `22bc881b5` (`wave/w1127`). Branch: `bg/alloc-assert`.
Code commit: `dd51955f5f996fe3be62735fe87fe2b5fb3aed89`. One test-only commit; no merge or push.

## Change

Added one stateless test helper, `tests/ClassicUO.UnitTests/TestSupport/AllocationAssert.cs`. It measures a synchronous batch on the calling thread, up to 200 attempts separated by 50 ms, and returns on the first batch meeting the original bound. Exhaustion reports min/max, every attempt's bytes, and attempts used. Setup and diagnostics allocations are outside the measured window; operation/setup exceptions propagate immediately. The ref-struct overload uses the same counter loop and retains warmed writer instances without boxing/capture. Existing caller warmups are retained.

Converted all single-window zero/upper-bound assertions found by scanning the whole `tests/` tree, including the four classes changed by `205d32c67`. No such counters occur in `Uo.Converter.Tests`. There are 87 helper call sites in 58 changed existing files (57 classes), covering 89 test methods including the gump measurement callers. Added four helper self-tests. No production source changed.

The three positive exact-size equality windows (one `LayerDecision`, one `WornCache`, one worn-item array) also use the helper: `AtMost(expected)` followed by the original exact equality. This retains the lower and upper size checks.

Strict bounds remain strict (`< n` becomes `AtMost(n - 1)`); zero remains exactly zero. Batch sizes are unchanged or increased. In `EffectMobileOrderQueryTests`, two 128-operation post-warm windows become one 256-operation batch, and three five-generation windows become one 15-generation batch. Atomic file checks retain ten warmup replacements and all 64 measured replacements, with the temp file recreated outside each measurement. OPL batches restore pending requests before each attempt; captures/lists clear outside measurement; growing-wave fixtures and converter sources reset to their original admission state. Functional assertions and timing bounds remain in place, outside allocation windows when originally outside them.

Evidence: `measure/alloc-assert/inventory-before.txt`, `remaining.txt`, `conversions.json`, `classes.json`, `filter.txt`, and `validated-source.json`.

## Strength checks

The helper self-tests prove that 100 escaping small-object allocations per batch fail every one of four attempts (400 calls; each measured attempt at least 2,400 B), a first-attempt-only allocation passes on a later zero batch, setup allocations are excluded, and operation exceptions are not retried. `helper-red-direct.log` records the original single-window implementation rejecting the one-off case. `converted-green2.trx` records 1,112 passed / 6 existing skips / 0 failures across affected classes, including the four helper tests.

Three scratch mutants insert an escaping `new object()` per measured operation, leaving warmup and production source untouched:

| Test | Calls/batch | Attempts failed | Minimum | Maximum |
| --- | ---: | ---: | ---: | ---: |
| `RenderPoseFactsTests.ResidentLookupAllocatesZeroAfterWarmup` | 10,000 | 200/200 | 240,000 B | 240,240 B |
| `CotOracleRound3Tests.StableEnabledHistoryMaintenanceAllocatesNoBytesAfterWarmup` | 1,000 | 200/200 | 24,000 B | 24,000 B |
| `PlayerStepOpenTests.Corpses_Check_Allocates_Nothing_When_Nothing_Opens` | 200 | 200/200 | 4,800 B | 4,800 B |

Each mutant test process failed with the helper's complete per-attempt diagnostics. Original sources were restored in a `finally` block and rebuilt before the load matrix. `mutants.json`, `mutants-restored.json`, the three `mutant-*.trx`/logs, and `.mutant.txt` scratch snapshots retain the evidence. No mutant is committed.

## Validation

| Variant | Loaded class repetitions | Per filtered run: passed / skipped / failed | Full standalone: passed / skipped / failed | Full load workers |
| --- | --- | --- | --- | --- |
| `true` | 58 classes x 20 | 1112 / 6 / 0 | 10666 / 16 / 0 | 4, all passed |
| `false` | 54 classes x 20 | 975 / 6 / 0 | 9811 / 16 / 0 | 4, all passed |

`true`: minimum two-worker overlap across a filtered process was 99.9925%; every filtered launch recorded both active load PIDs.
`false`: minimum two-worker overlap across a filtered process was 99.9864%; every filtered launch recorded both active load PIDs.

`Uo.Converter.Tests`: 305 passed, 1 skipped, 0 failed. Both Release client builds and both test builds succeeded (existing warnings remain in build logs).

Classes compiled only with devtools and absent from the nodev assembly: `ClassicUO.UnitTests.Game.Scenes.LegacyChunkItemCheckerTests`, `ClassicUO.UnitTests.Game.Scenes.LegacyChunkItemTransitionTests`, `ClassicUO.UnitTests.Renderer.CotOracleRound3Tests`, `ClassicUO.UnitTests.Renderer.CotProductionPathTests`. All classes present in each variant ran 20 times.

All final build/test processes exited 0 and all test-source hashes remained unchanged through validation. No mutant remains in the test sources.

Method: sequential Release builds of both client and unit-test variants, then, for each `CuoDevTools=true/false`, 20 fresh VSTest processes selecting every affected class plus the helper tests. Two concurrent, continuously restarted full-suite VSTest workers supply load during all 20 runs. Each filtered launch records both active background PIDs; `runs.json` records process intervals and exact commands. Background workers finish and stop before the required standalone full suite. Converter tests run afterward. All builds/tests inherit `DOTNET_GCHeapHardLimit=0x200000000` and run through `agentnice.py`; no tiering override was applied. No client runtime, job, lock, or credential use.

`validate.py` is the repeatable driver; `validation-commands.json`, `load-{true,false}/runs.json`, logs and TRX retain all results. `summary.json` checks class repetition counts and two-worker overlap. `source-stability.json` checks all test sources against pre-validation hashes. The first postcheck also included SDK output and returned nonzero solely for the converter build's three new `obj` C# files; no build/test process failed. The raw check is retained in `source-stability-including-generated.json`. The corrected audit excludes `bin`/`obj` and verified all 468 real test-source hashes unchanged. `validate.py` now uses that source-only scope for repeatability.

Implementation validation exposed and corrected two conversion mistakes: an xUnit assertion moved inside a measured batch added 176 B per attempt, and the growing-wave retry fixture initially used 128 KiB where the original used 64 KiB. Those failures remain in `converted-green.log`. A preflight nodev compile found the newly added helper import inside a dev-only using block after import ordering; it was moved outside that block. The original preflight failure is retained in `tests-false-preflight.log` and `validation-commands-preflight.json`.

The preliminary dev soak was interrupted to correct a 600-second full-suite timeout after reference evidence showed full load workers taking 1,601/1,626 seconds. Its completed filtered runs all passed and are retained under `preliminary-load-true/`; `interrupted-harness.json` records termination of only this task's process tree. The final matrix restarts all 20 repetitions with a 3,600-second full-suite cap.

A 40-attempt dev matrix was then stopped after 11 clean filtered repetitions and two clean full load suites (10,666 passed / 16 existing skips each), when a second background full suite exhausted all 40 attempts in the resident pose lookup: min 240 B, max 720 B across 10,000-call batches. Evidence is retained in `40-attempt-load-true/`. The final helper extends only the bounded retry cap to 200, retaining the same 50 ms pause, measured batch and exact zero bound; all mutation checks and the full matrix are rerun for that final helper.

Final scope review added those three exact-size windows, which had initially been classified as size controls. The pre-size dev validation (20 clean filtered runs and four clean full load suites, with the standalone full suite interrupted for this change) is retained under `pre-size-load-true/`. The complete final matrix is rerun for the final sources.

## Every converted test

The following names include all theory cases when applicable; several tests contain multiple windows. The gump relative-savings test shares the converted measurement routine but retains its original comparison (using an unbounded single measurement for each side).

- `Assets.AudioPackTests`: `A_Loose_Wave_Is_Checked_And_Read_Through_One_Handle_With_The_Same_Rules`, `A_Sound_The_Cache_Cannot_Hold_Yet_Is_Refused_Before_Its_Payload_Is_Read`, `A_Source_That_Grew_Since_Its_Probe_Is_Not_Read_Past_The_Admitted_Size_And_Evicts_Nothing`, `An_Oversized_Mp3_Is_Refused_Without_Being_Read`, `Converting_Many_Aliases_Of_One_Big_Entry_Reads_And_Holds_It_Once`, `The_Frozen_Loader_Reads_A_Loose_Wave_Through_One_Bounded_Handle`.
- `Assets.GumpPackTests`: `RecordStore_Rejects_Truncated_Huge_And_Wrapped_Tables_Before_Allocating`.
- `Assets.MiscPackTests`: `A_Forged_Multimap_Size_Is_Refused_Before_Allocating`.
- `Assets.PackCodecTests`: `Chunked_Decoder_Round_Trips_And_Allocates_Nothing_In_Steady_State`, `Record_Store_Round_Trips_Zstd_Raw_And_The_Raw_Fallback`, `Thread_Decoder_Allocates_Nothing_Per_Decode`.
- `Assets.RenderMetadataFileTests`: `Oversized_file_is_refused_before_reading_or_allocating_its_payload`, `Resident_lookup_does_not_allocate`.
- `Assets.RenderPoseFactsTests`: `ResidentLookupAllocatesZeroAfterWarmup`.
- `Assets.RenderStaticFactsTests`: `Resident_static_and_season_lookup_allocates_zero_when_warm`.
- `Assets.TextPackAuditTests`: `Font_Store_Topology_Is_Checked_Before_The_Tables_Are_Allocated`, `Oversized_Speech_File_Is_Refused_Without_Reading_It`.
- `Assets.TileDataAuditTests`: `Reader_Rejects_The_Audit_File_Of_81920_References_To_One_65535_Byte_Name_Before_Allocating_Names`.
- `Diagnostics.SlowFrameStatsTests`: `Record_Allocates_Nothing`.
- `Ecs.ActiveItemsSourceTests`: `The_Rebuild_Allocates_Nothing`.
- `Ecs.EcsSessionDriverWindowWaitTests`: `Waiting_Updates_Allocate_Nothing_And_Detach_Releases_The_Observer`.
- `Ecs.IdleCadenceCacheHashTests`: `Burst_Of_2000_Inserts_And_Lookups_Does_Not_Allocate_And_Is_Fast`, `Full_Table_Burst_Evicts_In_Write_Order_Without_Allocating`.
- `Ecs.LayerCacheCheckTests`: `A_Current_Entry_Passes_And_A_Stale_One_Is_Reported`.
- `Ecs.LayerDecisionTests`: `A_Decision_Is_The_Size_The_Memory_Summary_Counts_And_A_Hit_Allocates_Nothing`.
- `Ecs.WorldStateContentsTests`: `A_Cached_Read_Builds_Nothing_And_Allocates_Nothing`.
- `Ecs.WorldStateEquipmentReaderTests`: `A_Read_Allocates_Nothing_Both_Ways`, `The_Read_Cache_Sizes_Are_What_The_Summary_Counts`.
- `Game.ChunkLoadingTests`: `Drain_Does_Not_Allocate_Per_Frame`.
- `Game.GameObjects.FontLayoutPoolTests`: `A_Label_Reopened_Allocates_No_Layout_With_The_Pool`.
- `Game.GameObjects.PlayerStepOpenTests`: `Corpses_Check_Allocates_Nothing_When_Nothing_Opens`, `Door_Ahead_Allocates_Nothing`.
- `Game.Map.RenderGroupBehaviorTests`: `Reached_member_lookup_and_unload_reload_have_zero_warm_allocation`.
- `Game.Map.RenderGroupSourceObjectTests`: `Source_hash_binding_lookup_and_reached_block_lifecycle_allocate_zero_after_warmup`.
- `Game.Map.TileReaderTests`: `Pathfinder_CanWalk_Reuses_Its_Tile_Lists`, `Pathfinder_CreateItemList_Allocates_Nothing_With_The_Checker_Off`, `Readers_Allocate_Nothing_With_The_Checker_Off`.
- `Game.Scenes.ChunkLightCacheTests`: `LightingCache_OverflowFallsBackWithoutAllocation`.
- `Game.Scenes.EffectMobileConflictFallbackTests`: `ConflictFallbackAndImpossiblePathsAllocateNothingAfterWarmup`.
- `Game.Scenes.EffectMobileConflictIndexTests`: `AdversarialFrameRebuildAndConflictSearchAllocateNothing`.
- `Game.Scenes.EffectMobileOrderQueryTests`: `CheckerMobileJoinDeduplicatesRepeatedRunsButKeepsDistinctPreparedIndices`, `RebuildingQueryAndBoundaryEachFrameAllocatesNothingAfterWarmup`, `RepeatedOwnerFrameEqualsRawIncludingLaterDisjointExtremum`.
- `Game.Scenes.EffectMobileOrderTests`: `ThousandEffectsInDenseMobileFrameCompleteWithinBound`.
- `Game.Scenes.GpuLegacyDepthParityTests`: `DenseRoutingDrawsEachBodyOnceAndHasNoWarmAllocations`.
- `Game.Scenes.LegacyChunkItemCheckerTests`: `WarmCheckerDoesNotAllocate`.
- `Game.Scenes.LegacyChunkItemRunTests`: `WarmQueueDoesNotAllocate`.
- `Game.Scenes.LegacyChunkItemStateTests`: `WarmAdmissionDoesNotAllocate`.
- `Game.Scenes.LegacyChunkItemTransitionTests`: `FrameByFrame511512OscillationReusesStorageAndDoesNotRebuild`.
- `Game.Scenes.LegacyItemUploadTests`: `WarmUploadDoesNotAllocate`.
- `Game.Scenes.LightSearchMeasureTests`: `Warm_measurement_has_no_allocations`.
- `Game.Scenes.MeshHueParityTests`: `Translating_every_hue_allocates_nothing`.
- `Game.Scenes.RenderListsTests`: `AddGumpCommand_TypedPath_DoesNotAllocatePerCall`, `AddGumpNoAtlas_FuncPath_DoesNotAllocatePerCall`, `AddGumpNoAtlas_TextPath_DoesNotAllocatePerCall`.
- `Game.UI.ControlHoverTests`: `Without_Listeners_Hover_Allocates_Nothing`.
- `Game.UI.UiDirtyTests`: `RepeatedChildEnumerationAllocatesNothing`.
- `IO.Cp1252WriteTests`: `Writes_allocate_nothing`.
- `Network.OplRequestListTests`: `Taking_Allocates_Nothing`.
- `Network.OplRequestQueueTests`: `Draining_Allocates_Nothing`.
- `Network.Packets.GumpOpenAllocTests`: `Container_With_20_Items`, `HealthBar_Of_A_Mobile`, `NameOverhead_Of_A_Mobile`, `Paperdoll_Of_The_Player`, `ServerGump_50_Entries_20_Lines`, `ServerGump_Resend_Of_The_Open_Gump`, `ServerGump_V2_Saves_The_Token_Strings`, `Status_Of_The_Player`.
- `Network.Packets.GumpResendPatchTests`: `A_Resend_With_Unchanged_Lines_Allocates_Little_With_The_Patch`.
- `Renderer.ArtRetrySurveyTests`: `SurveySeparatesNamespacesDeduplicatesAndForgetsDepartedArt`.
- `Renderer.ChunkMaintenanceReuseTests`: `CachedUniquePageTouchesProtectExactlyTheVisibleLayers`.
- `Renderer.CotOracleRound3Tests`: `StableEnabledHistoryMaintenanceAllocatesNoBytesAfterWarmup`.
- `Renderer.CotProductionPathTests`: `StableReferenceCaptureAndReadbackDoNotAllocate`.
- `Renderer.DynamicPageTouchCacheTests`: `IndexedBaseAndEvictedLayerAreRecheckedEvenForIdenticalInput`, `TracksExactPageSequenceAndSeparatesArtFromIndexedPages`.
- `Renderer.GpuShadowSourceTests`: `ResolvingWarmShadowsDoesNotAllocate`.
- `Renderer.LandClipRefusalTests`: `ActiveAnchorStorageIsPooledAndReusedWithoutFrameAllocations`, `LatchedLegacyRefusalReusesReasonAndAllocatesNothingOnLaterFrames`, `NativeFailureSurvivesStableRequestsAndClearsOnRealInvalidation`, `NeverEnabledPreparationHasNoStateWritesOrAllocations`, `RefusedGpuPreparationIsCachedAndCanTransitionOffWithoutNativeWork`.
- `Renderer.LandInactivePathTests`: `CheckedObservationPreservesInstanceAndResidentEligibilityWithoutAllocatingPerObject`, `InactiveFlushIgnoresLandStateAndAllocatesNothing`.
- `Renderer.RenderViewReuseTests`: `StableKeyChecksDoNotAllocate`.
- `Renderer.TransKeySortTests`: `Does_Not_Allocate`.
- `Renderer.UploadReuseTests`: `WarmCachesDoNotAllocateEvenWhenContentChanges`.
- `Utility.AtomicFileTests`: `Replace_retry_machinery_allocates_nothing`, `Windows_replace_allocates_nothing_for_absolute_paths`.
- `Utility.ZlibInflaterTests`: `SteadyState_DoesNotAllocate`.

## Remaining raw counters and why retained

- `Game.UI.RefreshTextTests.Allocated`: bounded minimum of up to 40 attempts, 64 warmup calls per attempt, 50 ms pauses; all zero-allocation callers already have equivalent semantics.
- `Utility.StringHelper.Cp1252Tests.SettledAllocation`: bounded minimum of up to 40 attempts, 64 warmup calls each, 50 ms pauses, matching the result-string allocation target (zero for write paths). `StringBytes` is an exact result-string size calibration, not a zero/upper-bound assertion.
- `Utility.StringHelper.Cp1252VariantAndCacheTests.Cache_Hit_Allocates_Nothing`: up to 40 attempts with 64 warmup calls and 50 ms pauses, accepts only a zero-byte measured hit.
- `Renderer.ArtAllowanceTests.RecorderDoesNotAllocatePerFrame`: warmed 1,000-frame batches, minimum across up to 40 attempts. Equivalent zero-batch acceptance, already bounded; no pause is required for its existing strength.
- `Game.Scenes.MobileWallOrderTests.ScanAndCapDoNotAllocate` and `Game.Scenes.FrameLightsRankingTests.Commit_past_the_budget_and_FadeLowest_do_not_allocate`: warmed batches, minimum across up to 40 attempts with 50 ms pauses, already equivalent.
- `Ecs.WorldStateReaderTests.A_Walk_Allocates_Nothing`: one 200-walk warmup round then six 200-walk judged rounds, requiring minimum zero AND at most one nonzero round. This is stronger than best-of-N alone and preserves its sparse-allocation regression detection.
- `Game.GameObjects.ObjectSizeTests.InstanceBytes`: four-attempt minimum for instance-size reporting and a positive-allocation assertion, not a zero/upper-bound check.
- `Game.GameObjects.PlayerStepOpenTests.Door_Ahead_Allocates_Nothing`: only the old implementation's positive-allocation control remains; the zero-allocation path was converted.
- `Ecs.EcsPacketCostBench` and `Game.Scenes.EffectMobileOrderPerformanceTests`: allocation/time reporting benchmarks without allocation upper-bound assertions.
- `TestSupport.AllocationAssert`: the one shared measurement loop itself.

The whole-tree rescan and independent code review found no remaining single-window zero/upper-bound assertions. Existing repeated checks above were preserved per the brief rather than weakening their acceptance criteria.

## Review and scope

Independent review examined all 58 changed existing files, the helper/self-tests and remaining counters; no important finding remains. One suspected idle-cache retry issue was retracted after confirming successful restores remove their keys, so each retry still inserts absent keys. No production edits, write-site-budget regeneration, merge, push, clients, jobs, locks or credentials.

Accepted costs: test-only delegate/diagnostic allocations outside measurement (the default 200-entry `long[]` is 1,624 B on this x64 runtime), and up to 9.95 seconds of pauses on an exhausted assertion plus batch execution. No client memory/frame-time cost. No performance claim is made on this loaded machine.

Perf opportunities: none identified within this test-only scope.


## Fix round 1

**Stopped at the requested production-edit boundary. Test fixes are committed; complete validation is NOT green or complete.**

Original head: `dd51955f5f996fe3be62735fe87fe2b5fb3aed89`, branch `bg/alloc-assert`. **Rebased**, rather than merged, onto current `wave/w1127`, `b3752dd1e4b5fb0b013e8d527140b16d1949a1f5`, without conflicts. The original conversion commit became `a8d08e431080463a823cc0ace8aad4a13f32ff47`.

Fix commit **`75c0a1ac3`** changes nine test files only. A test-loop AggressiveOptimization trial (`d7e3e6e04`) did not resolve the load failure and was reverted by `0dc75dfd4`; it has no net source effect. Final sources match all **477** real test-source hashes captured before the first fix matrix. Docs commit `87d6ac3f5` records this result in the poc-log; final branch head is `87d6ac3f5e1c05840dc388d4a0af324697e401be`. No production edits, push, or merge into another branch.

### Implemented

AllocationAssert runs up to **40 settling batches**, pausing **50 ms** between attempts, then **exactly six additional judged batches**, with no early acceptance or failure. At most one judged batch may exceed the original inclusive bound. Settlement exhaustion lists every settling count; judgment failure lists all settling counts and all six judged counts. The return value is the minimum judged count. This is a finite six-batch coverage horizon, not a guarantee about arbitrarily rare future allocations.

AtomicFile aggregates **64 replacement subwindows per batch**, with recreation outside every subwindow through the per-call setup hook. GumpPack and TextPack construct their Actions inside the measured callbacks again.

Six post-base raw windows now use the helper, retaining original work, warmups and zero bounds:

- `RenderMountMetadataTests.Warm_Resolution_Allocates_Nothing`: 10,000 warm plus 10,000 measured resolutions, both enabled values, exact sum -360,000.
- `RenderMetadataFallbackTests.Custom_Row_Reaches_Item_Pick_And_Shared_Extraction_And_Invalidates_Cached_Selection`: 1,000 extraction/select/Legacy+GPU resolve/emit iterations; separate 1,000 Animation.Update warm plus 1,000 measured updates; every original switch state and functional assertion.
- `ReplayAdmissionRegressionTests.FeatureRewriteDoesNotAllocateOnFramePath` and `SettingRewriteDoesNotAllocateOnFramePath`: 20 warm plus 100 measured transforms per case.
- `ReplayInputDigestTests.WarmWriterDoesNotAllocatePerFrame`: five warm plus 20 measured Run calls, retaining writer reuse.

`RenderPoseFactsTests.ResidentLookupAllocatesZeroAfterWarmup` retains its original conversion, 1,000 warm plus 10,000 measured calls and exact sum 40,000. Whole-tests grep found no other unconverted single-window zero/upper bounds. Previously documented repeated, positive-allocation, size-calibration and reporting controls remain unchanged. Inventory: `raw-after.txt`; filter: 62 classes including helper self-tests in `classes.json`/`filter.txt`.

### Completed verification

| Check | Result |
| --- | --- |
| Red self-tests against original helper | 8 expected failures / 3 passes |
| Final helper tests, devtools true, tiering ON | 14 passed / 0 failed / 0 skipped |
| Final helper tests, devtools false, tiering ON | 14 passed / 0 failed / 0 skipped |
| Initial affected-class run, devtools true | 1,308 passed / 6 existing skips / 0 failed |
| First matrix, final net sources | Two filtered repetitions passed, each 1,308 / 6 skips / 0 failed; full load worker exposed pose failure |
| Both Release test builds, including referenced client and release-diagnostics guard | Passed; existing warnings retained |
| Final source restoration | All 477 real source hashes match first-matrix sources; no mutant/diagnostic source remains |

The 14 self-test cases cover alternating batches, both phases of one allocation per 1,001 calls with 1,000-call batches, escaping per-call allocation, first-attempt-only allocation, one noisy first/last judged batch with all six judged, setup exclusion, operation/setup/judged/per-call-setup exceptions without retry, and aggregate64/setup exclusion. Evidence: `self-red.trx`, `self-final-{true,false}.trx`. **Custom_Row passed with tiering ON** in the clean affected-class runs; the unresolved failure is the pose lookup.

The reviewer's exact AtomicFile reproduction passes with the old independent structure after **127 calls / 63 real allocations**. The new aggregate rejects it after 40 batches of 64: **768 B in every batch**, 2,560 calls / 1,280 real allocations. `mutant.json`, scratch harness source and build log retain the proof. The reverted optimization trial also rejected an escaping allocation per pose operation: all 40 batches failed at **240,000 B**. Its source was restored exactly. No production mutation was made.

### Production blocker

An unprofiled full-suite load worker failed `RenderPoseFactsTests.ResidentLookupAllocatesZeroAfterWarmup`: **all 40 settling batches dirty**, minimum **240 B**, maximum **8,440 B**. Logs and two clean filtered runs remain in `pre-pose-harness/`. The test-loop optimization trial also failed loaded judgment: settle `[0]`, judged **[0, 240, 0, 240, 0, 240]**; another full worker judged `[0, 0, 0, 240, 0, 240]`. The ineffective trial was reverted. Shutdown receipts: `interrupted-matrix.json`, `interrupted-optimized-matrix.json`.

Integer-only OSR, scratch pose profiling, and a primitive loop concurrent with forced GCs measured zero and did not explain the failure. A temporary diagnostic version of the **actual pose test** then captured exact allocations inside its original 10,000-call product window using the existing native allocation-stack profiler. One **240 B** window recorded three objects, zero overflow and successful stack snapshots:

- **168 B**: `RuntimeType.InitializeCache` → `Enum.IsDefinedPrimitive` → `Enum.IsDefined` → `Uo.Pack.RenderPoses.Resolve` → `RenderMetadata.ResolvePose`.
- **27 B (32 B aligned)** and **40 B**: `EnumInfo.Create` / `CreateAndCache` / `InitializeEnumInfo` → the same IsDefined/Resolve path.

The production call is **`src/Uo.Pack/RenderPoseFacts.cs:121`, `Enum.IsDefined(key.Pose)`**. The captured objects total 240 B after alignment; other windows recorded six objects / 480 B. Raw: `alloc-trace/actual-pose-50888-3.txt` and other rounds. Decoded: `pose-stacks-decoded.txt`. Diagnostic source/restoration: `actual-pose-diagnostic-source.txt`, `actual-pose-diagnostic-restored.json`. The native profiler uses fixed native storage and contains no forced GC or cache invalidation.

This directly attributes the instrumented window to cache initialization reached from production. Profiling changes execution; it does **not** prove why warm caches reinitialize or that every unprofiled 240 B reading has the same cause. Independent unprofiled load failures establish the unresolved guard failure. Avoiding the captured hot-path cache allocations requires production work at that call, outside this task's scope. **Stopped without editing production**, as requested. Independent read-only review agrees the evidence justifies this stop.

The diagnostic filtered run is **not validation**: 1,190 passed, 118 failed, six existing skips. Its 117 replay failures report `INVALID_INPUT: inherited environment/renderer override conflict`, caused by diagnostic `CUO_EXACT_*` variables outside replay's admitted environment; the other failure is the instrumented pose guard. Every name/message is retained in `diagnostic-failures.json` and `test-results.json`.

### Incomplete reruns and handoff

The **20 repetitions per converted class under two full-suite workers in both variants remain incomplete**. Standalone full ClassicUO.UnitTests suites and Uo.Converter.Tests were **not completed/run** after the fix. No full-suite success is claimed. Both interrupted matrices were stopped, final clean binaries rebuilt through the self-test commands, and no owned test process remains running.

A production owner must resolve the IsDefined allocation path before the strict guard can pass reliably. Then rerun `validate.py` from this worktree through agentnice with tiering ON and the 8 GiB heap cap. It rebuilds both variants, runs the full two-worker/20-repetition matrices and standalone full suites, then converter tests. `summarize.py` checks repetitions, worker overlap and TRX results. Preserve these failed runs when restarting.

Evidence: **`measure/alloc-assert-fix1/`**, mirrored to coordinator state, including commands, environment, source hashes, PIDs/intervals and completed results. No clients, jobs, coordination/account locks, credentials, production edits, allowlist regeneration, push or merge into another branch. Initial rule discovery used the environment shell before external agent-rules.md was found; subsequent commands used Bash. No approval denial occurred.

Accepted costs: at least seven and at most 46 whole batches per successful assertion, up to 1.95 seconds of settling pauses plus batch execution, and approximately 416 B of default diagnostic arrays outside measurement on x64. No client allocation, memory or frame-time cost is introduced.

Perf opportunities: **avoid recurring enum-cache allocation**, `src/Uo.Pack/RenderPoseFacts.cs:121`; allocation-free validation of the closed PoseKind domain would remove the captured IsDefined initialization path. Evidence: three objects / 240 B per captured cache event. Production change deferred.


## Fix round 2

Base: `87d6ac3f5`, branch `bg/alloc-assert`. Production commit **`d1bed1c23`** and separate test commit **`dee4429c6`**. No amend, rebase, merge or push.

### Production change and regression guard

`RenderPoses.Resolve` now validates the closed byte-valued `PoseKind` domain with `key.Pose > PoseKind.Seated`. It no longer enters the `Enum.IsDefined` cache-initialization path captured in Fix round 1. Invalid pose bytes, invalid directions and unknown bodies still return default facts. The other 14 hot enum call sites use single-bit mask tests instead of `HasFlag`: two death-group lookups in `AnimationsLoader`, nine per-object overhead filters, one incoming locked-features handler and two outgoing character encodings. Every tested mask is a single nonzero bit, so the result is unchanged.

No allocation bounds, warmups, batch sizes, settlement/judgment policy, attempt caps or allocation-helper code changed. The original helper SHA-256 matches after diagnostic restoration (`profile-source-restored.json`). No new runtime table, cache, pool, retained state or per-frame allocation was introduced.

`HotPathEnumApiTests` scans compiled IL in five explicit types: `RenderPoses`, `AnimationsLoader`, `NameOverHeadManager`, `PacketHandlers`, and `NetClientExt`, including nested compiler-generated methods. It rejects Enum IsDefined/GetValues/GetNames/GetName/Parse/TryParse/GetUnderlyingType/HasFlag and Type.IsEnumDefined outside constructors. Constructor/static-initializer load validation remains allowed. The final guard failed against original production binaries on all **15** hot API calls (`guard-red.trx`); the scratch harness preflight accessibility error and earlier expanded guard runs are preserved separately. Green focused tests: **31 passed, zero failed**, each variant (`focused-{true,false}.trx`). The new pose test compares every one of the 256 byte values with the original enum validity semantics, plus direction/body rejection. A before/after Cecil inventory confirms exactly the intended 15 calls removed and no new enum API calls (`enum-il-{before,after}.txt`).

### Other load-only failures: exact native profiling

Each named test was run in three fresh diagnostic VSTest processes while two original full-suite workers supplied load. Dense effects exercised all eight theory cases each time. All **12 processes / 33 cases passed**; their original measured windows produced **no nonzero allocation trace files**. These runs do not reproduce the earlier failures and therefore cannot attribute them to enum caches or to a different production cause. No speculative production edit was made for these four tests.

| Diagnostic target | Fresh processes | Cases per process | Result / attribution |
| --- | ---: | ---: | --- |
| `CotOracleRound3Tests.StableEnabledHistoryMaintenanceAllocatesNoBytesAfterWarmup` | 3 | 1 | Passed; no nonzero window captured; cause unconfirmed |
| `EffectMobileOrderTests.ThousandEffectsInDenseMobileFrameCompleteWithinBound` | 3 | 8 | Passed; no nonzero window captured; cause unconfirmed |
| `CotProductionPathTests.StableReferenceCaptureAndReadbackDoNotAllocate` | 3 | 1 | Passed; no nonzero window captured; cause unconfirmed |
| `PlayerStepOpenTests.Corpses_Check_Allocates_Nothing_When_Nothing_Opens` | 3 | 1 | Passed; no nonzero window captured; cause unconfirmed |

The temporary helper arms the same native profiler immediately before the original byte baseline and disarms it after the original byte sample, with trace-path construction and diagnostics outside measurement. No forced GC or cache invalidation is used. `profile-summary.json` verifies both worker intervals covered every diagnostic process. Source was restored in `finally`; clean test binaries were rebuilt before the load workers started. After all twelve diagnostics completed, only those two owned load process trees were stopped (`profile-load-stopped.json`); their exit 1 is intentional interruption, not a full-suite test verdict. Diagnostic source and exact commands remain in `profile-helper-source.txt`, `profile.py`, `profile-commands.json` and the per-test TRX/log folders.

The unchanged native profiler also passed the positive sensitivity control: **100 escaping byte[128] allocations, 15,200 measured bytes, exactly 100 records, zero overflow, all 100 stack snapshots successful** (`sensitivity.log`, `sensitivity-stacks.txt`, `sensitivity.json`). This establishes capture sensitivity; zero diagnostic windows do not establish a root cause.

### Completed validation

Method: `validate.py` through agentnice, explicit `DOTNET_TieredCompilation=1` and `DOTNET_GCHeapHardLimit=0x200000000` (8 GiB); no tiering/PGO/OSR override inherited. Sequential Release client and test builds for both variants, then 20 fresh filtered processes per variant with two continuously restarted full-suite load workers. Each filtered launch records both active load PIDs. Load workers finish before the standalone full suite. Converter tests follow. Earlier Fix round 1 runs remain untouched; all Fix round 2 evidence is under **`measure/alloc-assert-fix2/`**.

| CuoDevTools | Filtered repetitions / classes present | Per filtered run: passed / skipped / failed | Standalone full: passed / skipped / failed | Completed full load workers | Min. two-worker overlap |
| --- | --- | --- | --- | ---: | ---: |
| `true` | 20 / 65 | 1418 / 6 / 0 | 10920 / 16 / 0 | 6 | 99.9922% |
| `false` | 20 / 59 | 1128 / 6 / 0 | 9858 / 16 / 0 | 4 | 99.9832% |

`Uo.Converter.Tests`: **305 / 1 / 0** (passed / skipped / failed). Both explicit Release client builds and both test builds exited zero; existing compiler/analyzer warnings remain in logs. `summarize.py` checks all discovered requested classes ran exactly 20 times, worker overlap, complete TRX/process results, all five build/converter commands and source stability. Final summary checks: **PASS**. All **1341** production/test source hashes unchanged through validation (`validated-source.json`, `source-stability.json`).

Compiled-out requested classes in `false`: `ClassicUO.UnitTests.Game.Scenes.LegacyChunkItemCheckerTests`, `ClassicUO.UnitTests.Game.Scenes.LegacyChunkItemTransitionTests`, `ClassicUO.UnitTests.Renderer.CotOracleRound3Tests`, `ClassicUO.UnitTests.Renderer.CotProductionPathTests`, `ClassicUO.UnitTests.Replay.ReplayAdmissionRegressionTests`, `ClassicUO.UnitTests.Replay.ReplayInputDigestTests`.

Skip totals come from individual TRX `NotExecuted` results. This VSTest version writes `Counters.notExecuted=0` despite six/sixteen/one skipped results. The raw counters and the first derived summary are preserved (`summary-raw-counters.json`); the corrected summary adds a `skipped` field and checks passed + failed + skipped equals total for every process. No test rerun or result was discarded.

No client, server, job, coordination/account lock or credential operations; no allowlist regeneration. FrameStats/live renderer measurements were not run under the explicit no-clients constraint; no CPU/frame-time improvement is claimed. Initial rule discovery used the environment shell before the external agent-rules.md was located; subsequent commands used Bash. No approval denial occurred.

### Perf opportunities

- **Avoid reclaimable enum metadata caches in hot validation/flag tests** — `src/Uo.Pack/RenderPoseFacts.cs:122` and the other hot sites in the inventory below. Fix round 1 captured RuntimeType.InitializeCache/EnumInfo initialization under Enum.IsDefined: three objects / **240 B aligned** per captured cache event (`measure/alloc-assert-fix1/pose-stacks-decoded.txt`). Addressed this round in `d1bed1c23`; exact source/IL inventories and the loaded allocation guards provide regression evidence. HasFlag replacements are conservative removal of the API boundary; no allocation or timing savings is claimed for formerly JIT-intrinsified cases.

### Accepted costs

No added client retained memory, caches or allocations. The IL guard and exhaustive-domain test add test-only reflection/IL reads and setup allocations; those are outside all product measurement windows. The pre-existing bounded assertion policy remains unchanged.

### Enum API inventory

Full-tree source search: `enum-api-before.txt`, `enum-expanded-before.txt`, and all `.ToString(` candidates in `tostring-candidates.txt`. A Cecil scan of shipping assemblies identifies typed enum receivers, implicit enum concatenation and generated record formatting (`enum-il-before.txt`). No `Enum.GetName`, `Enum.GetUnderlyingType`, `typeof(...).IsEnumDefined`, enum aliases or static Enum imports were found in src. Converter-only tools are listed for completeness; no runtime Uo.Net/Uo.Render.App matches were found.

| Source call site (base revision) | Class | Reason | Disposition |
| --- | --- | --- | --- |
| `tools/ClassicUO.Assets.Mul/AnimationsLoader.cs:737` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `tools/ClassicUO.Assets.Mul/AnimationsLoader.cs:744` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `tools/ClassicUO.Assets.Mul/AnimationsLoader.cs:754` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `tools/ClassicUO.Assets.Mul/AnimationsLoader.cs:761` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `tools/ClassicUO.Assets.Mul/AnimationsLoader.cs:1307` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `tools/ClassicUO.Assets.Mul/AnimationsLoader.cs:1312` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `src/Uo.Replay/ReplayValidation.cs:25` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayValidation.cs:26` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayValidation.cs:69` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayValidation.cs:75` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayValidation.cs:115` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayValidation.cs:120` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayValidation.cs:122` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayValidation.cs:138` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/ClassicUO.Client/Configuration/GraphicsTiers.cs:86` | cold | Configuration/environment parsing at setup | Leave cold call unchanged |
| `src/Uo.Replay/ReplayHeader.cs:54` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayHeader.cs:55` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayHeader.cs:76` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/Uo.Replay/ReplayHeader.cs:112` | cold | Container admission scan or offline ReplayWriter serialization; outside capture/playback methods | Leave cold call unchanged |
| `src/ClassicUO.Assets/AnimationsLoader.cs:540` | hot | Death animation group lookup | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Assets/AnimationsLoader.cs:545` | hot | Death animation group lookup | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/DevBench.cs:2525` | cold | Developer diagnostic command parsing | Leave cold call unchanged |
| `src/ClassicUO.Client/Replay/ReplaySceneManifest.cs:86` | cold | Replay admission/configuration/manifest validation | Leave cold call unchanged |
| `src/ClassicUO.Client/Replay/ReplayAdmission.cs:111` | cold | Replay admission/configuration/manifest validation | Leave cold call unchanged |
| `src/ClassicUO.Client/Replay/ReplayAdmission.cs:246` | cold | Replay admission/configuration/manifest validation | Leave cold call unchanged |
| `src/ClassicUO.Client/Replay/ReplayAdmission.cs:272` | cold | Replay admission/configuration/manifest validation | Leave cold call unchanged |
| `src/ClassicUO.Client/Replay/ReplayAdmission.cs:273` | cold | Replay admission/configuration/manifest validation | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/Ecs/EcsSessionDriver.cs:851` | cold | Developer diagnostic command parsing | Leave cold call unchanged |
| `src/Uo.Pack/RenderStaticFacts.cs:73` | cold | Pack table constructor/load validation or conversion-time coverage validation | Leave cold call unchanged |
| `src/Uo.Pack/RenderStaticFacts.cs:113` | cold | Pack table constructor/load validation or conversion-time coverage validation | Leave cold call unchanged |
| `src/Uo.Pack/RenderSeasonFacts.cs:31` | cold | Pack table constructor/load validation or conversion-time coverage validation | Leave cold call unchanged |
| `src/Uo.Pack/RenderPoseFile.cs:140` | cold | Pack table constructor/load validation or conversion-time coverage validation | Leave cold call unchanged |
| `src/Uo.Pack/RenderPoseFacts.cs:77` | cold | Constructor validates loaded authored rows | Leave cold call unchanged |
| `src/Uo.Pack/RenderPoseFacts.cs:121` | hot | Resident pose lookup | Closed PoseKind byte range |
| `src/Uo.Pack/RenderMetadataFile.cs:26` | cold | Pack table constructor/load validation or conversion-time coverage validation | Leave cold call unchanged |
| `src/Uo.Pack/RenderMetadataFile.cs:38` | cold | Pack table constructor/load validation or conversion-time coverage validation | Leave cold call unchanged |
| `src/Uo.Pack/RenderMetadata.cs:31` | cold | Pack table constructor/load validation or conversion-time coverage validation | Leave cold call unchanged |
| `src/Uo.Pack/RenderGroupFacts.cs:19` | cold | Pack table constructor/load validation or conversion-time coverage validation | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:63` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:69` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:76` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:77` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:78` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:79` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:80` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:81` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/NameOverHeadManager.cs:82` | hot | Per-object render-list overhead eligibility | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/Managers/InfoBarManager.cs:33` | cold | InfoBarBuilderControl construction (configuration UI) | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/Managers/MacroManager.cs:25` | cold | Static readonly name table initialized once | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/CharCreation/CreateCharTradeGump.cs:156` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/CharCreation/CreateCharTradeGump.cs:165` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/CharCreation/CreateCharTradeGump.cs:173` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/Login/CharacterSelectionGump.cs:94` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/Login/CharacterSelectionGump.cs:96` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/CharCreation/CreateCharAppearanceGump.cs:357` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/CharCreation/CreateCharAppearanceGump.cs:358` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Network/PacketHandlers/PacketHandlers.Login.cs:161` | hot | Incoming packet handler | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:84` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:85` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:86` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:87` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:88` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:89` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:90` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:91` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/NameOverHeadHandlerGump.cs:92` | cold | Login/character creation or overhead-settings UI construction | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Gumps/ResizableJournal.cs:517` | cold | Tab context-menu construction | Leave cold call unchanged |
| `tools/Uo.Converter/LayerRulesJson.cs:553` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `tools/Uo.Converter/LayerRulesJson.cs:555` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `src/ClassicUO.Client/Network/Harness/NetReplay.cs:357` | cold | Configuration/environment parsing at setup | Leave cold call unchanged |
| `tools/Uo.Converter/Program.cs:88` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `src/ClassicUO.Client/Network/OutgoingPackets/OutgoingPackets.Login.cs:224` | hot | Outgoing packet encoding (character creation; conservatively included) | Bit mask test; each constant is a single nonzero bit |
| `src/ClassicUO.Client/Network/OutgoingPackets/OutgoingPackets.Login.cs:235` | hot | Outgoing packet encoding (character creation; conservatively included) | Bit mask test; each constant is a single nonzero bit |
| `tools/Uo.Converter/RenderSemanticJson.cs:66` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `tools/Uo.Converter/RenderSemanticJson.cs:68` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `tools/Uo.Converter/RenderStaticJson.cs:43` | cold | Converter/MUL importer only; not called by the shipping client | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Controls/MacroControl.cs:18` | cold | Static readonly name table initialized once | Leave cold call unchanged |
| `src/ClassicUO.Client/Game/UI/Controls/MacroControl.cs:19` | cold | Static readonly name table initialized once | Leave cold call unchanged |

All remaining enum string formatting is cold/on-demand diagnostic or UI construction work. IL offsets identify compiler-generated/implicit calls that source grep alone cannot name.

| Enum formatting call site | Receiver | Class / reason |
| --- | --- | --- |
| `ClassicUO.Assets:ClassicUO.Assets.ProfessionLoader.ParseFilePart IL_0202` | `ClassicUO.Assets.SkillEntry/HardCodedName` | cold: Profession file load |
| `ClassicUO.Utility:ClassicUO.Utility.Profiler/ProfileData.ToString IL_0036` | `ClassicUO.Utility.Profiler/ProfilerContext` | cold: Diagnostic text formatting |
| `cuo:ClassicUO.Diagnostics.WriteWindow IL_020c` | `ClassicUO.FramePhase` | cold: Diagnostic text formatting |
| `cuo:ClassicUO.Diagnostics.WriteWindow IL_02a8` | `Uo.Render.DiagMetric` | cold: Diagnostic text formatting |
| `cuo:ClassicUO.DllMap.Init IL_001d` | `System.Runtime.InteropServices.Architecture` | cold: Native DLL setup |
| `cuo:ClassicUO.RendererStartup.UseCompatibility IL_0034` | `ClassicUO.WorldRendererMode` | cold: Renderer startup/recovery diagnostic summary |
| `cuo:ClassicUO.RendererStartup.UseGpuAfterArtRecovery IL_0031` | `ClassicUO.WorldRendererMode` | cold: Renderer startup/recovery diagnostic summary |
| `cuo:ClassicUO.RendererStartup.BeforeDevice IL_012d` | `ClassicUO.WorldRendererMode` | cold: Renderer startup/recovery diagnostic summary |
| `cuo:ClassicUO.RendererStartup.AfterDevice IL_008f` | `ClassicUO.WorldRendererMode` | cold: Renderer startup/recovery diagnostic summary |
| `cuo:ClassicUO.Replay.ReplayVariantPolicy.get_ReferenceKey IL_0010` | `Uo.Replay.ReplayRenderer` | cold: Replay policy/hash setup |
| `cuo:ClassicUO.Replay.ReplayVariantPolicy.PolicyHash IL_002d` | `ClassicUO.Replay.ReplayPlaybackMode` | cold: Replay policy/hash setup |
| `cuo:ClassicUO.Replay.ReplayVariantPolicy.PolicyHash IL_0047` | `Uo.Replay.ReplayTier` | cold: Replay policy/hash setup |
| `cuo:ClassicUO.Input.MouseWheelEventArgs..ctor IL_001f` | `ClassicUO.Input.MouseEventType` | cold: Invalid-direction exception message only |
| `cuo:ClassicUO.Input.KeysTranslator.GetMouseButton IL_0015` | `ClassicUO.Input.MouseButtonType` | cold: HotkeyBox binding-edit UI text |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_01d9` | `ClassicUO.Game.Data.Flags` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_01fa` | `ClassicUO.Game.Data.NotorietyFlag` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_031a` | `ClassicUO.Game.Data.CharacterSpeedType` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_033b` | `ClassicUO.Game.Data.RaceType` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_0377` | `ClassicUO.Game.Data.Direction` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_0428` | `ClassicUO.Game.Data.Flags` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_04dd` | `ClassicUO.Game.Data.Layer` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_0519` | `ClassicUO.Game.Data.Direction` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.UI.Gumps.InspectorGump.GetGameObjectProperties IL_05ac` | `ClassicUO.Game.Managers.CUSTOM_HOUSE_MULTI_OBJECT_FLAGS` | cold: Object inspector diagnostics |
| `cuo:ClassicUO.Game.Data.SpellDefinition.CreateReagentListString IL_0142` | `ClassicUO.Game.Data.Reagents` | cold: Spellbook gump construction; custom reagent label fallback |
| `cuo:ClassicUO.Game.Data.SpellsBushido..cctor IL_000a` | `ClassicUO.Game.Data.SpellBookType` | cold: Static spell table initialization |
| `cuo:ClassicUO.Game.Data.SpellsChivalry..cctor IL_000a` | `ClassicUO.Game.Data.SpellBookType` | cold: Static spell table initialization |
| `cuo:ClassicUO.Game.Data.SpellsMagery..cctor IL_000a` | `ClassicUO.Game.Data.SpellBookType` | cold: Static spell table initialization |
| `cuo:ClassicUO.Game.Data.SpellsMastery..cctor IL_008d` | `ClassicUO.Game.Data.SpellBookType` | cold: Static spell table initialization |
| `cuo:ClassicUO.Game.Data.SpellsMysticism..cctor IL_000a` | `ClassicUO.Game.Data.SpellBookType` | cold: Static spell table initialization |
| `cuo:ClassicUO.Game.Data.SpellsNecromancy..cctor IL_000a` | `ClassicUO.Game.Data.SpellBookType` | cold: Static spell table initialization |
| `cuo:ClassicUO.Game.Data.SpellsNinjitsu..cctor IL_000a` | `ClassicUO.Game.Data.SpellBookType` | cold: Static spell table initialization |
| `cuo:ClassicUO.Game.Data.SpellsSpellweaving..cctor IL_000a` | `ClassicUO.Game.Data.SpellBookType` | cold: Static spell table initialization |
| `cuo:ClassicUO.Game.Scenes.GameScene.SocketOnDisconnected IL_0073` | `System.Net.Sockets.SocketError` | cold: Disconnect error message |
| `cuo:ClassicUO.Game.Scenes.GameScene.GpuUpdateStaticSeason IL_00f6` | `ClassicUO.Game.Managers.Season` | cold: Season table rebuild diagnostic message |
| `cuo:ClassicUO.Game.Scenes.LoginScene.OnNetClientDisconnected IL_0078` | `System.Net.Sockets.SocketError` | cold: Disconnect error message |
| `cuo:ClassicUO.Game.Scenes.LoginScene.OnNetClientDisconnected IL_00ca` | `System.Net.Sockets.SocketError` | cold: Disconnect error message |
| `Uo.Pack:Uo.Pack.AtlasPage.MipBytes IL_004e` | `Uo.Pack.PixelFormat` | cold: Unsupported pixel format exception message |
| `cuo:ClassicUO.PreDeviceDecision.PrintMembers IL_001c` | `ClassicUO.WorldRendererMode` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.PostDeviceDecision.PrintMembers IL_001c` | `ClassicUO.RendererOutcome` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayTimelineEntry.PrintMembers IL_0043` | `Uo.Replay.ReplayEventKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayTimelineEntry.PrintMembers IL_00d1` | `Uo.Replay.ReplayPhase` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayDigestDifference.PrintMembers IL_001c` | `Uo.Replay.ReplayDigestKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayFrameToken.PrintMembers IL_00aa` | `Uo.Replay.ReplayTier` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayFrameToken.PrintMembers IL_0103` | `Uo.Replay.ReplayFreezePolicy` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayObjectIdentity.PrintMembers IL_001c` | `ClassicUO.Replay.ReplayObjectKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayCaseId.PrintMembers IL_0153` | `ClassicUO.Replay.ReplayPixelPolicy` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayCaseId.PrintMembers IL_017a` | `ClassicUO.Replay.ReplayPixelPolicy` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayVariantPolicy.PrintMembers IL_003a` | `ClassicUO.Replay.ReplayPlaybackMode` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayVariantPolicy.PrintMembers IL_0061` | `Uo.Replay.ReplayTier` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayVariantPolicy.PrintMembers IL_0088` | `Uo.Replay.ReplayRenderer` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Replay.ReplayVariantPolicy.PrintMembers IL_00c8` | `Uo.Replay.ReplayFreezePolicy` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Game.TextQuadCacheKey.PrintMembers IL_00ea` | `ClassicUO.Game.FontStyle` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Game.Data.ItemAbilities.PrintMembers IL_0043` | `ClassicUO.Game.Data.Ability` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Game.Data.ItemAbilities.PrintMembers IL_006a` | `ClassicUO.Game.Data.Ability` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Game.Scenes.EffectOrderResult.PrintMembers IL_006a` | `ClassicUO.Game.Scenes.EffectOrderDecision` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Game.Scenes.GpuWorldRenderer/FallbackDraw.PrintMembers IL_0113` | `ClassicUO.Renderer.SpriteCaptureMode` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `cuo:ClassicUO.Game.Scenes.GpuWorldRenderer/FallbackDraw.PrintMembers IL_013b` | `ClassicUO.Game.Scenes.GpuWorldRenderer/FallbackKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.C.PrintMembers IL_001c` | `Uo.Pack.LayerCondKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.RenderGroupMember.PrintMembers IL_00b8` | `Uo.Pack.RenderGroupRole` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.ItemVisualFacts.PrintMembers IL_001c` | `Uo.Pack.ItemVisualFields` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.ItemVisualFacts.PrintMembers IL_0043` | `Uo.Pack.MountBodyMode` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.PoseKey.PrintMembers IL_0091` | `Uo.Pack.PoseKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.RenderMetadataDependency.PrintMembers IL_001c` | `Uo.Pack.RenderDependencyKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.PoseVisualFacts.PrintMembers IL_001c` | `Uo.Pack.PoseVisualFields` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.PoseVisualFacts.PrintMembers IL_0043` | `Uo.Pack.PoseVisualFields` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.PoseVisualFacts.PrintMembers IL_0217` | `Uo.Pack.PoseVisualFields` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.RenderPoseRecord.PrintMembers IL_0043` | `Uo.Pack.PoseKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.SeasonVisualFacts.PrintMembers IL_001c` | `Uo.Pack.SeasonVisualFields` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.RenderSeasonRecord.PrintMembers IL_001c` | `Uo.Pack.GraphicKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.StaticVisualFacts.PrintMembers IL_001c` | `Uo.Pack.StaticVisualFields` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.StaticVisualFacts.PrintMembers IL_0043` | `Uo.Pack.StaticVisualFields` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.StaticVisualFacts.PrintMembers IL_006a` | `Uo.Pack.StaticClassification` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.StaticVisualFacts.PrintMembers IL_0091` | `Uo.Pack.TreePresentation` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.StaticVisualFacts.PrintMembers IL_00b8` | `Uo.Pack.FieldVisualClass` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.StaticVisualFacts.PrintMembers IL_0180` | `Uo.Pack.LightClass` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.StaticVisualFacts.PrintMembers IL_01f8` | `Uo.Pack.StaticFacing` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.StaticVisualFacts.PrintMembers IL_0220` | `Uo.Pack.CotOverride` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Pack:Uo.Pack.RenderStaticRecord.PrintMembers IL_0043` | `Uo.Pack.RenderContext` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Render:Uo.Render.ArtGrowthPlan.PrintMembers IL_0043` | `Uo.Render.ArtFallbackReason` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Render:Uo.Render.ArtCapacityOutcome.PrintMembers IL_001c` | `Uo.Render.ArtCapacityState` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Render:Uo.Render.ArtCapacityOutcome.PrintMembers IL_0043` | `Uo.Render.ArtFallbackReason` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Render:Uo.Render.Renderer/FrameTarget.PrintMembers IL_00b8` | `SDL3.SDL/SDL_GPUTextureFormat` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayAction.PrintMembers IL_001c` | `Uo.Replay.ReplayActionKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayAction.PrintMembers IL_0043` | `Uo.Replay.ReplayActionOrigin` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayAction.PrintMembers IL_006a` | `Uo.Replay.ReplayCallbackId` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayVisualControl.PrintMembers IL_001c` | `Uo.Replay.ReplayVisualKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayPresentationDecision.PrintMembers IL_001c` | `Uo.Replay.ReplayPresentationKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.SnapshotSelector.PrintMembers IL_00c8` | `Uo.Replay.ReplayTier` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.SnapshotSelector.PrintMembers IL_0108` | `Uo.Replay.ReplayFreezePolicy` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayHeader.PrintMembers IL_014b` | `Uo.Replay.ReplayProvenance` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayHeader.PrintMembers IL_0172` | `Uo.Replay.ReplayCaptureMode` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayPacketDefinition.PrintMembers IL_0021` | `Uo.Replay.ReplayPacketDirection` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplaySetting.PrintMembers IL_003a` | `Uo.Replay.ReplayValueType` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
| `Uo.Replay:Uo.Replay.ReplayIndexEntry.PrintMembers IL_001c` | `Uo.Replay.ReplayIndexKind` | cold: Compiler-generated record diagnostic formatting; no per-frame caller |
