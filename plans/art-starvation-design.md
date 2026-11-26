# GPU art cache starvation: bounded growth, then Legacy

Status: **implementation authorized by owner, 2026-11-26; implemented with CPU/build verification; GPU integration gates pending**. Owner contract: 2026-11-26. Inspected base/head `82c2854f74a6e238beebecbd84687a6bf3ac42cf`, branch `bg/art-starvation`.

## Decision and scope

When the art pages required by a frame exceed GPU art capacity, grow within a per-instance byte allowance. If the requirement cannot fit, or growth fails, switch the session to Legacy (player-facing name: Compatibility). Never present the known capacity-starved GPU frame. Correctness applies in Low, Medium, High, Auto selection, and explicitly selected Gpu; quality changes memory headroom, not whether missing art is acceptable. The owner approved fallback for forced Gpu as well as Auto; startup unavailability and device loss keep their existing fatal contracts.

The owner authorized implementation in this worktree on 2026-11-26. Phase 1 implements growth and Compatibility fallback; phase 2 adds automatic retry on this branch. The original session-latch proposal below is superseded by that decision. No client or bench jobs are submitted by this implementation task. General device loss remains a fatal device error: Legacy uses the same device and cannot cure it. Indexed animation capacity is a separate namespace; report it separately and retain its existing policy in this change. A promise of no missing art here concerns capacity-starved art, not every possible missing pack asset or animation failure.

## Evidence and current behavior

Evidence in sibling state repository `cuo-poc-state`: `measure/gpu-art-stress/analysis-1337.md`, `followup.md`, and `handoffs/gpu-art-stress.md`. These files are external inputs, not tracked files in this worktree. Owner memory inputs: `cache-memory-design.md`, `multi-instance-requirement.md`, `owner-decisions-1126.md`; tier proposal: state repository `plans/perf-budget-tiers.md`.

- Six-layer run bench-001337: estimated nine on-screen pages and about ten pages protected by whole-chunk touching. Effect table entry `FFFFFFFF`, resident count six, no load failures. Different subsets survive return teleports. This is capacity starvation with high confidence, not demonstrated mapping corruption.
- Default24: effect crops match pack pixels after eviction/reload. This does **not** resolve the original default24 effects-clipping report.
- Recovery follow-up reports four deterministic recovery tests and 839 renderer tests passing on its separate branch. These are reported evidence, not tests rerun here; `PageResidencyRecoveryTests.cs` is absent at this base and must be integrated or ported before extending it.
- One result lookup during design: `rf-agent job result bench-001430` returned **queued, no result yet**. No polling or result claim. Coordinator should inspect 12-layer captures and recovery when available; no design premise depends on their success.

Relevant source at this base:

| File | Current behavior / required change |
| --- | --- |
| `src/Uo.Render/PageResidency.cs` | `Touch` protects resident layers; `_requested` also serves prefetch/stale-queue logic. `MissingVisible` counts calls, not distinct pages. `PickLayer` refuses current-frame victims. Loaded blocked jobs stay staged. Add independent demand accounting and explicit capacity outcome. |
| `src/Uo.Render/GrowthPolicy.cs` | Existing batch/occupancy growth, doubling and 120-frame deferral. Art constants start=max=24. Demand shortage must bypass that delay. |
| `src/Uo.Render/ChunkStore.cs`, `WorldRenderer.cs` | Cached chunk lists still touch pages; dynamic touches run every frame, sometimes through `DynamicPageTouchCache`. Whole drawn chunks conservatively demand pages beyond the viewport. |
| `src/Uo.Render/Renderer.cs` | Uploads/growth occur in copy pass, page table then uploaded, then world render pass; `StreamOnly` can submit copies without overwriting the target. Add a decision after uploads and before opening world render pass. |
| `src/ClassicUO.Client/Game/Scenes/GpuWorldRenderer.cs` | Builds `WorldOptions`; owns facet/world lifetime. Translate capacity outcome for the host. |
| `src/ClassicUO.Client/Game/Scenes/GameScene.cs`, `GameSceneGpuWorld.cs`, `GameSceneGpuPrepare.cs` | World prepare/capture, GPU-specific walk shortcuts, preserved world/lights and `WorldSettleGate`. Capacity hold must override settle timeout. |
| `src/ClassicUO.Client/GameController.cs`, `RendererStartup.cs`, `RendererSelection.cs`, `Configuration/Settings.cs` | Effective renderer and startup choice; developer `TrySwitch` only assigns a setting under `CUO_DEVTOOLS`. Add a narrow release-safe transition with cleanup and a session latch. |

## Approaches

1. **Reuse larger-array allocation plus GPU copy (recommended).** Already implemented in `PageResidency.Grow`; preserves logical page IDs, physical layer indices and baked chunk buffers. Add allowance admission and explicit failure reporting. Cost: temporarily hold both arrays and copy every resident mip.
2. **Drop old array and recreate/reload to avoid overlap.** Less peak memory, but discards all resident art, increases disk/decode work and prolongs a held frame. Keep as a future memory-pressure alternative; do not add a second replacement algorithm in this fix. When copy admission fails, Legacy is the specified escape.
3. **Multiple array banks.** Avoids copying, but requires shader/table encoding, binding, and backend limit work. Too broad for this fix. Existing SDL texture creation fixes layer count; the current code has no in-place layer append operation.

The owner chose grow-then-Legacy and approved the copy replacement strategy, provisional ceilings, temporary candidate targets and 1500 ms recovery deadline.

## Detection: demand, residency, and loading are separate

Define `RequiredArtPages` as the distinct valid logical art/texmap pages referenced by the frame's submitted scenery chunks and dynamic instances, including effects and season mappings. This is conservatively the submitted/protected set, not a pixel-exact visible set. It includes pages protected by whole-chunk touching; exclude ring/packet prefetch, stale queue entries, old residents and indexed animation pages. Conservative fallback is an accepted initial cost; do not count whole pack or accumulated session history.

Add a per-residency frame stamp array and a preallocated list of required logical page IDs, both sized by `LogicalCount`, plus counters reset by `BeginFrame`. First `Touch(page, frame)` per demand epoch records the page even if already resident; repeats do not increment distinct demand. Use a monotonically unique demand epoch or reset stamps on world/frame-counter reset. Keep `_requested` semantics intact: `Prefetch` must never mark required demand. Resident-only dynamic fast path and cached chunk reuse must feed the same `Touch` recorder. Avoid a per-frame set allocation or full logical-table scan.

Demand is complete only after static and dynamic extraction/touches, before capacity admission/upload. When chunks arrive later, count them in that later frame. Missing chunks are streaming incompleteness, not evidence that current art demand fits the eventual scene. Never cache a previous frame's demand count as a capacity decision.

At that point:

1. `required > Layers`: hard capacity shortage now; request sufficient growth immediately, irrespective of completed loads, upload budget, current resident count, hold state or the 120-frame occupancy deferral.
2. `required <= Layers` with required table entries `0xFFFFFFFF`: loading/upload incompleteness, not capacity proof. Preserve ordinary eviction of unneeded layers. A nonresident page alone does not trigger a ceiling fallback.
3. After copies/uploads, recompute missing required entries from the recorded list. The shader's existing `FFFFFFFF` sentinel means unresident; it is not itself an error classification. Never remove its defensive handling or map it to layer zero.
4. If hard shortage cannot grow within allowance, report terminal `AllowanceExceeded`, `PeakAllowanceExceeded`, `LayerLimit`, or `GrowthAllocationFailed` with counts/bytes. Do not keep retrying a failed allocation every frame. A staged page blocked with `required <= Layers` is separately diagnosed as budget delay, failed load or mapping/queue error; do not mislabel it capacity starvation.

Proposed small outcome contract, owned by `Uo.Render`, contains `Ready`, `Loading`, `Grew`, or `FallbackRequired` plus reason, required count, missing-after-upload count, current/target layers and byte values. The library does not change client settings or display UI.

## Allowance: bytes per process, not a layer count

Use checked 64-bit arithmetic. `B = PageFormats.ChainBytes(PageSize, MipCount, UploadFormat)`; actual upload format matters (16-bit expansion doubles bytes). `Lmax = min(logical page count, supported/validated layer limit, floor(steady allowance / B))`. Never use `MaxLayers = Math.Max(start, allowanceLayers)` to silently override a lower allowance. Validate options before constructing the residency and size bookkeeping to its admitted maximum.

Owner-approved **PROVISIONAL** values, all **MiB per client**, not measured GPU-wide free memory; reconcile them after four-client measurements:

| Quality | Steady art-array ceiling | Temporary replacement reserve | Maximum live art-array bytes |
| --- | ---: | ---: | ---: |
| Low | 256 | 256 | 512 |
| Medium (default) | 320 | 256 | 576 |
| High | 512 | 256 | 768 |

The temporary reserve is an upper bound used only during replacement, not preallocated memory. Admit both `newLayers * B <= steady ceiling` and `all still-live art arrays + new array bytes <= steady ceiling + reserve`. Track retired arrays until a submission fence proves them retired; calling `SDL_ReleaseGPUTexture` does not immediately free their bytes. If exact retirement accounting cannot be wired initially, allow only one replacement outstanding and conservatively keep its old-byte charge until drain/retirement. No unbounded sequence of overlap allocations.

For 2048px/six-mip native16 art, `B` is about 10.664 MiB: 24 layers ~256 MiB, 30 ~320 MiB, 48 ~512 MiB. RGBA8 is twice that: at these ceilings roughly 12/15/24 layers fit. Calculate floors from exact bytes, not rounded MiB. Tier memory increments over Low are at most 64/256 MiB for this art ceiling; those consume the tier's existing shared feature budget and cannot be promised on top of all other tier features. Coordinator must reconcile the ledger before approving these defaults. Correctness fallback still operates in Low.

Start at `min(24, Lmax)` so ordinary native16 login retains the existing 24-layer start; constrain expanded formats to their byte ceiling. A development six-layer override sets the **start** separately from the allowance; add explicit fixed-ceiling controls for fallback testing. Scope old `CUO_GPU_GROW=0` and stress overrides clearly: a fixed six-layer test must fall back, not disable the safety path. Initial allocation failure during startup remains governed by startup selection; after successful world startup, starvation uses this design.

Growth target: reuse geometric `NextFor`, clamped to `Lmax`, but verify it fits the live-byte limit. If geometric headroom fails peak admission, try the smallest target that fits **all required pages** before concluding peak failure. Do not grow one layer repeatedly toward a known requirement. Never grow just because a prefetch/upload batch plus old residents exceeds capacity: eviction can suffice. Optional proactive/thrash growth uses only uncommitted headroom and shares the same admission; hard demand takes priority.

This is an art sub-budget, **not** a total process memory cap. Staging, animations, instances, render targets, Legacy/UI atlases, decoded CPU data and GC remain separately charged and reported. Four clients at the provisional steady art ceilings consume about 1/1.25/2 GiB; four simultaneous maximum overlaps can consume 2/2.25/3 GiB, before other consumers and driver overhead. These are estimates, not guarantees that a given iGPU can allocate them. Allocation may fail below the ceiling and must trigger fallback.

Integrate later with the owner-agreed per-instance dynamic LRU budget: one local budget provider grants art, animation and Legacy sub-budgets, including overlap reservations. GPU visible/protected pages are not evicted to satisfy prefetch. Legacy retains its existing dynamic atlas LRUs and floors; fallback is not permission to make them unlimited. Future Memory use Auto/Balanced/Low/Custom per-client MB is independent of graphics quality; effective allowance is the lower of quality headroom and available user/global-client grant. Auto's cross-process RAM split and the UI are follow-up work; do not invent a shared decoded cache or promise that process-local counters detect the other clients. The shared layer remains the OS file cache over immutable pack data.

## Growth lifetime and frame presentation

Reuse `Grow`'s new-array creation and per-resident-layer/per-mip `SDL_CopyGPUTextureToTexture` inside the copy pass. All surviving pages keep their physical indices and page-table values. No chunk rebake, generation bump, or reinterpretation of sprite page IDs. Failed creation leaves the old texture and mapping intact; return a terminal capacity outcome to the host rather than merely setting `GrowFailed` and continuing indefinitely.

Bind `Pages.Texture` only after growth; no consumer may retain the old handle. Copy old pages, upload completed required pages, upload any changed page table, close copy pass, then decide whether to draw. Commit CPU resource state consistently with command submission. A failed submission/device error follows existing device failure handling, not a successful-growth or fallback claim.

If a shortage is detected, suppress this frame's world **and matching light/composite updates** until the required set is placed. Submit streaming copies only; preserve the last complete world/light targets and continue UI, input, network and updates. Do not run Legacy from inside an SDL copy pass or halfway through an FNA batch. When there is no valid preserved world (login/resize), show a loading surface rather than uninitialized/black world contents.

The late GPU outcome alone is insufficient: `DrawWorldGpu` currently selects the world target before `gpu.Render`. **Choose a preparation/admission split**: collect GPU instances and defer FNA world draws without binding/clearing the displayed target; perform capacity admission and streaming uploads; only a complete required set authorizes target mutation and the subsequent GPU/FNA/light draws. Preserve the current draw order when replaying deferred draws; do not advance effects/weather/gameplay twice. Refactor `GpuWorldRenderer.Render`/`WorldRenderer` so preparation and upload outcome are available before the host starts those draws. A rejected frame never starts them. This split avoids another permanent target pair. Never assume setting `StreamOnly` after an earlier FNA clear restores the previous frame. Submission/device failure during an admitted draw remains the existing device-error case.

Hard unfit or allocation failure queues fallback immediately, committed at the next safe frame boundary (at most one scheduled draw later, excluding the actual resource drain). Successful growth may still need loads; starvation hold deadline is **1500 ms monotonic wall time** from first shortage, matching the current settle scale. At deadline without a complete required set, request Legacy with a distinct `GrowthRecoveryTimeout` reason. This deadline must not reset on each small demand change, and `WorldSettleGate` expiry must never release a known starved target for presentation. A new valid GPU target ends the shortage episode. This extra deadline applies to starvation recovery; ordinary streaming behavior outside such an episode is unchanged.

## Hysteresis, reclamation and retry

- Grow immediately for hard demand; do not wait for a repeated-frame threshold. Existing occupancy/thrash heuristics may govern optional headroom growth only.
- Proposed first implementation: **no in-world physical art shrink**. Retain the acquired high-water capacity for the active GPU world; free it at fallback or world teardown. This avoids shrink/grow copy stalls and is bounded by the ceiling. State this departure from the longer-term dynamic-budget goal explicitly.
- Follow-up reclamation policy: after 5 minutes with required high-water below half capacity (1 minute continuously unfocused/minimized), consider shrinking toward the start/floor plus 25% headroom, never below the required set. Use monotonic time, a 60-second no-resize cooldown, and the same peak reservation; rebuild at an idle/held boundary. An allowance reduction cannot be enacted by merely lowering a counter while the old texture remains allocated: shrink safely or switch to Legacy. Do not add a fixed three-second eviction timer.
- Phase 1 latches Compatibility; phase 2 supersedes that latch with a CPU-only demand survey. It unions current Legacy dynamic references and whole meshes (including multis) with every Land/Static in a conservative block rectangle containing a fresh GPU view and its initial prefetch range. Original and season-mapped scenery and both flat/stretched terrain choices are included before shader Z/roof/fade culling. Missing chunks, required first-sight waits, partial or retained looks prevent admission. Indexed animation pages remain separate. This can delay retry compared with exact GPU demand; it does not allocate a GPU world to probe fitting demand.
- Retry requires **120 consecutive complete fitting frames with 20% layer headroom**, plus **5/10/20/40/60 second** backoff after repeated failures. A complete GPU run lasting 30 seconds resets strikes on a later fallback. Facet/season/geometry or capacity changes reset the consecutive-frame counter. Startup creation failure or a failed/expired candidate stays effectively Compatibility and backs off; no partial GPU candidate becomes presentable. The saved renderer preference remains unchanged.
- Retry uses the same admission boundary and temporary target transaction as phase 1. The candidate must have complete current art/animation look, chunks and lights and no per-frame capacity drops. Its 1500 ms deadline never authorizes an incomplete commit. A failed retry within an existing fallback episode does not repeat the notice. Developer `world:gpu` requests this lifecycle while the safety latch is active.

## Release-safe Legacy transition

The existing developer `RendererStartup.TrySwitch` is not a production transition: it just changes `Settings.GlobalSettings.WorldRenderer`. Release requires a host-owned pending transition and a permanent safety path, **not** removing `#if CUO_DEVTOOLS` around command parsers, checkers or arbitrary switching.

At a main-thread boundary before the next prepare/draw, with no active capture, FNA batch or SDL pass:

1. Latch reason and stop requesting new GPU work. Finish/cancel the previous command buffer through normal submission rules. Keep the FNA GraphicsDevice, SDL_GPU device/window and shared UI/pack resources alive. Legacy's batcher already works on that device; this does not change graphics backend to D3D11/OpenGL.
2. Detach the host's GPU-world reference so `GetGpuWorld` cannot lazily recreate it during cleanup. Drain the outstanding GPU work and stop/join owned page/chunk workers before releasing mapped staging memory. Reuse the one-shot `WorldRenderer.Dispose` / `Teardown` path; audit shared-worker ownership and any completion callbacks. Reset copy/upload reuse caches only on their owning renderer. Dispose only world-owned resources, not FNA's device or shared pack tables. A drain failure follows `GpuDeviceLost` policy.
3. Set effective session mode to Legacy while preserving saved `WorldRendererSetting` and command-line preference. Maintain preferred/effective/reason separately; refresh `RendererStartup.Summary`, title and Options status. Prevent facet setup/getters from treating the intentional detach as a world-setup failure or reopening the GPU world.
4. Invalidate renderer-derived state before a **fresh full Legacy prepare**: GPU walk/skip/full-mask and static season-remap caches, scene GPU-world references, item extraction cache (`GameSceneGpuItemCache`), dynamic capture/residency and retained-look state, `AnimFrameCount.GpuWorld`, renderer-dependent ECS sprite/extraction caches, render lists, chunk mesh/atlas epoch validity, pick tables, frame lights and light-bake/composite validity, and settle target/pass state. Audit actual ownership and reset APIs during implementation. Preserve authoritative ECS records and gameplay animation clocks; recompute projection/FrameInfo/flip/visibility through normal prepare. Do not invent Class A world-state writes.
5. Legacy reloads art/animations through pack-backed caches and existing LRUs; it may be cold after long GPU use. Avoid keeping a second warm world solely for fallback. After GPU teardown, allocate a **temporary candidate world/light pair** matching `RenderTargets` geometry/formats and render full Legacy frames there. Instrument actual required art/texmap/animation/light lookups during that frame with a per-frame incomplete flag: an existing pack asset not yet decoded/uploaded or using a retained substitute marks incomplete; an intentionally absent/no-draw pack entry does not. Global pending-decode counts include speculative work and are not the readiness criterion. Candidate output is complete only after full list fill, required lookups, world draws and matching lights finish, with no renderer-capacity drops. Commit candidate world/lights together only then; keep showing the last complete targets meanwhile. Retry from normal current-frame gameplay state, without running an extra gameplay update. At **1500 ms** of incomplete Legacy warmup, stop showing the stale world and show a localized **“Loading Compatibility rendering…”** surface in the world region with live UI/input/network; continue one bounded candidate attempt per scheduled frame, while the candidate is incomplete. Automatic GPU retry is considered only after a complete Compatibility frame and the phase-2 hysteresis/backoff conditions. An actual pack/decode failure uses the existing asset-error reporting path and never commits a partial world. Failed candidate allocation goes directly to that loading state, releases the preserved targets to reclaim memory, and attempts candidate allocation once more; a second failure reports an explicit renderer resource error rather than repeatedly allocating. Release the spare targets after first complete Legacy commit and safe resource retirement. Resize discards stale-size candidates/preserved targets and uses the loading surface until a complete matching frame exists.
6. Display one nonmodal localized notice per fallback episode after the UI is ready: **“Switched to Compatibility rendering because this view exceeded the GPU art cache allowance.”** Use accurate alternatives for allocation failure or recovery timeout. Journal/log include reason, tier, demand, layers, format and requested/live bytes; no repeated per-frame notices. Keep the active renderer/reason visible in Graphics options. No modal approval or persistent preference change.

This is a new supported runtime behavior requiring tests of both renderer states, long idle/cold Legacy caches and nodev release. Runtime art safety must compile without `CUO_DEVTOOLS`; developer fault injection and diagnostics stay guarded.

## Rollout, checker and tests

Stage a JSON `gpu_art_starvation` switch, default off during development, with on = the whole demand/growth/hold/fallback policy. Do not ship the owner contract default-off: enable it in both build variants after gates/review; later remove the temporary switch under the repository lifecycle. Off remains the historical behavior solely for paired reference tests.

Add `CUO_GPU_ART_STARVATION_CHECK=1`, guarded by `CUO_DEVTOOLS`, comparing the new recorder against an independent walk of the actual chunk page membership and submitted dynamic instances, under either switch state. Do not compare two counters fed by the same `Touch` calls. Compare distinct demand, protected-layer mapping/inverse mapping, valid layer bounds, and the pure allowance decision; log mismatches with frame/page/count/bytes plus periodic switch-state totals. A probe is read-only: never draw both renderers or advance world state twice in production. Unit tests cover both switch states. If cache invalidation introduces a new ECS read/update path, give that path its own default-off switch and old-path shadow comparison as CLAUDE.md requires; the safety policy itself should use existing authoritative extraction paths.

Planned deterministic gates (new focused tests alongside existing growth/residency/view-reuse tests):

- Distinct resident/missing page accounting; repeated touches; prefetch exclusion; timestamp reset; cached chunk reuse; dynamic fast path on/off; season/effect pages; separate animation namespace; whole-chunk offscreen pages.
- Demand seven with capacity six and no jobs completed already requests growth; exact-capacity demand does not fall back. Old residents and upload/prefetch batches alone cannot fabricate hard shortage. Upload budget one and staging slot one recover without false shortage.
- Exact byte floors for native16, expanded RGBA8, BC formats and mip chains; small/zero grants; integer overflow; layer limits; target clamping; minimal target when geometric growth exceeds peak budget; outstanding retired allocation admission.
- GPU copy preserves resident page bytes for every mip and all logical/physical mappings; no rebake/`ChangeEpoch` change. Test injected allocation failure leaves old state usable and produces one fallback request. CPU-only tests do not prove GPU pixel copying: real readback is mandatory.
- Deadline and frame transaction: capacity-starved target never becomes presentable on settle expiry; loading within capacity is not a ceiling failure; growth recovery timeout has a distinct reason; no valid previous target uses loading UI; no repeated notice, retry, or resize allocation loop.
- Runtime GPU-to-Legacy from both Auto and forced Gpu, cold Legacy art/anim LRUs, facet/season/teleport/resize/minimize, item/equipment/effect changes and picking. No stale GPU skip/cache references, duplicate ECS updates or freed handles; gameplay animation progress survives transition. Device failure remains fatal through the existing path. Saved preferences survive fallback/restart.
- Candidate Legacy readiness: speculative pending work does not block commit, required asynchronous misses do; intentional no-draw entries do not falsely hang. At deadline show loading UI and keep bounded Legacy attempts; candidate allocation fails twice without an allocation loop or partial-frame commit. Verify spare target retirement and actual format/MSAA byte accounting.
- Port/integrate the four recovery fixtures from the stress follow-up, then keep over-capacity-to-fitting demand recovery tests for switch-off/reference and switch-on growth. Phase 1 keeps fitting demand in Legacy; phase 2 returns to GPU only through the sustained-margin/backoff and complete-candidate gates.

Build both variants and run relevant renderer/startup/ECS cache tests, then required full suites using `agentnice.py`, `DOTNET_GCHeapHardLimit=0x200000000`, one build/test process at a time:

```text
dotnet build src/ClassicUO.Client/ClassicUO.Client.csproj -c Release
dotnet build src/ClassicUO.Client/ClassicUO.Client.csproj -c Release -p:CuoDevTools=false
dotnet test tests/ClassicUO.UnitTests -c Release
dotnet test tests/Uo.Converter.Tests -c Release
```

Client correctness jobs use the existing art-stress scripts/driver from the state repository, pinned binaries with build-info, runtime CURRENT pack, account/scene/BenchFx ownership, idempotent preflight, hard per-client timeouts and confirmed separate Legacy recovery. No OS cursor manipulation. Submit through rf-agent and stop; coordinator retrieves results. Do not touch another job's hold or recovery state.

| Arm | Expected result |
| --- | --- |
| Start 6, allowance admits demand and overlap | Grow before presenting missing art; complete scenery/effect regions match pack/reference; required table entries valid after recovery. |
| Fixed ceiling 6, or allowance below required bytes | One release-safe Legacy transition, complete world; no capacity-induced black geometry. |
| Start 6, allocation failure injected / peak grant denied | Same fallback guarantee, correct failure reason; old resources retired safely. |
| Start 12 and default24 controls | Compare with bench-001430/001337 evidence; no unnecessary fallback when conservative required set fits. |
| Fitting view -> over capacity -> fitting view | Growth arm recovers without rebake; fallback arm remains correct Legacy until sustained fitting demand admits a complete GPU retry, without thrash or repeated notices for failed candidates. |
| Expanded format, wide zoom and all quality tiers | Byte ceilings honored, safety independent of tier. |
| Nodev release smoke | Fallback works with no developer command/checker code compiled. |
| 3-4 concurrent clients with separate profiles/accounts | Per-instance ceilings and notices, no shared-file races; aggregate retained and replacement peaks reported. |

Adapt harness validation: `submitted=True`, settled timeout or an effect CPU table dump is insufficient. Record effective renderer, capacity outcome, demand, old/new layers, live/retiring bytes, growth costs and transition timestamps. Growth arm requires GPU crops/readback; fallback arm requires a final Legacy world screenshot and pixel/region comparison, not a GPU fxdump that no longer exists. Check every frame around the transition for incomplete world presentation, not just a final shot. Retain whole-frame/contact-sheet review for scenery and effects.

Performance: paired base/new builds from the same tip, interleaved repeated runs, NativeAOT or tiered compilation disabled, checkers off and gameplay updates on. Measure Low/Medium/High in bank, zoom/walk and dense/effect scenes: CPU prepare/draw p50/p95, GPU copy/drain times, growth/transition maximum, alloc/frame, resident/staging/retiring/Legacy bytes. Distinguish one-time recovery stalls from steady-state costs. Timing submissions require current coordinator quiet-machine authorization; the 11-26 owner note says quiet, but do not submit from this implementation task. No performance improvement claim before measurement.

## Accepted costs and exclusions

- One stamp and one required-ID array: approximately **12 bytes per logical page** using a 64-bit epoch and 32-bit ID (~0.75 MiB at 65,536 pages), plus counters. O(touches) marking and O(distinct required pages) readiness checks; no steady-state managed allocation intended. This estimate excludes existing arrays.
- Proposed native16 retained growth: Medium up to ~64 MiB and High up to ~256 MiB beyond today's 24-layer array, per client, subject to the tier ledger and user grant. Low keeps the current approximate art ceiling. Expanded-format baseline may have fewer initial layers than today.
- Copy replacement can hold an extra old array, bounded by the explicit 256 MiB reserve/admission; resident mip copy traffic is up to the old resident array size. Resource creation, command recording, GPU bandwidth, fence wait and teardown can stall. Existing `GrowthStats` measures main-thread create/record only, not GPU copy completion. Latency remains unmeasured; first recovery deadline proposal 1500 ms.
- Fallback adds a cold Legacy prepare/decode period and may lower FPS/change renderer-specific visual results. World resource release precedes Legacy warmup to limit overlap; the preserved world/light targets and shared UI remain. Report Legacy atlas growth separately; this design does not guarantee total process memory decreases.
- Temporary Legacy candidate targets cost `2 * width * height * (color bytes + depth/stencil bytes)` at sample count one, matching `RenderTargets.EnsureSize`'s actual backbuffer/depth formats. With RGBA8 plus 32-bit depth/stencil this is **~31.6 MiB at 1080p, ~126.6 MiB at 4K** per transitioning client, excluding driver alignment/MSAA resolve costs. Charge this recovery reservation separately from art-array bytes; it is released after commit. At other formats/sample counts calculate actual cost before allocation. This additional recovery cost was accepted by the owner, subject to multi-instance measurements.
- Implementation costs additionally include a recorded FNA overlay (initially about 0.39 MiB managed storage), roughly 0.17 MiB of chunk overflow bookkeeping, overflow membership arrays only for unusually diverse chunks, and an extra demand recorder while Compatibility surveys for retry. The conservative CPU survey walks the fresh-view block range and Legacy meshes while in fallback; its latency/allocations remain an integration measurement need.

Perf opportunity (separate follow-up): tighten `ChunkStore.TouchVisiblePages`' conservative whole-chunk page set only if evidence shows avoidable growth/fallback; the stress estimate is about ten protected vs nine on-screen pages. Exact per-sprite culling could cost more CPU than it saves; do not fold it into this fix.

## Owner decisions and remaining evidence

On 2026-11-26 the owner approved provisional per-tier ceilings, Auto and forced-Gpu fallback, 1500 ms recovery, localized notices/loading and temporary candidate targets. Core phase 1 must be committed before phase 2 retry; both remain on this branch. No physical art shrink is implemented.

Implementation plan: `plans/art-starvation-implementation.md`. Code uses `ArtAllowance` as the sole source of provisional byte constants. Native candidate allocation is validated for color/depth/MSAA and uses a narrow FNA logging scope to return known allocation errors without unwinding through a native callback; other errors retain FNA/device-loss policy. Owned workers are joined before mapped staging release, partial construction rolls back, and signalled copy fences are serviced through SDL before old-array charges are reclaimed.

No client jobs were submitted. Consolidated batch needs are appended under **art starvation** in the sibling state repository's `measure/batch-1126/README.md`: 6/12/24-layer growth/fallback/retry arms; four clients; normal-scene demand peaks; real mip-copy readback; cold caches, resize/minimize, facets/seasons and picking; native allocation failures including NativeAOT; frame-by-frame completeness and allocation/GC measurements. CPU-only tests and successful builds do not prove GPU pixels or practical starvation frequency.

Open owner questions: retain or change the provisional ceilings after multi-instance measurements, and tune retry margin/frame/backoff values from those results. The general dynamic memory-grant provider, total-client budget UI and physical shrink remain follow-ups.
