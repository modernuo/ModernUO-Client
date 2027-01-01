# Lights and the view margin

How the client collects and draws lights, and which objects outside the view still count.

Switches named here are `settings.json` keys ([settings.md](settings.md)). `MUOC_*` variables work only in developer builds
([developer-tools.md](developer-tools.md)). World draw order is in [render-order.md](render-order.md).

Code is in `src/MUOC.Client/Game/Scenes` unless noted. Both renderers share one light pass.

## The light pass in a frame

`GameScene.PrepareLightsRendering` runs after the world is drawn, so the lights use the same camera offset as the world.

1. The world walk has already added the lights of what it drew: mobiles, ground items and effects.
2. The light sources of the map chunks are added (`CollectChunkLights`).
3. With `light_range`, the lowest ranked lights are faded if the budget was reached.
4. With `light_occlusion_bake`, new or changed masked glows are drawn into the bake atlas (`LightBakePrepass`).
5. The light target is cleared to the ambient level (`BeginLightPass`), or to black with the profile's alternative lights.
6. The lights are added to the target (`DrawLightPass`).
7. `RenderTargets` (`src/MUOC.Renderer`) draws the light target over the finished world. Normal darkness multiplies
   the world by it. Alternative lights brighten the world.

The pass is skipped in full light without alternative lights, and for a dead player with the black and white effect.

Because the light target multiplies a finished picture, it has no depth. A light in front and a wall behind it look the
same to it. `light_occlusion` exists for that reason.

## Collecting lights

### Which objects emit

`LightEmitters` builds a table of static graphics from the pack. A graphic emits when tiledata has the light flag and its
light has a shape in the pack. Static metadata in the pack can change this. Fire fields always use light 2. With colored
lights on, an index above 200 means shape 1 with a tint.

### Chunk lights

Each `Chunk` keeps a list of its emitting statics and multi pieces (`LightSources`). `AddChunkLights`
(`GameSceneViewMargin.cs`) walks the chunks around the view and offers:

- every listed emitter that the world walk drew this frame, and
- emitters and ground items just outside the view whose glow can reach into it. They must pass the height and hidden roof
  tests.

This does not depend on `view_margin`. A lamp beside the screen lights it with every preset.

`chunk_light_cache` (default off) keeps each chunk's static and ground item emitters in the order they are offered
(`ChunkLightCache`), so the search does not scan the chunk's items again. A chunk's cache is rebuilt when its statics or
items change, when the season changes a graphic, and when the pack or static metadata changes. A chunk with more than 16384
emitters is scanned as before.

### Mobiles, items and effects

Mobiles carry lights through their equipment. They are added only when the walk draws the mobile, so a mobile outside the
view gives light only if the [view margin](#the-view-margin) includes it.

### Accepting and ranking

`AddLightCore` (`GameScene.cs`) drops a light when:

- a visible static or multi piece at least 5 Z higher stands on the next tile in front (x + 1, y + 1),
- its light number is not below 100,
- its glow does not touch the view, or
- it is past `light_range`.

The rest go into `FrameLights`, ranked: centre in view first, then nearest the player. It keeps at most 4096 lights.

## Range and budget: `light_range`

Off by default; the Low preset turns it on. Code: `LightRange.cs`.

| Setting | Default | Meaning |
|---|---|---|
| `light_range` | off | Limits distance and number of lights |
| `light_range_tiles` | `0` | The range in tiles from the player. `0` is automatic: the corner of the view at zoom 1, plus the largest glow, plus the 2 fade tiles. That is 41 at 1920x1080 with the standard lights |
| `light_budget` | `256` | The most lights kept. `0` means 256; the limit is 4096 |

A light at or past the range is dropped. It fades out over the last 2 tiles before it. When there are more lights than the
budget, the best ranked are kept and the lowest 16 of them fade by rank, so a light does not pop at the limit. Shares are
computed new each frame.

## Surface glows and radial lights

Two switches treat these kinds differently:

- A **surface glow** lies on a surface, such as the beam of a lit window.
- A **radial light** shines around its source: lamps, torches, candles, braziers, fire fields, mobiles' lights.

The kind comes from the light shape's class in the pack's `lightclass.bin` ([pack-format.md](pack-format.md)). For a shape
the table does not list, an emitter with the tiledata wall or window flag gives a surface glow. A mobile's light is radial
unless static metadata gives it a class. See `GameScene.SurfaceGlow`.

## Hiding glows behind walls: `light_occlusion`

On in the Medium and High presets, so in a new install. An older `settings.json` gets it switched on once, unless it is on
the Low preset. Code: `LightOcclusion.cs`, `GameSceneLightOcclusion.cs`.

A surface glow is not drawn over objects that stand in front of its source. Radial lights are never masked: they light the
objects in front of them, and cost no search.

Statics, multi pieces and ground items can hide a glow. An object does so when it stands on a later diagonal than the
source (greater x + y) and one of these is true:

- Its art covers the source's light point, the centre of the emitter's visible art, and its bottom is below the top of the
  source.
- The source is a wall, and the object is a wall piece under the glow whose visible face turns away from the source. This
  is a wall in front, or the other wall at an inside corner. Pieces on the source's own wall line do not count, nor does
  the wall round an outside corner: it runs back behind the source, so the glow stays on it.

These never hide a glow: the emitter itself, objects on its tile, translucent and internal tiles, flat walkable surfaces
(floors), corpses and mobiles. An object must be drawn at least half opaque to hide it. `light_alpha_fade` changes that.

Each masked glow writes its occluders' art into the stencil of the light target. The glow is then drawn where the stencil is
not set.

### Occluder cache: `light_occlusion_cache`

Default on. Each surface glow remembers the objects that could hide it, and later frames test only those with the full
rule. The result is the same as the full search. An entry is searched again when its light moves or changes, when a chunk it
used changes, or when the set of drawn chunks changes. It holds up to 1024 lights and drops those unused for 600 light
passes (checked every 256 passes). Code: `LightOcclusionCache.cs`.

### Batching: `light_batch`

Follows `light_occlusion`: on in Medium and High, and switched on with it in an older file. It acts only with `light_occlusion`. The pass first finds the occluders of
every light, draws all lights without any in one batch, then draws the masked ones. Light is only added, so the order does
not change the picture. Code: `LightBatch.cs`, `GameSceneLightBatch.cs`.

### Baked glows: `light_occlusion_bake`

Default on. It needs `light_occlusion`, `light_occlusion_cache` and `light_batch`. Code: `LightOcclusionBake.cs`,
`GameSceneLightBake.cs`.

A masked glow is drawn once, with its occluders cut out, into a slot of a 1024 x 1024 atlas (8 MB with its stencil). Later
frames draw the slot as one quad. The glow is baked again when its light, the scale, its sub-pixel position or an occluder
changes. At most 24 glows are baked per pass; the rest use the stencil that frame. A full atlas starts over.

Glows are not baked while `light_alpha_fade` is on, or when the circle of transparency reaches an occluder.

`light_occlusion_bake_world_phase` (default on) takes the sub-pixel position from the light's place in the world, not from
the camera matrix. Without it, rounding makes every glow bake again each frame while you walk at a fractional zoom.

## Fading with the emitter: `light_alpha_fade`

Default off, and no preset changes it. Code: `LightAlphaFade.cs`, `GameSceneLightAlphaFade.cs`.

A surface glow is drawn at the alpha of its emitter. A window hidden by the circle of transparency or a roof fade leaves no
glow in the air. Radial lights keep full strength. It works with and without `light_occlusion`.

With `light_occlusion` on, a half-faded occluder hides part of the glow: its mask is dithered to its alpha (a 4x4 pattern,
`DITHER_MASK` in `IsometricWorld.fx`), not cut at half opacity.

## The view margin

The walk normally takes objects whose anchor is in the view plus one tile. Tall or wide art beside the view then pops in as
you walk. `view_margin` (off by default; High turns it on) makes the walk reach further:

- Statics, multi pieces and items: as far as the art recorded for their chunk reaches.
- Mobiles: 160 px to each side and 260 px below the view.

Nothing is added above the view, because art grows upward from its anchor. More mobiles drawn also means that their lights
count. Chunk lights use the view without the margin. Code: `ViewMargin.cs`, `GameSceneDrawingSorting.cs`.

These switches act only with `view_margin` on:

| Switch | Default | Effect |
|---|---|---|
| `view_margin_walk` | off (High: on) | Visits a margin tile only when something on it can reach the view: overhanging statics, stretched land, or any item, mobile or effect. A margin object whose art box misses the view is left out. Mobiles, corpses and effects are kept, and so is an item that is still fading in, so that its fade can finish. Cheaper than `view_margin` alone. `GameSceneMarginWalk.cs` |
| `view_margin_cull` | off | Legacy only. Leaves out margin sprites of the chunk mesh (land, statics, multi pieces) whose quad misses the view. `GameSceneMarginCull.cs` |
| `view_margin_body` | off | Tests each mobile by the reach of its own body, shadow, mount and equipment, not by the fixed 160 and 260 px. Capped at 320 px beside, 300 px above and 200 px below its anchor box; larger art can still pop in. It also adds mobiles above the view that reach down into it. `GameSceneMarginBody.cs`, `BodyReach.cs` |

## Graphics presets

`Configuration/GraphicsTiers.cs` holds the rows. New installs start on Medium.

| Switch | Low | Medium | High |
|---|---|---|---|
| `light_range` | on | off | off |
| `light_occlusion` | off | on | on |
| `light_batch` | off | on | on |
| `view_margin` | off | off | on |
| `view_margin_walk` | off | off | on |

A preset does not touch the other switches on this page. `light_occlusion_cache`, `light_occlusion_bake` and
`light_occlusion_bake_world_phase` are on by default and act once `light_occlusion` is on.

## Checkers and overrides

An override forces its switch: `1` on, `0` off. Checkers log mismatches and a summary every 5 s.

| Switch | Override | Checker |
|---|---|---|
| `light_range` | `MUOC_LIGHT_RANGE` | `MUOC_LIGHT_RANGE_CHECK=1`: kept lights are in range with the right share, and the budget kept the best. Off: counts what it would drop |
| `light_occlusion` | `MUOC_LIGHT_OCCLUSION` | `MUOC_LIGHT_OCCLUSION_CHECK=1`: occluders against a scan of every tile of the drawn chunks. Counts radial lights left unmasked; a masked radial light is a mismatch |
| `light_occlusion_cache` | `MUOC_LIGHT_OCCLUSION_CACHE` | `MUOC_LIGHT_OCCLUSION_CACHE_CHECK=1`: the full search next to every cached one |
| `light_batch` | `MUOC_LIGHT_BATCH` | `MUOC_LIGHT_BATCH_CHECK=1`: once a second, with `light_occlusion` on, draws the pass both ways and compares the pixels. Also counts the groups of masked lights that do not overlap |
| `light_occlusion_bake` | `MUOC_LIGHT_OCCLUSION_BAKE` | `MUOC_LIGHT_OCC_BAKE_CHECK=1`: once a second, compares the pixels with a pass without bakes |
| `light_occlusion_bake_world_phase` | `MUOC_LIGHT_OCC_BAKE_WORLD_PHASE` | The bake checker counts the extra bakes this switch avoids |
| `light_alpha_fade` | `MUOC_LIGHT_ALPHA_FADE` | `MUOC_LIGHT_ALPHA_FADE_CHECK=1`: no radial light fades, no glow of a fully drawn emitter fades, and no half-opaque occluder is lost. The summary says if the pack has `lightclass.bin` |
| `chunk_light_cache` | `MUOC_CHUNK_LIGHT_CACHE` | `MUOC_CHUNK_LIGHT_CACHE_CHECK=1`: the light list with and without the cache, every light pass |
| `view_margin` | `MUOC_VIEW_MARGIN` | `MUOC_VIEW_MARGIN_CHECK=1`: sprites that reach the view but were not drawn. On the Gpu world, statics are not checked |
| `view_margin_walk` | `MUOC_VIEW_MARGIN_WALK` | `MUOC_VIEW_MARGIN_WALK_CHECK=1`: objects left out that reach the view, and fading items left out |
| `view_margin_cull` | `MUOC_VIEW_MARGIN_CULL` | `MUOC_VIEW_MARGIN_CHECK=1` also tests each sprite left out |
| `view_margin_body` | `MUOC_VIEW_MARGIN_BODY` | `MUOC_VIEW_MARGIN_BODY_CHECK=1`: mobiles left out whose current frame reaches the view |

The pixel comparisons draw the light pass more than once. On such a frame the other light checkers count every pass.

Two more variables for the margin:

- `MUOC_VIEW_MARGIN_WHATIF=1`: with FrameStats on, the walk, cull and body switches count what they would leave out while
  off (`vm_ring_*`, `vm_margin_*`, `vm_body_mobiles_skipped`). Leave it unset in timing runs, because the counting costs
  time.
- `MUOC_VIEW_MARGIN_LOG=1`: logs the margin sizes in use every 5 s.

## Session driver commands

| Command | Effect |
|---|---|
| `lightocclusion on\|off` | `light_occlusion` |
| `lightalphafade on\|off` | `light_alpha_fade` |
| `lightrange on\|off [tiles] [budget]` | `light_range`, `light_range_tiles`, `light_budget` |
| `lightbatch on\|off` | `light_batch` |
| `setting <key> [value]` | Any other switch on this page. `setting quality low\|medium\|high` applies a preset |
| `light <hex level>\|off` | Sets the profile's own light level, for night scenes |
| `altlights on\|off` | The profile's alternative lights |
| `lightframes <n>` | Logs the light pass of `n` frames and reads the targets back (`LightFrameLog`). Do not measure time with it. `MUOC_LIGHT_FRAMES_READBACK=0` skips the readback |
| `lightdiag <n>` | Logs every light offered in `n` frames, and why it was dropped (`LightSlotDiag`) |

An override wins over these commands.
