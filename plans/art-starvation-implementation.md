# GPU art starvation implementation plan

> Execute inline using superpowers:executing-plans. Owner authorization: build request, 2026-11-26.

**Goal:** Bound GPU art growth, preserve complete frames during Compatibility fallback, and retry when demand subsides.
**Architecture:** Record distinct demand separately from loading. Admit replacement bytes before copies; a host transaction gates target mutation. Release GPU world resources at a frame boundary, warm Compatibility into temporary targets, and later recreate GPU only after sustained fitting demand.
**Tech Stack:** C#, FNA, SDL_GPU, xUnit.
**Spec:** plans/art-starvation-design.md, amended by the owner's 2026-11-26 request (automatic retry supersedes the session latch).

## Global constraints

- Provisional per-client art ceilings: Low/Medium/High 256/320/512 MiB, reserve 256 MiB, named together.
- Recovery deadline 1500 ms; preserve saved Auto/Gpu preference; localized one-time notice.
- Default-on gpu_art_starvation; developer-only independent CUO_GPU_ART_STARVATION_CHECK; build both variants.
- No new per-frame allocation; no physical shrinking; no bench/client jobs; full unit suites once at final verification.
- Code commits first, developer and narrative docs separately. Preserve existing uncommitted design/log work.

## Review focus

- Upload/prefetch backlog must not fabricate demand; repeated touches and frame resets must deduplicate.
- Multiple growths must account for retired arrays until fence retirement.
- No displayed target or matching light mutation before readiness; settle expiry cannot override safety.
- Cold required animation lookups and retained looks must block candidate commit without waiting on speculative loads.
- Retry must handle scene changes, failed allocations, resize, and repeated fallback without flapping.

### Task 1: Demand and bounded growth (phase 1)

- [x] Add failing policy/demand/recovery tests alongside Renderer tests; run focused filter and observe failure.
- [x] Add ArtAllowance/ArtDemand and outcome contracts in Uo.Render; integrate PageResidency, WorldOptions, WorldRenderer and Renderer copy boundary; add independent checker.
- [x] Run focused renderer tests; commit core demand/growth.

### Task 2: Complete-frame transition (phase 1)

- [x] Add failing frame transaction/deadline tests.
- [x] Record GPU FNA overlay draws until admission; add release-safe host transition, invalidate derived state, temporary Legacy target pair, required-lookup readiness, localized loading/notice/status.
- [x] Run focused tests and both client builds; commit fallback core separately.

### Task 3: Sustained fitting-demand retry (phase 2)

- [x] Add failing retry tests for sustained frames, margin, backoff, scene changes and failed recovery.
- [x] Survey demand without GPU allocations while Legacy draws; retry with 120 consecutive fitting frames, 20% margin, exponential 5..60 second backoff; use the same target/readiness transaction.
- [x] Add FrameStats window demand-page/byte maxima; run focused tests; commit retry.

### Task 4: Verify and document

- [x] Whole-branch review and fixes; both builds; full ClassicUO and converter suites once through agentnice with GC limit.
- [x] Append art starvation stress/multi-client/normal-scene coverage to external batch README; submit no jobs.
- [x] Update design, developer docs and poc-log in separate commits; report tests, accepted costs and open questions.

## Execution record

- Base: 82c2854f74a6e238beebecbd84687a6bf3ac42cf; existing linked worktree bg/art-starvation verified. Initial design/log edits were retained.
- Task 1: complete. Commit 0458c5211 adds demand/admission/recovery contracts, copy-boundary suppression and independent checker; ports four recovery fixtures from d3faa8642. Initial tests failed for missing policy types; focused phase-1 run passed 42 tests.
- Task 2: complete. Commit 4ae32660f adds deferred FNA overlays, host fallback, localized notice/loading/status, required-lookup readiness and temporary candidate targets. Both Release variants built.
- Task 3: complete. Commit f7d1682aa. Retry shares phase 1's admission/transaction refactor. Fresh GPU admission uses a conservative CPU upper bound, rather than keeping a warm GPU world. Hysteresis is 120 frames and 20% margin; failure backoff 5..60 seconds, reset after 30 seconds stable GPU recovery. FrameStats stores exact 64-bit window peaks including held frames.
- Ruling: the owner's build request approves implementation and supersedes the old design STOP and session-only latch; no additional permission gate is required.
- Ruling: retry surveys all Land/Static pages in the fresh GPU request rectangle (including initial prefetch), original/season alternatives and flat/stretched land choices, plus whole Legacy meshes/multis and submitted dynamic references. It may delay retry; it cannot intentionally omit shader-hidden baked scenery. No new ECS read/update path was introduced.
- Read-only review identified worker join timeout, partial-construction cleanup, native candidate error callbacks/null attachments, resize state restoration, missing first-sight/drop readiness, truncated 32-page chunk membership, texmap namespace aliasing, fence-query versus deferred-destroy accounting, and stale open Options status. All were addressed before the final full suites. A narrow FNA callback scope avoids a vendor/native dependency change and restores the original callbacks.
- Focused review regression run: 269 passed, including native callback round trip, blocked-worker teardown, 33-page cached chunks, namespace/byte arithmetic, completeness, retry/backoff, metrics and passive observation. Real GPU/AOT fault/pixel/alloc gates remain external batch needs.
- No bench/client jobs submitted. Test needs appended under art starvation in the sibling state repository's measure/batch-1126/README.md.

- Final ClassicUO full suite ran once: 9478 passed, 1 failed, 6 skipped (5m02s). The failure was the settle classification described above, then corrected; focused follow-up including both resume/recreation cases, art regressions and release diagnostics passed 318/318 (32s). The full suite was not repeated.
- Ruling: the portable array-layer cap is 256, the Vulkan core minimum, rather than assuming a Roadmap 2022/Vulkan 1.4 device. This does not bind the current 2048px 256/320/512 MiB art tiers; querying a larger device-specific limit for smaller-page packs is a follow-up. Reference: https://docs.vulkan.org/refpages/latest/refpages/source/Required_Limits.html.
- Converter full suite ran once: 167 passed, 1 skipped, no failures (2m02s).
- Ruling: a live tier grant change queues the same safe transition before prepare; retained art is never relabeled with a smaller grant. GPU retry recreates under the new grant. This may add a cold transition even for a grant increase; revisit after integration measurements.
- Final code head: f7d1682aa. Latest explicit dev build: 12 warnings, zero errors; final nodev build: 38 warnings, zero errors.
- Task 4: complete. Full suites once, targeted regression corrections verified, both final explicit Release variants built, no jobs submitted. Logs: sibling state repository measure/batch-1126/art-starvation/. Developer and narrative docs are committed separately.
