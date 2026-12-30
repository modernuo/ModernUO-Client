# Order O1 implementation plan

Spec: owner Order O1, 2026-12-03. Base a259b65c1, branch bg/order-o1.

Extend the retained CUO_ORDER_CHECK using submitted dynamic rectangles and retained
chunk geometry. All implementation and controls stay under CUO_DEVTOOLS; production
hooks are one-line Conditional calls. Rendering and admission remain unchanged.

- [x] Add a bounded logical-scene model and synthetic split, allowance, parity,
  grouping and budget tests. Compare Legacy CPU depth/ties with GPU key/ties.
- [x] Observe Legacy sprite calls, GPU instances, cached item runs and chunk meshes.
  Prefer admitted membership; otherwise use house component lists, same-tile stacks,
  mobile owners and adjacent same-graphic/Z statics. Report unavailable geometry.
- [x] Add category counters, bounded witnesses and periodic switch/budget summaries.
- [x] Build Release and test ClassicUO.UnitTests in both tooling variants sequentially,
  below normal priority, GC heap limit 0x200000000. No client/bench/push/merge.
- [x] Review and commit code separately from diagnostics/runbook/report documentation.

Review focus: packed X/rank ties, explicit ties, disjoint parts, truncated objects,
stale frame references. Tests must reject false clean verdicts for incomplete work.

Ruling: execute the supplied detailed order without another approval gate. The owner
already authorized implementation and specified the worktree, validation and commits.

Result: code d077994fd; dev 14812 passed/26 skipped, nodev 13008 passed/16 skipped.
51 new controls cover the category extension, identities, named allowances,
submission corruption/truncation, capture forwarding and allocation controls.
The report records unsupported per-pixel models, ambiguous ties, sampling bounds,
fixture admission limits and the unexecuted coordinator live recipe.
