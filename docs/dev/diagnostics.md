# Diagnostics and checkers

## Metadata migration controls

All four settings default false: `render_metadata` (shared visual facts), `render_group_metadata` (explicit source-bound membership), `render_animation_phase` (High-policy Custom opt-in), and `gpu_shadow_source_parity` (independent source-sampling migration). Applying a preset clears phase and never enables the other switches. Group rendering consumers require the master switch plus an enabled, admitted, source-valid resident binding. An unavailable family retains its compatibility path; a checker does not grant admission.

The following temporary controls are read only in `CUO_DEVTOOLS` builds. Their implementation files live under `ClassicUO.Client/Diagnostics/Rendering/`; Conditional hooks and their argument evaluation disappear with `CuoDevTools=false`.

| Environment control (`=1`) | File | Independent comparison |
|---|---|---|
| `CUO_RENDER_METADATA_CHECK` | `RenderMetadataCheck.cs` | Mount body/seat, canonical mounted state, draw/pick eligibility |
| `CUO_STATIC_METADATA_CHECK` | `RenderStaticMetadataCheck.cs` | Static class, season and emitter compatibility |
| `CUO_RENDER_POSE_CHECK` | `RenderPoseCheck.cs` | Anchors, mirrors, strips, source coverage and seated geometry |
| `CUO_RENDER_CORPSE_CHECK` | `RenderCorpseCheck.cs` | Corpse transforms and complete source slices |
| `CUO_RENDER_CLIP_CHECK` | `RenderClipCheck.cs` | Clip overlays, projected face intervals and axes |
| `CUO_RENDER_GROUP_CHECK` | `RenderGroupIndexCheck.cs` | Explicit directory membership, roles and sockets |
| `CUO_RENDER_PLACEMENT_CHECK` | `RenderPlacementPatchCheck.cs` | Placement fields and block revocation |
| `CUO_RENDER_GROUP_ORDER_CHECK` | `RenderGroupOrderCheck.cs` | Neutral enclosure relations and membership |
| `CUO_RENDER_EFFECT_ANCHOR_CHECK` | `RenderEffectAnchorCheck.cs` | Effect origin/pivot/contact and seated landmarks |
| `CUO_RENDER_ROOF_CHECK` | `RenderRoofMetadataCheck.cs` | Roof/CoT inputs and independently retained creation capability |
| `CUO_RENDER_ANIMATION_PHASE_CHECK` | `RenderAnimationPhaseCheck.cs` | Exact fallback offset and authored phase wrapping |
| `CUO_RENDER_SHADOW_FACTS_CHECK` | `RenderShadowFactsCheck.cs` | Caster eligibility and unprojected silhouette placement |
| `CUO_RENDER_ITEM_VARIANT_CHECK` | `RenderItemVariantCheck.cs` | Amount selection, duplicate translation and item field appearance |
| `CUO_RENDER_CAPABILITY_CHECK` | `RenderCapabilityCheck.cs` | Visual body/ghost/weapon selection and direction overflow |
| `CUO_GPU_SHADOW_SOURCE_CHECK` | `GpuShadowSourceCheck.cs` | Independent shadow source packing/sampling migration |

Retire each comparison with its associated fallback after default-on proving and visual/cost acceptance. Authored corrections can intentionally differ from legacy classification; inspect row identity and expected geometry rather than treating every diagnostic difference as corrupt content. Logs are bounded and summaries report switches/counts. A quiet checker, numeric neutral output or warmed `AllocationAssert` pass does not establish native pixels, live alloc/frame/GC, replay reset or timing acceptance. Live enclosure submission, seated slice profiles, physical corpse polygons and explicit live-multi attachment remain limited as described in the family docs.

## Roof and CoT

`CUO_RENDER_ROOF_CHECK=1` enables the temporary roof/CoT metadata checker in
`Diagnostics/Rendering/RenderRoofMetadataCheck.cs`, under the default-off
`render_metadata` switch. Conditional one-line hooks check the effective roof
role and CoT interval with bounded keyed mismatch logs and periodic switch/count
summaries. The checker independently overlays admitted original, drawn and guarded
placement rows; it does not copy the observed classification or queue admission.
The CoT opacity oracle uses those independent roof and authored CoT inputs;
canonical-only CoT histories retain their frozen creation-time fallback. For authored
CoT, creation hooks independently snapshot the Static/Multi creation-tile capability,
including Static reuse; reset clears the snapshot before a new creation.
Ordinary season changes retain it; only an admitted authored
seasonal replacement selects current-tile capability. The snapshot and hooks are
developer-only. The oracle keeps its camera, prequeue, ring-removal, raster,
readiness and pass controls. The checker
and reference adapter compile only under `CUO_DEVTOOLS`; retire them with the
roof/CoT fallback after separate visual acceptance.

Roof roles select semantic participation: `roofComponent` joins roof search and
roof hiding, `cutoffCover` participates in the player-tile cutoff, and `none`
selects neither. Missing or cleared roles preserve canonical drawn tiledata,
including the exact roof-seed exclusion mask. An admitted `roofComponent` role
precedes that semantic mask; player-Z and drawable-art gates still apply.
The player +14/+16 boundaries, recursive height tolerance, tracked missing chunks,
fade state and circle modes remain engine rules. Roof-role group membership for
static placements uses explicit T09 instance identity with both `render_metadata`
and `render_group_metadata` on; other group roles do not change roof connectivity. No adjacency-based group is invented.

An authored CoT interval is relative to object Z: its upper endpoint is exclusive
for the player-Z-plus-5 test, and the existing transparency capability still
controls admission below the lower endpoint. Physical tile height stays unchanged.
Sparse roof/CoT exceptions use the existing GPU view replacement route when the
baked Z/height layout cannot represent their independent intent; graphic roof
roles also feed the derived baked roof bit. No shader curve or raster policy is
changed. Authored placement rows use the map's guarded source occurrence binding
and fall back on source revocation. No stock correction or reference image is
shipped by this consumer; replay/device captures and performance acceptance remain
separate gates.

`CUO_RENDER_GROUP_ORDER_CHECK=1` checks T10 enclosure membership and region
relations against an independent scalar reference, with bounded identity/switch
mismatch logs and periodic totals. It lives wholly under `CUO_DEVTOOLS` in
`Diagnostics/Rendering/RenderGroupOrderCheck.cs`; the one-line Conditional hook
and its argument evaluation are removed from shipping builds. It accompanies
the default-off `render_metadata` / `render_group_metadata` consumers. Retire
it with the compatibility group paths after default-on acceptance. Enclosure hooks
currently cover neutral preparation; per-frame enclosure comparison awaits the
replay T3/T4 submission adapter. The CoT
foliage reference retains independent prequeue admission and opacity histories;
it does not adopt production stamps. See [render-enclosures.md](render-enclosures.md).

`CUO_RENDER_ANIMATION_PHASE_CHECK=1` enables the temporary checker in
`ClassicUO.Client/Diagnostics/Rendering/RenderAnimationPhaseCheck.cs` for the
shared T13a selector. It checks exact compatibility offsets and independently
wraps authored frame rotations, with bounded identity/graphic/switch mismatch
logs and periodic totals. The selector consumes the existing canonical ordinal;
replay clock/reset validation awaits T3/T4. A quiet checker does not establish device
parity. Retire it with the phase compatibility path after visual/budget acceptance.
It compiles only under `CUO_DEVTOOLS`; the one-line Conditional hook and its
argument evaluation disappear in shipping builds. See [animation-phase.md](animation-phase.md).

Checkers stay in the client source tree, close to the subsystem they observe. Test scenes, jobs, golden results and analysis can live in the private platform-tests repository; shipping code must not depend on that repository.

`CUO_RENDER_CORPSE_CHECK=1` checks corpse ground transforms and complete source slice lists under the default-off
`render_metadata` switch. The temporary checker lives in `Diagnostics/Rendering/RenderCorpseCheck.cs`; its independent
reference arithmetic checks fallback strips as well as authored rectangles, mirrors, frame ordinals and depths. It logs
bounded discrepancies with the corpse serial/key and periodic switch/check/mismatch totals. Retire it with the fallback
corpse strip path after acceptance. It is absent from the `CuoDevTools=false` build. Numeric draw/pick/preparation checks
do not substitute for device captures. Corpse physical footprint polygons currently refuse the whole pose family with a
startup diagnostic until a physical occlusion consumer exists; rectangular slice coverage is a separate supported fact.

`CUO_RENDER_EFFECT_ANCHOR_CHECK=1` checks the default-off `render_metadata` effect origin, rotation pivot,
contact alignment and seated landmark consumer. The temporary checker is contained in
`Diagnostics/Rendering/RenderEffectAnchorCheck.cs`; it uses independent scalar reference arithmetic,
bounded keyed mismatch logs and periodic switch/check/mismatch totals. Explicit effect points are pixel centers;
rotation converts them to the quad-edge coordinate system. The OFF/absent path retains signed legacy art offsets.
Held-light requests carry an authored-point flag through both renderer caches so the scene skips its old facing
correction. Launch/contact snapshots follow the actual presented look, including a held pose or a suppressed first
sight, and do not alter canonical flight timing, target identity or gameplay state. Retire this checker with these
fallback consumers after acceptance. It is absent from `CuoDevTools=false` builds.

Selected chair graphics stay with each visual cache, including held looks, so chair-only metadata also works without
a pose table. Seated anchors use the drawn direction while physical facing remains unchanged.

The seated consumer supports three vertical (X=0), increasing waist/knees/feet breakpoints within every bound frame.
Unsupported profiles refuse the whole pose family at startup. Seated slice profiles and physical corpse polygons
retain their existing admission refusals. Numeric geometry and checker results do not substitute for device captures.

## Logical order invariant

`CUO_ORDER_CHECK=1` samples submitted geometry in the scalar depth model through
`Diagnostics/Order/OrderLogical*`. The older effect/mobile checker and aliases
remain enabled. The sampler compares overlapping part rectangles only. Map
statics and house/boat pieces retain component identities (including their
admitted authored group or house provenance); adjacent repeated graphics are
independent. A sliced wide component remains one unit. Item stacks share X/Y/Z,
so a floor item and a table item cannot become one cross-height unit.

`MobileStrips` counts external mobile relations. `ItemStacks` also checks CPU/GPU
parity between overlapping parts within a stack. `EquipmentLayers` reports the
intra-mobile pass, comparing body/mount/worn parts against each other; body-only
single-part mobiles contribute no equipment comparisons. These counters describe
observed submitted parts, not equipment asset or opaque-pixel completeness.

`[order-logical-summary]` reports raw splits, named allowances, complete and
incomplete external pairs, plus `intra_pairs`, `intra_parity` and
`intra_incomplete`. `window_complete_pairs` and `window_intra_complete` are the
usable coverage evidence for a stable settings window. Completeness gates claims
of a clean pair. Unexpected-split and parity counters, including window deltas,
retain failures witnessed by valid comparable parts even when another part is
missing or the unit is truncated. Intra-unit pairs check relative parity, never
demand a uniform order within one unit. The
`parity_scope=tie-only` label on **Legacy** summaries means GPU primaries were
synthesized from the observed CPU depth: these are tie/rank checks. Only **GPU**
`parity_scope=cross-renderer` compares independently reconstructed CPU depths to
actual submitted GPU keys/explicit primary and order.

Totals span switch changes; use fresh processes and refuse settings attribution
when `window_mixed_switches=true`. `mobile_wall_order` requires the actual
cap/raise recipe for the exact partner graphic/position. `mobile_strip_order`
requires retained compatibility near-strip evidence, standard strip depths and a
mobile one diagonal ahead. Settings alone never waive a split. Details preserve
logical/source identities, witness depths/keys, switches and equipment identities.

`[order-logical-budget]` separates aborted/unsubmitted frames
(`window_incomplete_frames`) from submitted samples with partial coverage
(`window_partial_samples`). Missing observations do not invalidate unrelated
complete pairs. Missing submission/tie data and rejected parts mark their own
pairs incomplete. Missing counts are reported by cause for the last sample and
per-renderer window: reference/rank/recipe budgets, preview, unsupported fallback,
capture ownership, CPU recipe/reference, effect reference, scaled geometry, mesh budget/source/duplicate,
unavailable/unvisited chunk, submission/tie lookup, object/part capacity and
membership/unbound multi. These describe omitted coverage; a complete observed
pair does not certify an unobserved object or the whole scene.

Sampling runs at most every 200 ms, with 256 nodes/4096 parts, 32768 pair visits
(shared by external and intra-unit passes), 65536 part visits, 4096 membership
and reference visits, 8192 visits per mesh pass and 65536 explicit tie lookups.
Dynamic capture order is retained and the starting chunk rotates. One detail per
sample (64/process) and six summary lines every two seconds bound log formatting.
Cold enabled storage is lazy. One-line production hooks guard argument evaluation
with the read-once static enabled flag. Conditional entry points inline that same
flag test and put enabled work in non-inlined cold bodies. Disabled hooks allocate
nothing; nodev removes the hooks and argument evaluation. Legacy observation uses
one-line Conditional enter/exit hooks; `Begin`/`Abort` restores a capture after an
interrupted draw.

GEO and land-surface clipping remain unsupported scalar models. Ambiguous
alpha/CoT/effect ties, GPU corpse recipes, FNA fallback, lightning and placement
previews report missing/incomplete coverage. Rectangles include transparent pixels
and do not establish native pixels. Correctness work requires positive complete
pair counts for witnessed subjects, zero unexpected/parity on those pairs, and a
separate disposition of each omitted cause. The private O1 checker extension
report records verification, limitations and the coordinator's live scenario recipe.

## Containment

`CUO_RENDER_PLACEMENT_CHECK=1` checks the default-off `render_metadata` placement lookup against a
linear authored-directory reference and the shared block validity predicate. The temporary checker
lives in `Diagnostics/Rendering/RenderPlacementPatchCheck.cs`, entirely under `CUO_DEVTOOLS`, with a
one-line Conditional hook, bounded keyed mismatch logging and periodic switch/check/mismatch totals.
Retire it with the placement fallback after default-on acceptance. It checks lookup and revocation;
it does not establish renderer/device parity or permit gameplay metadata consumers.

- Put new checkers in `src/<project>/Diagnostics/<Subsystem>/` (or the equivalent in an established project layout). Use one checker per file, around 300 lines or less. Split a large checker by responsibility rather than making the production hot path host its implementation.
- Put the whole file inside `#if CUO_DEVTOOLS`, including imports, namespace, types, state and environment reads. A release configuration alone does not turn tooling off: the shipping variant is `-p:CuoDevTools=false`.
- Each file starts with a short header: what it checks, its settings switch/environment control, and its lifetime.
- A hot-path hook is **one line**, calling a static `void` method marked `[Conditional("CUO_DEVTOOLS")]`. Keep comparisons, shadow state, counters, logging and summary scheduling inside the checker. Do not pass a delegate to hide a block of inline checking logic.
- Conditional calls disappear along with argument evaluation when the caller is compiled without `CUO_DEVTOOLS`. Runtime `if (Checker.On)` alone does not provide that guarantee. Since the checker type itself is absent from a nodev build, surround its one-line hook with `#if CUO_DEVTOOLS` as well. C# must resolve the method before applying Conditional call omission.
- Read controls once where appropriate, and keep checking off by default. Avoid allocations on the unchecked per-frame path. Bound expensive reference passes and failure logging; include object identity, both answers and the switch state in discrepancies, plus a periodic mismatch summary.

There are two lifetimes:

**TEMPORARY** switch checkers compare a new implementation with an old path or shadow structure. Keep them through the switch's default-on proving period, then delete the checker with the old path and switch. Unknown settings keys are skipped when loading old settings files.

**LONG-LIVED** invariant checkers verify properties of the retained platform, independent of a retired implementation. Keep these as platform tests. A temporary comparison does not become long-lived merely because it has existed for a long time.

## Worked example

A checker in `src/ClassicUO.Client/Diagnostics/Ecs/ExampleCountCheck.cs` could look like this (illustrative names):

```csharp
#if CUO_DEVTOOLS
// Checks new vs old visible counts; switch: example_count, CUO_EXAMPLE_COUNT_CHECK=1.
// Lifetime: TEMPORARY; delete with the old count path and example_count switch.
using System;
using System.Diagnostics;
using ClassicUO.DevTools;

namespace ClassicUO.Game.Diagnostics.Ecs;

internal static class ExampleCountCheck
{
    private static readonly bool On =
        Environment.GetEnvironmentVariable("CUO_EXAMPLE_COUNT_CHECK") == "1";

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(World world, int actual)
    {
        if (!On) return;
        int expected = CountUsingOldPath(world);
        if (actual != expected)
            Diag.Report("example-count", $"actual={actual}, expected={expected}");
        // Keep mismatch counters and bounded periodic summaries here too.
    }
}
#endif
```

`CountUsingOldPath` stands for the subsystem's reference implementation, owned by this temporary checker or the old production path. The production hook is only:

```csharp
#if CUO_DEVTOOLS
ExampleCountCheck.Observe(world, count);
#endif
```

The shared `ClassicUO.DevTools.Diag.Report` helper provides the common warning prefix and is itself wholly developer-only. Each checker still owns its control, comparison and summary; the helper is not a registry or delegate dispatcher. Do expensive argument construction inside the checker's enabled branch.

## Adding and retiring a checker

1. Decide the lifetime and name its deletion condition or retained invariant in the header. For a new ECS path, add its default-off settings switch and tests covering both states.
2. Add the contained checker file and a single Conditional entry point. Add one-line hooks at the necessary observation points, preserving production order and side effects. Keep supporting diagnostic types and environment reads contained too.
3. Exercise the check with known matching and deliberately mismatching inputs. Check summaries, switch state and bounded logging. Build both variants and run the normal unit suite, including the release guard.
4. For retirement, remove the old path, its temporary checker, hooks, shadow state, environment control, switch and obsolete tests together. Search by both control and type name. Keep tests of retained behavior. Update any external scenes/jobs that used the removed control in their own repository.
5. To retain a long-lived invariant, remove dependence on the old path rather than preserving it solely for checking. Keep its file, header and platform-test coverage current.

## Recorded frames

`CUO_GFX_RECORD=<file>` writes the `GfxDevice` calls and uploads of some frames to a file: `CUO_GFX_RECORD_FRAMES=<skip>+<count>`, by default `600+60`; a count alone skips 600. Other text is logged and nothing is recorded. One line in the log says when a recording is complete. `GfxPlayer` makes the same calls on any backend, as often as wanted. It is a speed or picture test for another backend or machine, without the client, a server or a pack. Both are in `src/ClassicUO.Graphics/Diagnostics/` and exist only with `CUO_DEVTOOLS`. Lifetime: long-lived.

- The interface cannot read textures and buffers back, so the recorder keeps a copy of each from the start: as much memory again as they take.
- The file is a gzip stream: `GFXR`, a version; then the textures, targets and buffers that existed, with their contents; then the calls, each an operation byte (`GfxOp`) and its arguments; then the end: the number of frames, the size of the back buffer and `GFXR` again. A resource is a number. `GfxPlayer` refuses a file without the end (the client closed before the last frame).
- The size of the back buffer is the one at the end of the first recorded frame. If it changes later, recording stops with a line in the log and the file holds the frames before.
- Not in the file: read-backs, depth and stencil that a target keeps from before the first frame, the contents of targets of floats or with several samples, and what draws without `GfxDevice`: the GPU world renderer.
- The file holds the art of the recorded scene. Do not publish it.

## Device thread check

With `CuoDevTools`, every `GfxDevice` function that reaches the driver throws when it is called from another thread than the one that made the device, and names the call. So do `Dispose` of a texture or buffer and the calls of the hosts (`GfxHost.CheckThread`), with every backend. Known and open: with `SDL_WINDOWS_RAW_KEYBOARD=1` (off by default) SDL can send a key release from its own input thread, and what the client does for it at once, such as a screenshot, then throws here. It has no switch. It is in `src/ClassicUO.Graphics/Diagnostics/GfxThreadCheck.cs`, behind the Conditional `GfxDevice.CheckThread`. Lifetime: long-lived.

## Unreadable regions and missing layers

- A map region the GPU renderer cannot read, or reads short, is tried three times, a second apart. Then it stays failed until the facet changes, with one error line (`Region <path> failed after 3 attempts`). Its chunks are empty and count as settled; its neighbours use the height fallback.
- The transition timeline has a column `light_layer`. With 0 the light generation and size are 0 and there is no light picture; a held capture refers to one with the same value.
- `[light-frames]` prints `light layer none` for a frame without one and starts its comparison anew afterwards. A screenshot without a light layer removes the older `_lights.png` of its name.
- The geometry line prints `overlay none` and no projection when the GPU world had no overlay pass, and gives the GPU camera's viewport.

## Release guard

The normal `ClassicUO.UnitTests` build prepares a separate **Release, CuoDevTools=false** client and stages its managed assembly and first-party dependencies under the test output's `release-guard/` directory. The nested restore and build run in separate processes, so restore-generated imports are evaluated freshly and outer solution configuration mappings cannot leak into the Release graph. A guard-only props import preserves project defaults and isolates every project's intermediate/output paths, including FNA, SDL3-CS and FileEmbed. Staging copies the current client TargetPath and resolved ReferenceCopyLocalPaths after clearing the destination; it never globs a bin directory. The test inspects ECMA-335 metadata with `PEReader`, without executing the client or resolving native graphics libraries. Mono.Cecil independently inspects IL calls and resolves their target methods (including cross-assembly and generic targets); any call to a method with `[Conditional("CUO_DEVTOOLS")]` fails, even during ratchet regeneration.

The guard stays enabled on every normal test build. MSBuild conservatively tracks every file under `src/`, `build/` and `external/`, including shared imports, SDL3-CS sources and embedded resources, excluding generated `bin`/`obj` (and `bin_core`/`obj_core`) trees and Git metadata. Root build/configuration files and the test project's evaluated imports are tracked too. An input membership manifest catches additions, deletions and renames within that set. A separate SDK manifest records version and base-path rows from `dotnet --info` (excluding changing environment fields), from the repository root used by the nested commands; a changed identity invalidates preparation even when `global.json` is unchanged. These conservative inputs do not claim to discover arbitrary imports outside the tracked trees. Invalidating preparation does not force recompilation: a nested build whose compiler inputs did not change (for example an edited FileEmbed resource such as `fonts/regular_font.xnb`, or a new SDK with unchanged reference paths) may stage the existing DLL. This is accepted, because what the guard scans (diagnostics types, `CUO_*_CHECK` literals, Conditional call sites) comes only from C# sources and defines, which the compiler does track. A completion stamp is written only after restore, build and staging succeed. Unchanged builds run the lightweight SDK query but skip nested restore and build. A changed input runs the isolated incremental build, so unchanged dependencies keep their compiled outputs. Staging records its explicit DLL list, and a missing staged file or output manifest forces preparation again. Each test configuration and developer-tools variant has its own guard state. There is no guard opt-out property.

It recognizes diagnostics/checker namespace and type-name patterns (including nested and generic types), plus known tooling and telemetry support types. New checker namespaces should contain `Diagnostics` and checker names should end in `Check` or `Checker`; add nonstandard tooling names to the guard predicate. It records those type definitions and `CUO_*_CHECK` literals, including strings in static initializers or unreachable methods. This is a user-string literal heuristic, not environment-read analysis. Full literals passed through helpers and used constants are caught; runtime-composed names can escape. Matching help/log strings can register even when no environment read exists. A set cannot detect extra uses of an already accepted control or extra work inside an accepted type; the separate Conditional-call check remains mandatory. It scans the client plus `ClassicUO.*` and `Uo.*` dependencies, because checker state also exists outside the client project. Ordinary production environment controls and gameplay UI types are not automatically diagnostics.

A missing staged assembly fails the test; it never silently skips. `dotnet test --no-build` uses the artifacts from the preceding build, so run a normal build/test after source changes. Synthetic assembly tests prove rejection of diagnostic names, diagnostic namespaces and environment reads, and acceptance of ordinary production code. A hook test verifies that Conditional calls remove side-effecting argument evaluation.

Run:

```text
dotnet build src/ClassicUO.Client/ClassicUO.Client.csproj -c Release
dotnet build src/ClassicUO.Client/ClassicUO.Client.csproj -c Release -p:CuoDevTools=false
dotnet test tests/ClassicUO.UnitTests -c Release
dotnet test tests/Uo.Converter.Tests -c Release
```

Existing release debt is ratcheted in `tests/ClassicUO.UnitTests/Diagnostics/ReleaseDiagnosticsAllowlist.txt`. Each sorted row is exactly `<assembly file>|type|<full metadata name>` (nested `+` and generic arity retained) or `<assembly file>|environment|<control>`. New findings and stale rows both fail; duplicate, malformed and unsorted rows fail too. Permanent production validation/status exclusions stay in the scanner, separate from this debt list. There are no Conditional-call exemptions.

After deliberately removing debt, regenerate the tracked source file and review its diff:

```text
CUO_RELEASE_DIAGNOSTICS_REGEN=1 dotnet test tests/ClassicUO.UnitTests -c Release --filter Release_Client_Contains_No_Diagnostics
```

The environment assignment above uses shell syntax; set the same variable in your shell on Windows. Regeneration mirrors WriteSiteBudgetTests and never bypasses the Conditional-call assertion. Do not accept new diagnostic debt as a routine way to make the suite green.

Existing checkers have not been relocated in the conventions step. The external diagnostics inventory records their containment debt and proposed targets; passing a metadata guard alone does not prove their source follows the new layout and hook conventions.

## Static clip migration checker

`CUO_RENDER_CLIP_CHECK=1` enables the TEMPORARY checker in `ClassicUO.Client/Diagnostics/Rendering/RenderClipCheck.cs`. Its entire implementation and environment read compile only under `CUO_DEVTOOLS`. A one-line Conditional hook in the shared `StaticClipResolver` checks field selection/clear/context against an independent overlay reference and projects authored face endpoints with separate arithmetic. It logs the original/drawn graphic, `render_metadata` switch state and field mask for at most 16 mismatches, then prints five-second count summaries. Independent binary searches keep reference lookup bounded; the unchecked path allocates nothing.

The checker observes the default-off `render_metadata` migration; the existing MobileWallOrder cache checker can additionally compare cached and full authored scans. Authored differences from heuristic art orientation/extent are intentional and are tested with separate fixtures. A quiet clip checker is not device pixel parity or proof of every cap/receiver rule. Retire it with the heuristic fallback after the metadata switch's proving period. Nodev diagnostics guard tests remain mandatory; no diagnostics allowlist entries are added.

## Visual capability migration checker

`CUO_RENDER_CAPABILITY_CHECK=1` enables the temporary checker in
`ClassicUO.Client/Diagnostics/Rendering/RenderCapabilityCheck.cs`, wholly under
`CUO_DEVTOOLS`. One-line Conditional hooks observe body kind, ghost remap, weapon
class and saturated equipment direction evaluation under default-off `render_metadata`.
Independent finite body/weapon references compare current selection with legacy
choices. Logs include body, category, selected/legacy values, authored provenance
and switch state; authored differences can be intentional. Direction overflow checks
re-evaluate the shared layer data and independently project onto drawn slots.
The overflow evaluator activates only for effective body/ghost/held-action facts on
the look; absent, cleared or unrelated facts retain the base saturation fallback.
Discrepancy logs are bounded to 16; five-second summaries count checks and mismatches.
Retire the checker with the fallback after the switch's proving period. Nodev builds
contain neither checker state nor environment reads. Unit mutation/allocation tests
and numeric renderer/picker agreement do not substitute for actual device captures.

The visual action adapter preserves canonical random-stream consumption across body
remaps and added/removed mount draws. Mobile selection retains original gargoyle
equipment bodies independently of visual slot admission and replays the canonical
body, mount/seat and equipment branch before evaluating visual output. The shared
stream, roll counter and roll tape retain only canonical selection effects; a separate
visual selection generation also prevents caching random visual results. RNG-state,
roll-count, idle-deadline and cache regressions cover removed equipment and body remaps,
alongside warmed shared AllocationAssert checks in both switch states.

## Item variant migration checker

`CUO_RENDER_ITEM_VARIANT_CHECK=1` enables the temporary checker in
`ClassicUO.Client/Diagnostics/Rendering/RenderItemVariantCheck.cs` for the default-off
`render_metadata` switch. A one-line Conditional hook observes shared amount/stack selection.
Its independent linear reference checks selected graphic, duplicate presence and signed stack
translation, including authored lists and explicit zero. Logs include original key, amount,
multi state, drawn result and switch state; discrepancies stop after 16 and summaries report
checks/mismatches every five seconds. Mutation tests cover wrong graphic, omitted copy and
wrong offset. The same checker independently checks item field class/replacement selection with a linear two-overlay World reference and separate stock color literals. Item-context presence, wrong hue and wrong replacement are independently testable. Unaffected items preserve raw-graphic field fallback; applicable authored original/drawn rows use the static overlay contract. The file,
control and call are absent from nodev builds; no release-guard allowance is added. Retire
with the legacy item selection after the switch's proving period. Numeric records and synthetic
pick masks do not establish device pixel or replay acceptance.

`CUO_RENDER_SHADOW_FACTS_CHECK=1` checks classic caster eligibility and independent
unprojected silhouette placement under the default-off `render_metadata` switch.
The temporary checker lives in `Diagnostics/Rendering/RenderShadowFactsCheck.cs`;
Conditional hooks compare independent scalar references, log at most 32 mismatches
with original/drawn identity and switch state, and report totals every ten seconds.
The entire checker is absent from `CuoDevTools=false` builds. Retire it with the caster
fallback after default-on visual acceptance. Source-sampling parity remains covered by
`CUO_GPU_SHADOW_SOURCE_CHECK` and its existing controls; numeric geometry tests are not
device-pixel evidence. Land anchors, pass-state policy and projection remain unchanged.

## GPU equal-primary tie order

`CUO_TIEKEY_CHECK=1` enables the temporary default-off `gpu_tie_order_explicit` order checker in developer builds. It compares opaque candidate precedence in both switch states with an independent comparison of Legacy stage/traversal/mesh/list fields. Mismatch lines identify instances, full X/ordinal, primary, packed key, order and expected Legacy key; periodic summaries include effective/requested state and domain/reference counts. GEO and LAND_SURFACE report incomplete coverage rather than a zero-mismatch pass. The checker does not read native winner pixels. Require readiness and zero domain/reference refusals before interpreting a comparison. Retire it with the packed compatibility key after default-on device acceptance. See [GPU tie order](gpu-tie-order.md).

## Replay clock and publication scopes

`ClassicUO.Replay.ReplayClock` is a developer-only boundary clock. Its version 1
inventory contains game microseconds, atlas page milliseconds, GPU policy
microseconds and a logical UTC journal calendar relative to the Unix epoch.
Capture and replay latch all four domains before a callback. Update delta comes
from consecutive recorded update boundaries; draw elapsed is recorded separately.
Skipped-draw settle time uses the same whole-microsecond value as the recording.
Invalid ranges are rejected before changing any clock domain.

`ReplayClockSource`, `ReplayRenderClock`, and RandomHelper's explicit 32-byte
little-endian state codec compile only with `CUO_DEVTOOLS`. The existing live
clock paths remain active when no recording clock is installed. World-thread
clock and RNG reads reject worker access. Disposal restores the previous game
and atlas clock values and removes both adapters. RNG/world/profile ownership
is composed by ReplaySession using the offline host.

`ReplayMapSchedule` publishes a normalized segment's fixed footprint at facet
activation, before dynamic placement. Exact sources publish at their recorded
block boundaries. Renderer demand and `CUO_CHUNK_SYNC` cannot publish extra
world blocks. Public world reads outside the footprint invalidate the scope;
land stretching has a bounded private pack-height halo that creates no neighboring
world chunks. CPU publication leaves art pending for the render host to prepare
with logical time held. Unsupported publication kinds invalidate the scope.

`ReplaySession` requires developer-only `replay_schedule=true` (default false).
The startup control is excluded from captured settings; it does not change T2's
header inventory or portable wire schema. Reset admits an immutable source and
its complete timeline before installing isolated settings/profile/world owners.
Typed actions execute once; outgoing audit events compare actual suppressed
bytes, cause, order and logical enqueue time. They never execute an action.

`CUO_REPLAY_SCHEDULE_CHECK=1` enables the independent scalar clock checker in
`ReplayScheduleCheck.cs`. It reports at most 16 individual mismatches, summarizes
every 256 events and at teardown, and fails a mismatched arm. The control,
checker and session implementation are absent from `CuoDevTools=false` builds.
Retire the checker with the replay scheduler after its proving period. Clock/RNG
site inventory tests scan both sides of conditional branches and reject additions
without a reviewed semantic/resource/telemetry/excluded disposition.

Reset revokes epoch leases before returning any world owner to a pool. T6 worker
completion must publish through the current lease on the mutation thread.
Reset also pins the recorded profile's effective movement policy; profile actions
update FastRotation and container scale, and disposal restores their prior values.
Mobile look-hold and first-sight timers, cap/completion flags, retained-look
eligibility and presented sprite identities belong to the semantic digest.
Exact playback retains backend availability for renderer actions; parity uses
its pinned renderer. Prepare must preserve this history as well as world state.
T6 supplies Prepare and Draw delegates: Prepare holds semantic time fixed and must
leave the canonical input digest unchanged; false readiness ends the arm as
INCOMPLETE. Historical draws require both delegates. Reach validates the selected
frame and attached checkpoint metadata. RequireFrame checks logical identity;
RequireScoredFrame additionally requires completed Reach validation and rejects
skipped, held or unready frames. T6 must
also verify its submitted native target receipt before readback.

CaptureInput uses frozen T2 CUORID4 pair identity and the actual world, tile walk,
configuration, visual, queue, prediction, timer and RNG records. Optional source
checkpoint capture uses T4 CUOCHK1 over those same records without the final file
SHA/selector seed, avoiding a self-referential embedded recording hash. T10 must
author independent expectations; replay output cannot become its own reference.
Portable checkpoint bundles are validated and replayed through; T13 restoration
is deferred. Map entry/patch/custom-house publication kinds remain unsupported.
Exact non-skipped draws currently require fade_time_based=true: effective source
display pacing is absent from the frozen recording contract. Held-item local
lift/drop history likewise has no registered typed action and fails explicitly.
CPU tests establish neither native readiness nor device pixel parity. See the
T4 report for current acceptance limits and the separate audit command in
[the runbook](runbook.md#the-cuodevtools-property).

Source checkpoint bookkeeping rents the existing pooled byte-buffer family.
Its private unmanaged scratch layout is never serialized; canonical records still
write explicit little-endian fields. This preserves LargeBufferPool's finite
process-lifetime element-type budget for renderer arrays.

## Normalized recording and transport import

`ReplayRecordingSink`, `ReplayCaptureScope`, and the offline import/record commands
are developer tools under `CUO_DEVTOOLS`. Source hook activation requires the
existing default-off `replay_schedule` control and an exclusive capture-mode
`ReplayClock`. Ordinary hooks perform one static flag check while inactive; the
shipping variant contains neither the hooks nor these recording types. No new
ECS ownership path or settings inventory entry is introduced.

The sink copies decoded packet spans and typed observations into bounded storage.
The defaults are 4,096 queued events and 4 MiB of payload storage, plus reusable
encoding scratch. Serialization, compression and stream writes occur only at an
explicit cold `Drain` or `Complete` boundary. Source receive timestamps use an
8,192-entry bounded timeline and identify the last contributing decoded slice.
Overflow, unknown framing, missing clean game entry and forbidden traffic make
the recording incomplete. Disposal never finalizes a file. Active recording is
fail-stop: unsupported traffic or overflow may interrupt an opted-in test
session. Successful completion detaches source hooks; dispose the scope, sink
and caller-owned clock on their mutation thread.

Account/login/relay packets, credential/connection metadata fields and fast-walk
key material are refused before copying or header output. A clean `0x1B` prefix
must match the anonymous bootstrap serial. Outgoing observations copy bytes
before encryption and retain their causal input sequence; failed send-ring
admission invalidates capture. Normalized timer sends use `AfterUpdate`.
Post-draw sends start a new logical frame without inventing an update or draw.
These boundaries do not establish historical source-frame identity.

The CLI commands read files only; neither command connects to a shard:

```text
Uo.Net.Cli replay-record --metadata identity.cuoreplay --input packets.bin --output new.cuoreplay
Uo.Net.Cli replay-import --metadata identity.cuoreplay --input transport.netc --connection 1 --output new.cuoreplay
```

The metadata template is a finalized T1 container; only its validated header is
used. `packets.bin` contains little-endian 32-bit packet lengths followed by
complete decoded packet bytes. Import requires an explicit game connection from
`CUONETC1`, complete framing/disconnection and a terminated Huffman stream.
Known pre-world character-list, version and feature packets are framed using the
production table and discarded before clean entry. Its original outgoing and
login/relay records never enter the output. In-packet
compressed house data stays opaque. The existing transport codec is unchanged.
Both adapters pin a fixed 16,000-us packet/update schedule, no draws and normalized
provenance, including when called directly. The Uo.Net tap also captures packets
its world sink does not handle. Callers supply supported local actions explicitly;
encrypted headless input is unsupported.

Exact activation is refused. Independent live-world CUOCHK1 observations,
automatic live local-action/publication/fade coverage, checkpoint cadence and
exact record/replay identity are not implemented here. Supplied typed observation
bytes are not an independently captured source oracle. Normalized inputs still
need complete downstream source/manifest admission and a declared canonical
source run before use as scored corpus evidence.
