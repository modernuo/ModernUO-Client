# T14 — integrated compatibility, content audit and documentation

Branch `bg/vmeta-t14`, base `94b5245c5` from `wave/w1127`. Local commits only; no merge or push. The final commit/file audit is retained in `measure/vmeta-t14/completion.json`.

This session covers CPU tests, converter output and documentation. Device pixels, runtime captures, replay/reset integration, live alloc/frame/GC, quiet timing, corrected-content sign-off and default-on acceptance are **pending**, not passed. No game clients, servers, jobs, coordination/account locks, credentials or published-pack writes were used.

## Shared integration coverage

`RenderMetadataIntegrationTests` contributes 1,728 family/schema/admission/switch cases: nine families × three schema sets × four admission states × all 16 combinations of `render_metadata`, `render_group_metadata`, `render_animation_phase` and `gpu_shadow_source_parity`. The schema sets exercise item 1/2, static 1/2, pose 1/2, profiles 1/2/3 and placement-patch 1/2; other families retain schema 1. Missing files, malformed bytes with refreshed inventory hashes, incomplete inventory/capabilities, admitted rows and unrelated sparse keys have separate assertions. Shared-profile refusal disables dependent poses/clips while independent families survive. World/Effect isolation, source-bound membership, placement-last fields and independent phase wrapping are asserted against literal expected values.

The additional frozen-extractor matrix performs 3,456 input comparisons (nine families × four states × 16 switches × six amount boundaries). It compares complete neutral selected-record bytes, GPU instance bytes, pick extents and light outputs with the retained pre-T15a extractor for an unrelated item key. That fixture is unchanged. This is a sparse-fallback comparison, not a new frozen reference for every renderer subsystem. Existing family-specific frozen geometry, RNG, static/season, continuity, roof, clip and picker tests run in the complete suites below; historical standalone review binaries were not substituted for current suite results.

`RenderMetadataMutationTests` corrupts a row in each of the nine nonempty synthetic families, refreshes both inventory and capability hashes, then requires an independently expected answer to change or admission to refuse. Controls first require the unmodified answer. These are row mutations rather than merely broken file checksums. Existing mirror, band, omitted-draw, wrong-pass, source-packing, socket and reference-history mutation tests remain in the full suites.

Owner tests preserve an admitted open session after file mutation, distinguish a new owner, refuse changed body pixels, retain independent item/clip data, and revoke placement patches through the same block-revocation state as groups. An unrelated block retains its patch and graphic facts remain available. Warmed `AllocationAssert.Zero` batches cover enabled/disabled item, pose/profile, static, season, clip, group and guarded placement resolution. Existing extraction/picking/cache allocation tests also run. No allocation helper, allowance, threshold, guard, skip, test configuration or write-site budget was changed.

| Family | Fallback/admission evidence | Shared consumer/parity controls in the full suites |
|---|---|---|
| Items 1/2 | Literal mount fallback, unrelated keys, atomic refusal and row mutation | Frozen mount mappings, amount boundaries, neutral Legacy/GPU records, actual picking, multi field fallback, canonical gameplay/RNG separation |
| Poses 1/2 | Actual decoded body binding, profile dependency, absent/refused/partial pair, changed-pixel refusal | Pose geometry/source coverage, owner/switch holds, separate backend snapshots, seats, effect anchors, corpse rectangles, capability/RNG and shadow controls |
| Profiles 1/2/3 | Nonempty geometry, weapon and enclosure schema sets; refusal propagates to dependent poses/clips | Strict profile JSON/codecs, schema-3 enclosure bindings, mirror/coverage/deformation controls; live enclosure submission remains pending |
| Statics 1/2 | Independent admission, World/Effect distinction, unrelated fallback, literal phase eligibility | Frozen default projection, source-art selection, field/chair/light, original/drawn/placement clear precedence, roof/CoT and caster geometry |
| Seasons 1 | Independent admission, original-key replacement and unrelated sparse fallback | Frozen five-season lists, Static/Multi creation capability, transition/bake/light invalidation and source-art regressions |
| Groups 1 | Explicit catalog, independent switch gate, row corruption and shared source revocation | Group session/source-object tests; exact continuity geometry, role/socket, residency, foliage, independent CoT histories and roof admission |
| Placements 1 | Guarded original occurrence and group binding; missing/refused catalog/membership fallback | Duplicate occurrences, unload/reload/recycling, declared facets and persistent block revocation |
| Placement patches 1/2 | Guarded provider, placement-last fields, independent family refusal and block-local invalidation | Every-field zero/false/clear precedence, identical occurrences and T12 roof/CoT consumers |
| Clips 1 | Profile-bound admission, dependent refusal and row mutation | Independent overlays/axes, supported physical faces, continuation/step/post geometry, cached/full scans and pooled lifecycle controls |

PackAssets is the real startup owner for item/static/season/pose/clip integration fixtures. Group/placement fixtures decode capability-backed families and construct the production map indexes with canonical synthetic blocks; the existing map/session tests cover the host loading route. No software result here is device-pixel evidence.

## Shipped-output audit and fixes

`RenderMetadataOutputAuditTests` creates a synthetic install and converts canonical tiledata/hues/data/layers/light classes together with the converter's default item/static/season metadata. The metadata input flag is omitted for that conversion. Exported semantic JSON is the independent decoder's comparison input. Dedicated CLI stages then compile the empty default pose/profile/clip/group templates and explicit empty facet-0 membership/patch inputs. The animation source is a small synthetic pack fixture. This audit does not claim a full art/map/animation install conversion or nonempty corrected anatomy/placement release.

The independent byte reader checks RMDT framing, family IDs, schemas/strides, exact lengths/EOF, every default item/static/season payload and unused byte, variant arrays, empty optional arrays, the empty catalog digest, the empty pose table's complete Profiles/0 dependency, canonical JSON source-set hashes, manifest inventory and capability hashes. It calls no production metadata decoder for those comparisons. It refuses unknown family names and unreviewed/default field vocabulary, checks exact expected row counts, and scans output for local paths. The existing independent frozen seed tests additionally constrain the semantic source itself.

| Family | Default rows | Binary schema / stride |
|---|---:|---|
| Items | 77 (74 mounts, three coin lists) | 2 / 28 |
| Statics | 1,198 | 1 / 52 |
| Seasons | 498 | 1 / 12 |
| Poses, profiles, groups, clips | 0 each | 1 / 96, 16, 12, 48 |
| Facet-0 memberships, placement patches | 0 each | 1 / 32, 68 |

No derived tiledata/class/tree closure, frame-center/occupancy/silhouette table, guessed anatomy, inferred placement or stock correction is shipped. Default static payloads contain only existing field/chair/light semantics. No new source-binding mismatch or unknown default row remains in the accepted output. Artifact hashes and the exact accepted pack/semantic JSON are retained with `audit.json` under `measure/vmeta-t14/metadata-output-*/`.

The audit reproduced and fixed two converter defects:

1. The ordinary conversion log divided schema-2 item bytes by the old stride 8. It now uses the table's actual stride and reports 77 rows. The synthetic-install regression failed before the correction.
2. Ordinary conversion wrote the local install path into `manifest.sourcePath`. New conversions leave that legacy informational field empty; loading/binding never reads it. The path audit failed after the row-count fix and passes after path removal. Existing immutable packs are untouched; metadata-only stages still preserve unrelated legacy manifest fields, which must be audited before publication.

The same converter commit adds the implemented `render-clips` stage and `--export-render-visual-defaults` flag to usage text. Developer documentation is in separate commits.

An exploratory conversion of completely empty art/tex tables exposed two other converter edge defects: atlas output writes an empty page although verification expects zero pages, and DebugOut indexes stock example IDs without checking short table lengths. `audit-install-red` preserves the failed CLI output. These are **reported, not fixed or passed**. The accepted metadata audit uses canonical table stages and an existing synthetic animation fixture; it does not mask or claim that empty-art conversion succeeded.

## Switches and defaults

| Setting | Default | Admission/policy |
|---|---|---|
| `render_metadata` | false | Shared visual facts; canonical gameplay/protocol state remains independent |
| `render_group_metadata` | false | Explicit group directory; rendering consumers also require the master switch and valid source binding |
| `render_animation_phase` | false | Experimental High-policy Custom opt-in plus master metadata and effective eligibility; every preset clears it |
| `gpu_shadow_source_parity` | false | Independent source-sampling migration; no authored offset substitutes for sampling correctness |

Low/Medium/High assertions verify that no preset enables these switches. No preset row or setting default changed. All metadata comparison controls remain developer-only and default off; the reconciled inventory is in `docs/dev/diagnostics.md`.

## Known divergences and capability limits

- Authored seated slices and physical corpse footprint polygons refuse the whole pose family. Supported seated landmarks and rectangular corpse slices do not establish those missing consumers.
- Clips retain the documented two south-edge-face/tile-bounded rectangular engine support, ±1024-Z cover and bounded scan/cap policy. General unsupported geometry refuses the family. Authored face extent can intentionally differ from heuristic vertex margins and first-span post behavior.
- Enclosure schema/preparation is implemented, but live immutable-frame publication and face/strip submission are pending. No claim that running-client contents stop crossing a case front is made.
- The inherited T10 `Resolve.Quiet` entirely-below-mobile seed/remote-higher-member discovery edge remains. No fast-path/cache rewrite is included.
- Explicit live-multi roof/group/phase behavior still needs a real template/component attachment contract. No adjacency, serial or graphic inference is added.
- Source audit confirms that live guarded placement consumption currently resides in `RenderRoofFacts` for roof/CoT. Generic `StaticRenderFacts.For` still resolves with a default placement key, so other placement class/light/shadow fields have no generic live consumer. The static shadow traversal envelope additionally scans graphic rows only. Those software integrations remain pending; the placement matrix proves the producer/resolver/lifecycle contract, not complete live consumption of every field. Default patch output is empty.
- The live T13a individual-static adapter also supplies a default placement key to its phase selector; placement-only phase-eligibility integration remains a follow-up. Ordinary graphic eligibility and explicit animation-sync groups retain their existing controls. These source-audit findings are reported without a new device or offscreen-placement reproduction claim.
- Inactive phase picking retains the legacy base-art behavior, and absent capability facts retain the legacy parent-group picker/readiness and saturated cloak fallback. These compatibility limitations are deliberately preserved.
- Existing GPU/Legacy tie/order tests retain their known skips; classic static shadow pass policy and source sampling remain separate mechanisms. Numeric geometry is not native fragment equality.
- Empty-art atlas/verification and short-table DebugOut defects are reported above. No full empty-art converter acceptance is claimed.

## Verification and evidence

All six final required gates run sequentially through full-path agentnice, Release, `DOTNET_TieredCompilation=1`, `DOTNET_GCHeapHardLimit=0x200000000`, and default MSBuild/xUnit parallelism. The ordinary nested shipping diagnostics guard stays enabled. Primary ignored build/intermediate folders remain in the worktree for normal source discovery; logs/TRX, command/exit receipts, source pins, retained test binaries and output packs are under `measure/vmeta-t14/`. No inherited CUO override was introduced. Existing compiler/analyzer warnings remain visible.

| Final gate | Passed | Failed | Existing skips |
|---|---:|---:|---:|
| Client Release developer build | 0 errors | 0 | — |
| Client Release shipping build | 0 errors | 0 | — |
| ClassicUO.UnitTests developer | 14095 | 0 | 16 |
| ClassicUO.UnitTests shipping | 12704 | 0 | 16 |
| Uo.Converter.Tests developer | 415 | 0 | 1 |
| Uo.Converter.Tests shipping | 415 | 0 | 1 |

Both client variants execute all **1,742** new integration/mutation cases; both converter variants execute the new output audit. Every final skip name matches the integrated base. All **1,986** pinned inputs remained unchanged through verification. The three accepted synthetic-install audits produce byte-identical files for all nine metadata families, including exact source-set and dependency hashes (`audit-variant-parity.json`).

Initial nonacceptance receipts remain separate: the synthetic pose fixture initially omitted normalized stored directions and therefore had no body digest; the first empty-pose audit incorrectly expected no Profiles/0 dependency; the all-empty art experiment failed as recorded above; the row-count and sourcePath regressions failed before production fixes. These are not relabeled successful runs. No original frozen reference changed. A shell quoting error in an evidence search and a rejected patch context changed no files and were not tool approval denials.

Initial discovery used the environment PowerShell before the shared agent rules were located; subsequent shell commands used Git Bash. The prescribed external helper checked matching gitlinks, and the copied source/project/resource inputs were compared with the named wave worktree; gitlinks are unchanged. Two test-created loose Data folders were quarantined under the evidence directory.

Author source/test/document review only; no subagents or new independent review were used. Source and output hashes, exact failed/skipped names, final source stability and commit boundaries are retained in the evidence summary/completion receipts.

## Pending runtime gates

`measure/vmeta-t14/pending-runtime.json` records a **pending, unauthorized** matrix for both Legacy/GPU, Low/Medium/High and all 16 switch combinations. Required scenes include M1 studio/doors/stairs/posts, M4 effects/ties/holes/key-wrap/rank saturation, M6 tree/rainbow/nonlinear/seasonal/partial groups, M7 roof/CoT/ring/missing chunks, corpse thresholds, overlapping enclosures with unrelated floors, seated/mounted launch/contact and shadow/phase resets. Live enclosure captures require its submission adapter first.

Each later capture must record client/dirty source hashes, pack manifest and all metadata hashes, body/profile/block bindings, renderer/device/driver, complete settings/tier/switches, scene/content owner and row/profile identities, camera/viewport/zoom, body/action/facing/frame/canonical clock, replay/reset identity, artifact hashes and checker results. Physical geometry, software pass proofs and native pixels remain separate evidence.

Live alloc/frame and gen0/1/2 counts remain pending for both renderers, checkers off, default and opted-in settings. Quiet paired CPU/load/first-use/memory comparisons remain pending; use interleaved base/new on the same tip, pinned cores and NativeAOT or tiering disabled. No timing, MB-budget, speedup or default-on claim is made. Medium ≤0.5 ms/64 MB and High ≤1.5 ms/256 MB over Low remain acceptance limits, not measurements from this session.

## Accepted costs

No new production per-object fields, arrays, cache/pool storage or per-frame work. Converter fixes change a cold diagnostic division/help string and omit a local-path assignment. Runtime cost changes are not claimed. New tests generate bounded synthetic fixtures; warmed AllocationAssert evidence is not a live allocation/GC or resident-memory measurement. Inherited family costs remain documented in their reports and need runtime acceptance.

## Perf opportunities

None newly established by this test/documentation task. Inherited repeated fact/source lookups and startup profile decoding remain separately measurable work; no speculative optimization was added.

## Local commits

- `b224a643d` — shared family/switch, mutation, frozen fallback, source and allocation tests.
- `52723c48f` — converter output audit, correct row-count reporting, sourcePath omission and usage text.
- `52fb897e5` — pack/data schema and CLI reconciliation only.
- `fe2ed9dbb` — body/layer consumer documentation only.
- `446155eb8` — diagnostics inventory/acceptance documentation only.
- Final narrative/report commit and clean tracked status are recorded in `measure/vmeta-t14/completion.json`.

Code and docs are separate; no schema, runtime renderer, switch/preset default, frozen fixture, allocation budget or diagnostics allowance changed. All required CPU gates passed. Reported consumer/empty-art gaps and pending runtime acceptance prevent a blanket release/default-on claim.

## Fix round 1

Fix base `b33233cdca47eea0c6eca388260dd01d2e7736c8`, branch `bg/vmeta-t14`. Review findings 1–3 are handled in this round. Evidence is retained under `measure/vmeta-t14-fix1/`; the earlier report and receipts above remain historical.

Body-choice provenance is hash-only: explicit files produce `bodies.source = "sha256"` and the existing file SHA-256; defaults produce `"default"` and an empty hash. Neither the authoring path nor file name is published. `Load` no longer stores the absolute path, and `ToRecord` normalizes old path provenance when recording choices. Verification still reconstructs choices from the manifest. The fresh synthetic body-9 conversion reproduces the reviewer's one-pixel MUL input; the pre-fix conversion succeeded, then the generic audit failed on the distinctive authoring-directory name in `manifest.bodies.source` (`audit-red-path.trx`). The successful audit deletes the authoring file, verifies animations from the recorded choices, and builds/verifies a nonempty body-9 pose binding to decoded content.

The audit converts a fresh synthetic install with explicit `--body-choices`, `--layer-rules`, `--light-classes`, `--render-metadata`, `--gump-def` and `--cliloc-overrides` inputs under a distinctive temporary directory. It builds all nine metadata families and scans every pack file, including the manifest, without a manifest-field allowlist. It scans file names, complete UTF-8/UTF-16 byte views, recursively decoded JSON properties/values, and decoded record-store payloads (including compressed cliloc). Drive identifiers, UNC/rooted absolute paths, the distinctive directory name and the current username fail the audit. Fourteen path/privacy controls cover arbitrary binary/JSON files, UTF-16 and zstd stores, including forward-slash UNC and numeric-root absolute paths; an additional control rejects authored render JSON in the pack. This remains a synthetic metadata/animation/scalar/gump/text conversion, not a full real-install art/map conversion or approval of arbitrary loose user content.

Five valid semantic profile mutations now assert literal production-consumer answers while both pose and clip profile hashes, inventory and capability bindings are refreshed. Each observation requires both pose rows, all five profiles and the clip row to remain admitted:

| Payload | Production observation | Original → mutation | Scratch experiment |
|---|---|---|---|
| Slice depth | `MobileSpriteExtract` selected depth × 100 | 81300 → 81200 | Ignore `DepthAdd`: expected 81300, actual 81325 |
| Footprint vertices | `StaticClipResolver` projected upper bound | 22 → 11 | Remove profile lookup: mutated bound remains 22 |
| Seated landmark waist | `MobileSpriteExtract` seated waist fraction × 100 | 0 → 25 | Ignore landmarks: knee check expects 0.5, gets legacy 0.6 |
| Weapon class | `AnimationGroupRules.Select` action | 8 → 7 | Ignore action profile: original action becomes 7 |
| Enclosure front region Z | `RenderEnclosureOrder.Resolve` front depth | 4127 → no front | Ignore face-region overlap: mutated result remains 4127 |

Each isolated scratch profile experiment fails exactly its intended case and passes the other four. These strengthen consumption evidence; the original nine row-key corruption cases remain admission/binding smoke coverage. No producer-only refusal is counted as a semantic mutation result.

The additional 48-case shadow matrix executes production mobile selection and GPU instance emission over every combination of the four switches, with absent, explicit silhouette and never-cast facts. A cropped 9×11 source with a 7×5 stored rectangle checks OFF trimmed position/size against ON full-source position/size, UV/page and all packed crop fields. Never-cast metadata suppresses the shadow only with the master switch enabled. Forcing production `GpuShadowSource.On` false in scratch fails exactly 20 ON cases, with 28 controls passing. The original family/admission matrix's enumeration is complemented by this behavioral matrix; unrelated item extraction is not claimed as shadow coverage.

Author self-review reproduced four missing generic path detections (forward-slash UNC and numeric-root absolute paths in binary/JSON) and the removed authored-render-JSON guard: five failing new controls, ten passing controls (`audit-review-red`). The scanner now checks rooted values, both UNC separators, embedded numeric-root paths, and normalized `render/*.json` names. The expanded focused audit passes all 18 cases. Only the converter audit test file changed after the original eight-gate batch; both complete converter suites were rerun for that final test code, with production/client inputs unchanged.

All six scratch consumer files were restored byte-for-byte. The first post-restoration test run reused a stale negative-control binary because copying original source timestamps did not invalidate MSBuild; that failed receipt is retained as `scratch-restored`. Restoring with current timestamps rebuilt the binaries before the accepted restoration run. Earlier fixture/compiler setup failures are retained separately and are not acceptance gates.

All accepted commands run sequentially through full-path agentnice in Release, with tiering ON, an 8 GiB heap cap, default MSBuild/xUnit parallelism and the normal shipping diagnostics guard.

| Accepted gate | Passed | Failed | Existing skips |
|---|---:|---:|---:|
| T14 developer | 1795 | 0 | 0 |
| Uo.Converter.Tests developer | 432 | 0 | 1 |
| Client developer build | 0 errors | 0 | 0 |
| ClassicUO.UnitTests developer | 14148 | 0 | 16 |
| T14 shipping | 1795 | 0 | 0 |
| Uo.Converter.Tests shipping | 432 | 0 | 1 |
| Client shipping build | 0 errors | 0 | 0 |
| ClassicUO.UnitTests shipping | 12757 | 0 | 16 |

Both T14 variants execute 1,795 cases, including the five profile mutations and 48 shadow cases. Both final converter variants execute all 18 audit cases. Skip names exactly match the retained baseline. Each final fresh explicit-input pack has 25 files; all nine metadata binaries are byte-identical between variants. The original eight-gate batch kept all 1,988 source inputs unchanged. After the audit-only refinement, production/client inputs remained unchanged and all final input pins stayed stable through both converter reruns (`converter-refinement.json`). Two test-created loose Data folders were quarantined under the evidence directory.

Code/test commits: `5328f0caa`, `0d51fd4a6`, `69a54d29a`, `e2cf92cbd`. Client/T14 validation uses code head `69a54d29a`; the only subsequent code change is the converter audit test refinement at `e2cf92cbd`, validated by both complete converter suites. Final branch/head and commit boundaries are retained in `completion.json`.

The software coverage does not establish device pixels, native fragment parity, live enclosure submission, live allocations/GC, quiet timing, corrected-content sign-off or default-on acceptance. The earlier runtime and integration limitations remain pending. No defaults, gameplay writes, allocation allowances, diagnostics allowlists or frozen fixtures changed.

Accepted costs: converter-only constant provenance replaces the path already being stored; hashing was already performed. No new runtime structures or per-frame work. Additional conversion and scratch tests consume test time only; no performance claim is made. Perf opportunities: none newly established within this fix.

No clients/servers, jobs, bench/account locks, credentials, published-pack writes, merge or push. Initial discovery used the environment PowerShell before the shared rules were located; all subsequent shell work used Git Bash. No approval or guard denials. Author self-review only; no subagents or new independent review.
