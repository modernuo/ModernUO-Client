# World render order: decision points

This page maps every place the client decides which world sprite draws in front of another, and the concepts those places share. Its purpose is to keep overlapping rules in agreement: when one rule changes what "a mobile unit" or "a strip" means, the others that use the concept must be checked. Feature details stay in their own docs: [GPU tie order](gpu-tie-order.md), [effect ordering against mobiles](effect-mobile-order.md), [render groups](render-groups.md), [enclosures](render-enclosures.md), [placement patches](render-placement-patches.md), [animation phase](animation-phase.md). Switches and checkers are listed in the [runbook](runbook.md).

Paths below are relative to `src/MUOC.Client/` unless they start with `src/`.

## The base key

Every world sprite sorts by one scalar depth (bigger is nearer). Legacy writes it to the depth buffer and draws with FNA's default `LessEqual` test, so at equal depth the later submission wins. The GPU world packs the same value into an integer key.

`View.CalculateDepthZ` (`Game/GameObjects/Views/View.cs`):

```
depth = (x + y) + (127 + z) * 0.01
```

`x`, `y` start as the object's tile and `z` as its `PriorityZ`. A moving object is sorted on the later tile of its step, chosen by the sign of `ScreenOffset`:

| Offset (screen) | Step | Change |
|---|---|---|
| X > 0, Y == 0 | north-east | `x++` |
| X > 0, Y > 0 | east | `x++`, `z += max(0, (int)offset.Z)` |
| X == 0, Y > 0 | south-east | `x++`, `y++` |
| X < 0, Y > 0 | south | `y++`, `z += max(0, (int)offset.Z)` |
| X < 0, Y == 0 | south-west | `y++` |
| other | north, west, north-west, standing | none |

(The code has a second `X < 0, Y > 0` "West" branch after "South"; it is unreachable.)

### PriorityZ

`Chunk.AddGameObject` (`Game/Map/Chunk.cs`) sets `GameObject.PriorityZ` once, when the object enters a tile. It starts at `obj.Z`:

| Object | PriorityZ | Insert state |
|---|---|---|
| `Land`, flat | `z - 2` | 0 |
| `Land`, stretched | `AverageZ - 2` | 0 |
| `Mobile` | `z + 1` | -1 |
| `Item`, corpse | `z + 1` | -1 |
| `Item`, multi | tiledata rules below, using `MultiGraphic` | -1 |
| `Item`, other | tiledata rules below | -1 |
| `GameEffect` | `z + 2` | -1 |
| `Multi`, `CHMOF_GENERIC_INTERNAL` | `z - 1` (no tiledata rules) | 1 |
| `Multi`, `CHMOF_PREVIEW` | `z + 1`, then tiledata rules | 2 |
| `Multi`, other | tiledata rules | 1 |
| `Static` | tiledata rules | -1 |

Tiledata rules (the `default` case): `Background` -1, `Height != 0` +1, `MultiMovable` +1.

The GPU bake repeats this for land and statics in `BakeJob.Run` (`src/Uo.Render/ChunkBaker.cs`): land `pz = z - 2`, stretched land `avg - 2` with the same `AverageZ` choice as `Land`, statics the three tiledata rules.

### Per-type offsets on the base key

| Sprite | Depth | Where |
|---|---|---|
| Land, statics, multis, items (art), effects (art and lightning) | `CalculateDepthZ() + 0.5` | `ChunkMesh.TryAddStaticLike`, `LandView.Draw`, `View.DrawStatic`, `View.DrawStaticAnimated`, `ItemSpriteExtract`, `EffectSpriteExtract.Select` |
| Transparent custom-house piece (`CHMOF_TRANSPARENT`) | `- 0.01` before the `+ 0.5` | `MultiView.Draw`, mirrored in `EffectMobileFrame.MultiDraw` |
| Static shadow (trees, foliage, rocks) | `+ 0.25` | `View.DrawStaticAnimated` |
| Effect with a live source (not lightning, not drag) | source's `CalculateDepthZ() + 1`, then `+ 0.5` | `EffectSpriteInput.Gather` (`SourceDepth`), `EffectSpriteExtract.Select` |
| Mobile strip `i` | `depth + 1 + add`, `add = 2i` before rules | `MobileSpriteExtract.DepthOf` (kind 1) |
| Mobile shadow | `depth` (kind 0); kind 1 with `add` from `mobile_wall_order` | `MobileSpriteExtract.Layer` |
| Seated mobile | `depth + 1` (one record, add 0) | `MobileSpriteExtract.Layer` |
| Corpse strip `i` | `depth + 1 + 2i` | `ItemSpriteExtract.CorpseLayer` |
| Authored pose slice (mobile or corpse) | `depth + 1 + (DepthOffset100 + HeightZ) / 100` | `RenderProfileGeometry.DepthAdd` |

### GPU keys

Dynamic sprites convert the scalar with `GpuDepthKey.FromD(round(depth * 100) - 50, objX, rank)`. The `- 50` removes the `+ 0.5` so the result matches the baked key `D = 100 (x + y) + 127 + PriorityZ`.

- Compatibility (default): `BakeJob.DepthKeyD` packs `((D + 300) * 16 + (x & 15)) * 8 + rank`. Ranks: baked land and statics 0-7 by insertion order within (tile, PriorityZ); items and corpses 6; mobiles 7; effects 7. Shadows take `key - 1` (`TieDepth.Shadow`). Ordinary GPU effects are promoted to the top of their primary lane (`TieDepth.Promote`, option A), so they win equal-primary ties.
- Explicit (`gpu_tie_order_explicit`): the key is `D` alone (`TieDepth.Encode`), and ties are resolved by a winner ID and `LegacyTieKey` stages. See [GPU tie order](gpu-tie-order.md).

## Decision points

Listed in order of application: each row runs on the output of the rows above it.

| # | Decision | Orders | File and member | Switch | Renderers |
|---|---|---|---|---|---|
| 1 | PriorityZ | all objects on one tile | `Game/Map/Chunk.cs` `Chunk.AddGameObject`; bake mirror `src/Uo.Render/ChunkBaker.cs` `BakeJob.Run` | always | both |
| 2 | Tile list order | equal PriorityZ on one tile: rank (land 0, state-1 multi 1, else 2), then insertion stamp | `Game/Map/TileOrder.cs` `TileOrder.Key`, `TileOrder.Rank`; `Game/Map/DynamicTileIndex.cs` `DynamicTileIndex.KeyOf`, `TileWalk` | always | both (Legacy submission order; GPU baked rank) |
| 3 | Walk | submission order across tiles: chunk X, chunk Y, cell x, cell y | `Game/Scenes/GameScene.cs` `FillGameObjectListCore`; `Game/Scenes/GameSceneDrawingSorting.cs` `AddTileToRenderListCore` | always (`walk_maxz_continue` changes what is cut, not order) | Legacy tie; GPU dynamic capture |
| 4 | Pass routing | which list a sprite is submitted in: mesh land, flat land, stretched land, mesh statics, statics list, animations, transparent opaque bodies, effects, transparent | `Game/Scenes/RenderLists.cs` `RenderLists.Add`, `DrawRenderLists`, `DrawWorldEffectsAndTransparency`; `src/Uo.Render/TieOrder.cs` `LegacyTieStage` | always | Legacy; GPU explicit mirrors it as stages |
| 5 | Base key and step bump | every sprite against every other | `Game/GameObjects/Views/View.cs` `View.CalculateDepthZ` | always | both |
| 6 | Per-type offsets | art vs mobile strips vs shadows (table above) | see table | always | both |
| 7 | Strip split | the rows of a mobile or corpse layer: upper strip `+1`, lower `+3` | `Game/Ecs/AnimationRules.cs` `AnimationRules.Strips`; `Game/Ecs/ItemSpriteExtract.cs` `CorpseLayer` | always | both |
| 8 | Submerged strips | mobile under a wet surface on its tile: every strip add 0 | `Game/Scenes/WetSurfaceDepth.cs` `KeySubmerged`; `MobileSpriteExtract.StripAdd` | `wet_surface_depth` (key mode) | both |
| 9 | Wall caps | mobile strips and shadow against statics, multi pieces and ground items around it | `Game/Scenes/MobileWallOrder.cs` `Resolve`, `CapAdd`, `FloorAdd`, `OverheadSplit`, `ShadowAdd`; `MobileSpriteExtract.WallRule`, `OverheadRows` | `mobile_wall_order` | both |
| 10 | Near rows | lower strip of a mobile against a mobile one diagonal ahead | `Game/Scenes/MobileStripOrder.cs` `NearRows`, `NearAdd`; `MobileSpriteExtract.Layer` | `mobile_strip_order` | both |
| 11 | Shadow lane | shadow against its own body and equal-key sprites | `src/Uo.Render/TieOrder.cs` `TieDepth.Shadow`, `TieDepth.AcceptAlpha`; `src/Uo.Render/Shaders/sprite.hlsl` (`MODE_SHADOW`, tie discard) | always | GPU (Legacy: shadow is simply a lower depth) |
| 12 | Effect against mobile | effect vs the strips of a mobile unit it meets, side from tile geometry, guarded by scenery and the land floor | `Game/Scenes/EffectMobileOrder.cs` `Resolve`; `Game/Scenes/EffectMobileFrame.cs` `AddMobile`, `CollectScenery`; `Game/Scenes/EffectConflictIndex.cs` | `effect_mobile_order` | both |
| 13 | Key encoding | equal primary D | `Game/Scenes/GpuDepthKey.cs` `GpuDepthKey.FromD`; `src/Uo.Render/ChunkBaker.cs` `BakeJob.DepthKeyD`; `src/Uo.Render/TieOrder.cs` `TieDepth` | compatibility always; explicit with `gpu_tie_order_explicit` | GPU |
| 14 | Land surface | land against any sprite, per pixel, independent of the key | `Game/Scenes/LandSurfaceClip.cs` `Anchor`, `ShadowCasterAnchor`; `src/Uo.Render/LandSurface.cs` `AnchorQ`, `Visible` | `land_surface_clip` | GPU; Legacy only on the SDLGPU backend |
| 15 | Geometric depth | replaces the key with per-pixel depth by shape class | `Game/Scenes/DepthModel.cs`; `src/Uo.Render/Shaders/sprite.hlsl` `PSMainGeo` | `depth_model` (stopped, keep off) | both |
| 16 | Picking | which object under the cursor is selected | `GameSceneDrawingSorting.cs` `PushToRenderQueue`, `ProcessStaticLikeTail`, `TrySelectObject` through `Game/Scenes/PickDrawnOrder.cs` `Takes`: bare `CalculateDepthZ() >= prev` off; on, the drawn depth at the cursor (`DrawnDepth`, `AtPoint`) from the mobile and item extracts' select records (`MobileSpriteExtract.SelectForPick`), `EffectMobileFrame.MultiDraw` for multi pieces, `+ 0.5` for land and statics | `pick_drawn_order` | both |

Order inside the mobile extract (rows 7-10): `AnimationRules.Strips` splits the layer; `StripAdd` returns 0 when submerged (row 8 wins, row 9 is skipped); otherwise `WallRule` raises the add over stairs (`FloorAdd`) and then caps it (`CapAdd`). For strip 0, `OverheadRows` may split the strip under a piece overhead. For strips `i >= 1`, `mobile_strip_order` computes the near rows' add as `StripAdd(i, ..., NearAdd)`, so the wall rule caps the near add too. The extract records `Kind` and `Add` per instance in `MobileFrameCache`; replays apply the current base depth to them (`MobileSpriteExtract.RebuildAbs`).

Row 12 reads the finished output of rows 5-11: `EffectMobileFrame` collects the drawn records (or GPU instances) of every listed mobile, then moves the effect's depth. Row 14 runs on top of whatever key the sprite has. Row 15 disables rows 8 (key mode), 9, 12, 13 explicit and 14, see below.

Render groups and enclosures (`RenderGroupRelations`) only keep grouped pieces off the static mesh and feed wall continuity seeds into row 9; live enclosure ordering keeps the original behaviour ([enclosures](render-enclosures.md)).

## Shared concepts

### Mobile unit

What belongs to one mobile when a rule treats it as a whole.

| Rule | Members | Shadow |
|---|---|---|
| Wall caps (`MobileSpriteExtract` `_spanLo`/`_spanHi`, measured with `_measure`) | mount, rider, equipment: one column span for all non-shadow layers | own columns `[x, x + w + h / 2)`, own cap (`ShadowAdd`) |
| Near rows (`MobileStripOrder.NearRows` with `_geoAnchorY`) | per layer, but every layer uses the one composite anchor | not split |
| Effect order (`EffectMobileFrame.CollectLegacy`, `CollectGpu`, `Collect`) | every non-shadow record with the mobile's serial as owner, seated sections included | excluded |
| `depth_model` (`DynamicSprite.GeoAx`/`GeoAy`) | mount, rider, equipment around one anchor | n/a |
| Corpse (`ItemSpriteExtract.CorpseLayer`) | body and worn layers | n/a |

Corpses are not a unit for effect order: `EffectMobileFrame.CollectScenery` adds them as scenery (owner 0), and no mobile rule (rows 8-10) touches them.

### Strip indices and adds

- `AnimationRules.Strips(h, centerY, mountOffset)`: split row `value = max(1, h + centerY - mountOffset)`; strip 0 is rows `[0, value)`, strip 1 the rest, later strips are empty. Add `2i`. Strip 0 is "the upper strip", `i >= 1` "below the anchor".
- `ItemSpriteExtract.CorpseLayer` has its own copy with `value = max(1, h + centerY)` (no mount offset) and the same `+ 1 + 2i`.
- Authored slices (`PoseVisualFields.SliceProfile`) pick `i = DepthOffset100 <= 0 ? 0 : 1` and add `(DepthOffset100 + HeightZ) / 100`, not `2i`. The wall rule applies (`StripAdd`); near rows and the overhead split do not.
- Seated: one record, add 0, no wall rule, no near rows.
- Submerged: every add 0.
- Effect order does not use indices: it reads each piece's final depth.

### Near rows

Only `mobile_strip_order` uses them: `NearRows(top, h, anchorY) = clamp(anchorY + Band - top, 0, h)` with `Band = 25` and `anchorY` the composite anchor row. Those rows take `NearAdd = 0.75` instead of `2`. The proof checker (`Diagnostics/Order/OrderLogicalProofCheck.cs`) recognises them by that add.

### Anchor

| Name | Value | Used by |
|---|---|---|
| Composite anchor | `MobileSpriteExtract.GeoAnchor`: `(posX + OffsetX + 22, posY - 3 + OffsetY + 22)`, plus `SitX/SitY` when sitting and not mounted; not moved by the rider seat | near rows, `depth_model`, effect conflict ranking (`EffectOrderPiece.ScreenAnchor`) |
| Effect order anchor | `CalculateDepthZ() + 1` (the upper strip's depth) | `EffectMobileOrder.Resolve` (`front` test) |
| Effect screen anchor | `(x + 22, y + 22)` of the effect | `EffectConflictIndex.SortCandidates` |
| Wall reference | `_wallRefX = posX + 22 + Du * 22`, `_wallRefY = posY + 22 + Dv * 22`: centre of the depth tile, no step offset, no `-3` | `MobileWallOrder` columns and rows |
| Land clip anchor | `X + Y + 1 + ScreenOffset.Y / 22` (continuous) | `LandSurfaceClip.Anchor`; shadows use the caster's (`ShadowCasterAnchor`) |

### Tile ahead, side and behind

| Rule | Mobile's tile | Tiles read |
|---|---|---|
| Base key | depth tile: later tile for S/E steps (`CalculateDepthZ`) | none |
| Wall caps | depth tile (`MobileWallOrder.DepthTile`) and step tile (`StepTile`) | ahead of each: (1,0), (0,1), (1,1), (2,0), (0,2) (`ScanAt`), wall segments up to `SegmentReach = 3` along the line; sides (x-1, y+1) and (x+1, y-1) (`ScanSides`); overhead on the own diagonal (`ScanOverhead`); 12 tiles behind for the shadow (`ScanBehind`) |
| Near rows | none: assumes land and statics one diagonal ahead are at most `+0.5 + 0.03` and a mobile there at `+1` | none |
| Submerged | the mobile's `X`/`Y` (`KeySubmerged`) | own tile list only |
| Effect order | the mobile's tile diagonal (`x + y`) against the effect's: ahead is in front, behind is behind, same diagonal compares the effect depth with the anchor | strips whose bounds meet the effect's (tight overlap); land of the effect's own tile and the two tiles one diagonal ahead (land floor) |
| `MUOC_CLIP_ORDER_CHECK` | standing mobiles only | radius 2 |

### Floor vs cover

| Rule | Covers the mobile | Floor (does not cover) |
|---|---|---|
| Wall caps (`MobileWallOrder.AddPiece`) | Static, multi piece or ground item with `coverTop > coverBase` and `coverTop > standTop`, not `Climbable`; `coverTop`/`coverBase` from `StaticClipResolver.Resolve` (authored clip heights when present) | flat, at or under `StandTop`, or climbable (stairs within `Pathfinder.ClimbLimit`, surfaces by `WalkableTop`); stair pieces under a mobile on stairs become `Floor` and raise the strips |
| Overhead (`ScanOverhead`) | bottom z at or above `mz + PersonHeight` (16) | - |
| Submerged (`WetSurfaceDepth.WetSurfaceAbove`) | wet static with `z + Height > z`, or wet land with `z > z` | everything else |
| PriorityZ | tiledata `Background` -1, `Height != 0` +1 | - |
| Walk max-Z (`CalculateObjectHeight`) | zero-height non-background non-surface counts as height 10; bridges half height | - |

### Tie

| Where | Equal keys resolve by |
|---|---|
| Legacy | `LessEqual`: later submission wins (pass, then walk order, then tile list order) |
| GPU compatibility | packed low bits: `x & 15`, then rank; effects promoted; shadows `key - 1` |
| GPU explicit | full X, ordinal and `LegacyTieKey` stage; winner ID; own-body shadow loses (`TieDepth.AcceptAlpha`) |
| Effect order, Legacy | `effect.Depth >= piece.Depth` (inclusive); the mobile wins equal anchors |
| Effect order, GPU | packed key ±1 from the unit's endpoint (`TieDepth.PrimaryStep`) |
| Wall caps | an add that puts the strip at `D - 1` of the lowest covering piece (`(D + 49) / 100 - (depth + 1)`), or `D + 1` over a floor |

One "quantum" is `0.01` in Legacy and one primary D step in the GPU key, except that effect order on the compatibility key steps one packed key, which can stay inside the same primary D.

### Land key

Land's key is `100 (x + y) + 127 + z - 2` (stretched: `AverageZ - 2`) in both `Chunk.AddGameObject` and `BakeJob.Run`. Other rules hard-code its position instead of reading it:

- `MobileStripOrder.NearAdd = 0.75`: above land and statics one diagonal ahead.
- `MobileWallOrder.OverheadMinAdd = -0.49` and `SideMinAdd = -0.52`: above the own tile's floor and land.
- `MobileWallOrder.ShadowMinAdd = -1.51`: above land and background one diagonal behind.
- `EffectMobileFrame.CollectScenery`: land enters as scenery at `CalculateDepthZ() + 0.5` with `LandBounds`.
- `land_surface_clip` does not use the key at all: land is a q-surface compared with `LandSurface.AnchorQ`.

### Drift list

Places where two rules compute the same concept differently:

1. Mobile tile mid-step. The base key and wall caps use the later tile for S/E steps (`CalculateDepthZ`, `MobileWallOrder.DepthTile`); `WetSurfaceDepth.KeySubmerged` uses `m.X`/`m.Y`; `LandSurfaceClip.Anchor` interpolates with `ScreenOffset.Y`; near rows follow the sprite (`OffsetY` in the composite anchor). `MobileWallOrder.DepthTile` also omits the `z += offset.Z` bump that `CalculateDepthZ` adds for E and S steps.
2. Row origin. Near rows count from the composite anchor (`posY - 3 + OffsetY + 22`); wall caps count from the depth tile centre (`_wallRefY`, no offset, no `-3`).
3. Mobile unit and the shadow. Wall caps give the shadow its own columns and cap; effect order and the composite span exclude it; GPU compatibility puts it one packed key under its body.
4. Corpses. Same `+ 1 + 2i` strips as mobiles through a separate copy of the split (`ItemSpriteExtract.CorpseLayer`, no mount offset), but no wall caps, near rows or submerged rule, rank 6 instead of 7, and effect order treats them as scenery.
5. Strip indices outside `AnimationRules.Strips`: authored slices map to index 0/1 by sign of `DepthOffset100` and skip near rows and the overhead split; seated bodies skip every strip rule.
6. Floor vs cover. Wall caps use clip profiles, `StandTop` and climbability; the submerged rule uses raw tiledata `z + Height`; PriorityZ uses `Background`/`Height`; the walk uses the height-10 rule.
7. Tie lane. Legacy breaks equal depth by walk order (chunk X, then cell x), so tile x = 16 beats x = 15; the compatibility key compares `x & 15`, so x = 15 beats x = 16 at a 16-tile boundary. Mobiles use their logical `Position.X` for the lane while their D uses the depth tile.
8. One quantum. Legacy `0.01`; GPU primary D; effect order on the compatibility key ±1 packed key.
9. Land key position is hard-coded in `NearAdd`, `OverheadMinAdd`, `SideMinAdd` and `ShadowMinAdd` rather than read from the land rule.
10. Fixed: `MUOC_CLIP_ORDER_CHECK` (`ClipOrderCheck.Layer`) reads the rows and adds the mobile extract emitted for each layer (`MobileSpriteExtract.Write` collects them), so near rows, the overhead split, authored slices and the seated record (on the rows its sections draw; columns are the frame's, without the sections' 8 px shift) are checked as drawn. Before, it recomputed `StripAdd(i)` per strip. The check still arms only outside selects (`!_selectOnly`, unchanged): the Legacy draw goes through `SelectOrder` (a select), so it samples only Gpu frames.
11. Fixed with `pick_drawn_order` on (default off): picking compares the drawn depth at the cursor from the same extract records the draw makes (`PickDrawnOrder`; the walk's current winner keeps its depth); off, it still compares bare `CalculateDepthZ()`, so it can choose a different object than the one drawn in front (a mobile's `+ 1` strips vs a static's `+ 0.5`). Not mirrored: GPU equal-key ties (compatibility lane bits and ranks, explicit stages); `effect_mobile_order` moves (effects are never picked); `land_surface_clip` (sprite pixels hidden under land are still picked); `depth_model` per-pixel depth (stopped, off); the Legacy look hold (`SelectOrder` replays a held previous look or waits at first sight while `SelectForPick` selects the current look, so for those frames the pick reads the new look's strips). The pick's selects also feed developer checkers that observe selects (`RenderPoseCheck`, `MobileWallOrder.Check` and the like), so their counts include them.

## Order switches in detail

**`mobile_wall_order`.** Depth key mode only (`depth_model` off). A mobile's strips below its anchor row (feet, robe hem, hooves, a large body's legs) are capped one key below an object in front of it (one or two diagonals ahead, and while stepping, ahead of the tile it leaves): any static, multi piece or ground item over the strip's columns, unless it is flat (height 0), its top is at or under the mobile's Z, or the mobile could step onto it (the pathfinder's climb limit: first stair steps, altar blocks). Walls and doors count with the half of their art in front of the mobile and continue along their line as one segment. The upper strip's rows under a piece overhead on the mobile's own diagonal (bottom at or over Z + 16) drop behind it; shadows lose to every piece with height they overlap, behind the mobile too, but stay over the floors they lie on; a mobile standing on a staircase is drawn over the stair pieces it overlaps; the part of a sprite hanging over a side tile is covered by the pieces in front of that tile; all layers of a mobile share one cap. A mobile's scan is kept while its tile, step and the chunks' per-tile cap summaries are unchanged, and skipped when those summaries show nothing around it.

**`mobile_strip_order`.** Depth key mode. A mobile's strip below its anchor row is split at the standing tile's bottom vertex (25 px under the anchor): the rows above it take + 0.75 instead of + 2, so they draw under a mobile one diagonal ahead (a horse's hooves no longer show through a player standing south or east of it) and still over the land and statics there; the rows further down keep + 2 (the land two diagonals ahead). `mobile_wall_order` caps and raises the near rows as the strip. No scan; an extra instance only for a layer whose lower strip crosses the split.

**`pick_drawn_order`.** Of two objects under the cursor, the one drawn in front is selected: the walk's pick compares their drawn depth at the cursor (a mobile's and an item's strips and adds from the records their extract's select makes for the draw, with the frame cache's wall scan, submerged and chair inputs; a multi piece's transparent - 0.01; land and statics + 0.5) instead of the bare base key, which picked a static one diagonal ahead over the mobile legs drawn in front of it. Equal depths keep the walk's later object.

**`stable_tie_order`.** Equal depth is decided by the objects alone. (1) See-through sprites against opaque ones: the rule that late opaque bodies go first and a see-through sprite wins an equal depth applied only in a frame with an effect in it, so an effect anywhere in view changed unrelated objects (GPU: `LateOpaqueFirst`; Compatibility: the order of its transparent list). With the switch on it applies in every frame. (2) Items of one tile with equal PriorityZ were ordered by arrival, which depends on the server's sending order and on walking out of range and back. With the switch on, floors come first (Background, Surface and NoShoot in tiledata), then other flat Background pieces of height 0 (symbols, most rugs), each by serial, then the rest by arrival, so the item dropped last stays on top. Map statics and multis are not changed. The order is part of the stamp given when an item is placed (`Game/Scenes/StableTieOrder.cs`), so an item that lies there keeps its old order until it is placed again. Known gaps, for metadata: about 680 floor pieces lack NoShoot (the Virtue and Medusa floors) and count as flat pieces; some mats and carpets have it and count as floors.

**`walk_maxz_continue`.** The world walk skips only an object over its max Z instead of ending the tile's walk there. The tile list is in PriorityZ order, not PriorityZ plus height, so the old rule dropped lower objects after a tall one.

**`wet_surface_depth`.** A mobile under a water surface (a wet static above its Z on its tile) is drawn submerged. With `depth_model`, wet flats drop 0.1 tile sums instead of 1.5, so the waterline is at the true height; without it, the mobile's strips all take +1, so no feet float under the cut.

**`depth_model`.** Per-pixel geometric depth by shape class instead of one depth key per sprite, so feet and large bodies stop going through walls. Both renderers.

## Known interactions and conflicts

- **Effect pushed behind a mobile drops below the land ahead (F8, fixed by the land floor).** `EffectMobileOrder.Resolve` moves a "behind" effect to one quantum under the lowest strip it meets. The scenery guard only checks scenery whose depth is within one quantum of a strip depth (`EffectMobileFrame.Boundary`), so land whose key lies between the effect's old and new depth was not considered and the effect could end up under the land tile ahead (a V-shaped bottom). The land floor now keeps the original depth when the move would lower the effect below land it passed on its own tile or the two tiles one diagonal ahead (`LandFloorBlocked`, counted as clamp-blocked, `land_crossings` in `[order-check]`). Statics between the two depths are still only covered by the one-quantum scenery guard. Wall caps and mid-step `MinAdd` lower the lowest strip and make the attempted drop larger.
- **Thin plank counted as furniture on the side line.** `MobileWallOrder.ScanSides` skips walls and doors on the side tiles, but any other piece with height that is not flat, climbable or under `StandTop` counts over its whole diamond (clipped to the overhang) and caps every strip it overlaps, the upper one included (down to `SideMinAdd`). A thin plank without the `Wall` flag is treated as furniture and cuts the head or chest.
- **`land_surface_clip` refuses the explicit tie key (option B).** `GpuDepthKey.On` is false whenever `LandSurfaceClip.Requested`, and `GpuDepthKey.FrameScope` reads the request, not the effective state. Requesting land clip therefore drops `gpu_tie_order_explicit` back to the compatibility key even when land clip itself is inactive (MSAA, unvalidated Legacy backend, allocation failure).
- **`depth_model` disables key-mode rules.** With it on: `MobileWallOrder.Rule` is false; `EffectMobileFrame.Needed` is false (no effect order and no `MUOC_ORDER_CHECK` collection); `WetSurfaceDepth.KeySubmerged` returns false (the geometric wet drop applies instead); `GpuDepthKey.On` is false; `LandSurface.InactiveReason` returns `depth_model`. `mobile_strip_order` has no gate of its own: the extract still splits the near rows, but `PSMainGeo` writes geometric depth for those sprites. `depth_model` is stopped; keep it off.
- **Submerged wins over wall caps.** `StripAdd` returns 0 before `WallRule`; `OverheadRows` and near rows are skipped too.
- **Wall caps act on near rows.** The near add `0.75` goes through `WallRule`, so a covering piece can lower it further; `MUOC_MOBILE_STRIP_CHECK` passes `wallMoved` to allow that.
- **Order checker allowances.** `OrderLogicalFrameCheck` (`Diagnostics/Order/OrderLogicalFrameCheck.cs`, `OrderLogicalProofCheck.cs`) excuses a split only when it is the one `mobile_wall_order` (`OrderAllowance.MobileWall`) or `mobile_strip_order` (`OrderAllowance.MobileStrip`) makes (`OrderAllowance` in `Diagnostics/Order/OrderLogicalRules.cs`). There is no general mobile exemption; a new rule that splits on purpose needs its own allowance.

## Checklist for changing order

1. Find your row in the decision table. Re-check every row below it (they consume its output) and every concept table row that names your file.
2. If you change what a strip, unit, anchor, tile or floor/cover means, update every rule in that concept's table, or add the difference to the drift list here.
3. If you change adds or depths recorded by the mobile extract, make the switch part of the `MobileFrameCache` select key (as `Strip`, `Submerged` and the wall scan version are), so recorded looks are not replayed with the other recipe.
4. Keep Legacy and GPU in step: the scalar (`DepthOf`, `+ 0.5`) and the key (`round(d * 100) - 50`, `GpuDepthKey.FromD`) must agree, and `BakeJob.Run` must mirror any PriorityZ change.
5. Gate on `DepthModel.On` explicitly, and decide whether the rule is valid with `land_surface_clip` and `gpu_tie_order_explicit`.
6. Run the checkers (developer builds):

| Checker | Covers |
|---|---|
| `MUOC_ORDER_CHECK=1` (aliases `MUOC_EFFECT_MOBILE_CHECK`, `MUOC_EFFECT_SPLIT_DETECT`) | logical order invariant: mobile strips vs effects, wide statics, house parts, item stacks, renderer parity |
| `MUOC_TILE_ORDER_CHECK=1` | tile lists and dynamic index against `TileOrder.Key` |
| `MUOC_TIEKEY_CHECK=1` | GPU tie precedence against Legacy order fields |
| `MUOC_MOBILE_WALL_ORDER_CHECK=1`, `MUOC_MOBILE_WALL_ORDER_CACHE_CHECK=1` | strips the wall rule moves; kept scans against a fresh scan |
| `MUOC_MOBILE_STRIP_CHECK=1` | near-row adds against the old add |
| `MUOC_PICK_ORDER_CHECK=1` | final picks of the bare-key and drawn-depth chains, once per walk |
| `MUOC_WET_DEPTH_CHECK=1` | mobiles under a wet surface and the rule each got |
| `MUOC_CLIP_ORDER_CHECK=1` | key order vs geometric order around standing mobiles |
| `MUOC_LAND_CLIP_CHECK` | land clip submission and batch state |
| `MUOC_RENDER_GROUP_ORDER_CHECK=1` | enclosure content vs face |
| `MUOC_WALK_MAXZ_CHECK=1` | objects behind the walk's max-Z cut |

7. Run the order unit tests in `tests/MUOC.UnitTests`: `Game/Scenes/MobileWallOrderTests*.cs`, `Ecs/DynamicSpriteTests.StripOrder.cs`, `Game/Scenes/EffectMobile*Tests.cs`, `Game/Scenes/GpuLegacyDepthParityTests.cs` and `GpuTieOrderMatrixTests.cs`, `Game/Map/TileOrderTests.cs`, `Game/Scenes/LandSurfaceTests.cs`, `Game/Scenes/OrderInvariantTests.cs`, `Game/Scenes/OrderLogical*Tests.cs`. Then build and test both `MuocDevTools` variants.
