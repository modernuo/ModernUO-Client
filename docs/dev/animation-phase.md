# Optional animation phase policy

`render_animation_phase` defaults off. It is an experimental Custom-only opt-in
requiring the existing High policy settings and `render_metadata`. Applying any
preset clears the opt-in; no preset enables it. Eligibility remains available at
every tier through the existing static schema-2 `phaseEligible` field. Static-art
item presentation uses that same World-context fact. Missing, cleared or false
eligibility retains the canonical offset; Effect-context facts never opt in world art.

The existing animation manager publishes its canonical ordinal beside AnimOffset
in ArtEntry.AnimFramePlusOne (zero means unavailable/suppressed). The byte fits
existing struct padding: ArtEntry remains 12 bytes. The shared selector rotates
that ordinal within the existing frame count and reads the original signed frame
sequence. It does not change frame count, interval, start, timer, freeze or pacing.
Field-animation suppression invalidates the ordinal; freeze retains it. Startup
clears ordinal availability. Invalid ordinals/sequences preserve the supplied offset.
No new clock, RNG, stored phase table, world field or per-frame allocation is used.

Draw, pick, prepared bounds, first-sight object requests, emitter/occluder geometry
and GPU animated-static replacement consume this same selected frame. Static
picking preserves legacy base-art behavior while phase policy is inactive; active
selection uses the selected mask and size even for a zero phase shift. GPU
replacement uses the selected offset, including global-zero/selected-nonzero and
global-nonzero/selected-zero transitions. Raw block prefetch still requests every
animation frame; object-specific prefetch requests the selected one.

Static identities hash facet, X/Y/Z and original graphic. Items hash serial,
independent of position. Explicit active, source-bound AnimationSync placement
bindings hash group identity. All directory members must be eligible; absent,
false or cleared eligibility disables phase for the complete group. A revoked
member block disables the group; valid unloaded neighbors keep directory identity.
The existing render_group_metadata switch must be enabled to consume these bindings.
Ungrouped multi components, multi item roots and serial-zero previews remain canonical;
no runtime multi-template binding is invented. Group members must have compatible
frame counts/intervals if corresponding stages are intended: phase policy never
resamples or changes their canonical cadence. No adjacency inference is performed.

The stable unsigned 32-bit hash starts at 2166136261 and folds integers as
`(hash XOR value) * 16777619` with unchecked overflow. It then avalanches with
XOR-shifts 16/13/16 and multipliers 0x85ebca6b/0xc2b2ae35. Fields, in order:

- Static: domain 1, facet, X, Y, sign-extended Z, original graphic.
- Item: domain 2, serial.
- Placement group: domain 3, facet, group ID.
- Explicit multi group identity: domain 4, facet, serial (reserved for validated bindings).

Phase is `seed % frameCount`. Fixed vectors and source-bound lifecycle tests pin
this contract. Asset identity and selected art never alter mounts, movement,
targets or packets.

Its cost in play has not been measured, so no preset turns it on. The picture has
been checked by tests, not by device captures of both renderers.
