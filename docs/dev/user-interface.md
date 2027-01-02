# User interface

How gumps, text and the maps are drawn, and how to add a gump that costs nothing while it is open. Loading of gump pictures is in [asset-loading.md](asset-loading.md), the graphics calls below the batcher in [graphics-interface.md](graphics-interface.md), all switches in [settings.md](settings.md), and the `MUOC_*` variables in [developer-tools.md](developer-tools.md).

## How a gump is drawn

`UIManager.Draw` walks all gumps from back to front in every frame. Each control overrides one method:

```csharp
public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
```

It does not draw. It queues `GumpCommand`s into a `RenderLists` (`Game/Scenes/RenderLists.cs`). The base method then walks the visible children on page 0 and on the active page.

There are two lists. Both keep the order in which commands were added:

1. `AddGumpWithAtlas`: sprites. Drawn first.
2. `AddGumpNoAtlas`: text and everything else. Drawn second.

`GumpCommand` is a struct with one kind per sort of draw, so queueing allocates nothing:

| Command | Use |
| --- | --- |
| `Sprite`, `SpriteAt`, `SpriteStretched` | A picture |
| `Tiled` | A picture repeated over an area |
| `Outline` | A rectangle's border |
| `AddGumpNoAtlas(RenderedText, ...)` | Text |
| `Deferred(target, x, y, depth, arg)` | Your own drawing: the target implements `IGumpDeferredDraw` |
| A callback | Old form. A lambda that captures variables allocates in every frame |

`ScissorControl` clips with a `Deferred` command at the start and the end. `ScrollArea` draws its children through a `RenderLists` of its own, inside a clip.

## The UI target

The UI is drawn into its own target, over the world. Most frames have the same UI as the one before, so the draws are recorded and compared (`GameControllerUiCache.cs`, `Batcher2D.Recording.cs`):

- The gumps are walked and recorded in every frame.
- If the recording is the same as the last one, the UI target is left as it is.
- The cursor is drawn over a copy of the UI.

This is always on. A texture upload counts as a change. Code that writes into an existing texture must therefore call `TextureUploads.Changed()`, or the old picture stays on screen.

`MUOC_UI_CACHE_CHECK=1|N` compares the target with a fresh draw every N frames (default 30). `MUOC_UI_CACHE_CHECK_DIR=<dir>` saves the first mismatches as PNG files. `MUOC_UI_CACHE_FORCE=1` treats every frame as changed.

### `ui_gump_dirty`

Default off. It also saves the walk, for simple gumps (`UiGumpRecording.cs`). A gump qualifies when it is a plain `Gump`, not a derived class, and holds only `Label`, `GumpPic`, `Button`, `ResizePic` and plain `Gump` controls. That fits many server gumps. Its recorded draws are used again until its `DrawVersion`, its depth or a texture changes. Other gumps are walked as usual.

A property that changes the picture of one of these controls must call `InvalidateDraw()`. `MUOC_UI_DIRTY_CHECK=1` walks the gump anyway and compares; `UiDirtyTests` covers the controls.

## Writing a gump

1. Create controls and `RenderedText` objects in the constructor or when the data changes, never in `AddToRenderLists` or `Update`.
2. Queue typed commands. For drawing that no command covers, implement `IGumpDeferredDraw` on the control and queue `Deferred(this, ...)`. `MiniMapGump` is an example.
3. Do not use a lambda that captures a local variable or a parameter in `AddToRenderLists`. The compiler creates its object at every call, even when the branch with the lambda does not run.
4. Do not format strings per frame. Keep the last value, and set the text only when it changes.
5. Change state in `Update`, not in the draw. A draw can be recorded and skipped.
6. Take sizes from `TryGetArtSize` and `TryGetSize`. They do not decode the picture.
7. Do not keep a texture across frames without checking it. Atlas pages can be freed.
8. Destroy each `RenderedText` in `Dispose`.

Tests that guard this:

| Test | Fails when |
| --- | --- |
| `GumpClosureGuardTests` | An `AddToRenderLists` has a lambda that captures variables. An exception goes into its `Allowed` list with a reason |
| `RenderListsTests` | Queueing a command allocates |
| `GumpOpenAllocTests` | Opening a common gump allocates much more than before |
| `UiDirtyTests` | A supported control changes its picture without `InvalidateDraw()`, or walking the children allocates |

`GumpCommandSnapshot` in the test project lists the commands that a control queues, for a test of your own gump. In the client, check `alloc/frame` in FrameStats with the gump open.

## Server gumps

A server gump (packets 0xB0 and 0xDD) is a layout string and a list of text lines. `GumpFactory.ServerGump.cs` builds the controls. Three switches change how. All are off by default and read each time a gump opens.

| Switch | On |
| --- | --- |
| `gump_layout_v2` | The layout is read in one pass (`GumpFactory.ServerGumpV2.cs`). Strings are made only for text that a control keeps |
| `gump_layout_cache` | Needs `gump_layout_v2`. The last 32 parsed layouts are kept (`GumpLayoutCache.cs`), so a gump sent again is not parsed again |
| `gump_resend_patch` | Needs `gump_layout_v2`. A gump sent again with the same sender, id and layout keeps its controls (`GumpResendPatch.cs`). Only the text lines that changed are set |

With `gump_resend_patch`, what the player typed, ticked boxes, scroll position, page and focus stay. A text entry whose line changed takes the server's text. The gump is built again when an HTML text becomes empty or was empty.

A reply (0xB1) carries at most 239 characters of each text entry, so typing and pasting in a server gump stop there, or at the smaller limit of `textentrylimited`. A longer text that the server put in a field is shown, and its first 239 characters are sent.

`MUOC_GUMP_LAYOUT_CHECK=1` compares the parsed layout and the controls with the old parser's. `MUOC_GUMP_RESEND_CHECK=1` compares a patched gump with one built from the start.

## Text

`RenderedText` (`Game/GameObjects/RenderedText.cs`) is one piece of text. It computes its layout when `Text` changes, not at each draw. It draws one quad per glyph from the font atlas (`FontGlyphAtlas`). The objects are pooled.

The layout nodes (`MultilinesFontInfo`) are pooled too and go back when the text changes. Do not keep a reference to them. `MUOC_FONT_LAYOUT_CHECK=1` reports a layout that was reused while something still held it.

| Switch | Default | On |
| --- | --- | --- |
| `text_string_cache` | On, read at startup | Short text from packets (up to 64 bytes) that was decoded before gives the same string object (`TextStringCache.cs`). Checker `MUOC_TEXT_CACHE_CHECK=1` |
| `text_quad_cache` | Off, read at each draw | A `RenderedText` keeps the glyph quads of its last draw and uses them until its layout, style, hue or width changes or an atlas page is freed (`TextQuadRun.cs`). Checker `MUOC_TEXT_QUAD_CHECK=1` |

## World map

`Game/UI/Gumps/WorldMapGump*.cs`.

### Tiles

The map is made of tiles of 512 x 512 pixels, built in the background from the pack (`WorldMapTiles/`). `MapTileLayer` picks the tiles and `MapTileStore` builds and keeps them.

- It loads the tiles on screen and one ring around them.
- Zoomed out, it uses averaged levels: 1:2, 1:4 and 1:8.
- The 1:8 tiles of the facet stay loaded and are drawn underneath, so the map is not black while it loads.
- Textures take up to 16 MB for a map of 1000 x 800 pixels, rising to 32 MB at 2560 x 1440. A view that needs more uses the next coarser level.
- A tile that fails leaves the coarser one visible. It is tried again when the wanted tiles change.

Gargoyle characters see other statics, so a change of race builds the tiles again. Nothing is saved on disk: the PNGs in `Data/Client/MapsCache` are from older versions and can be deleted.

The tiles show the season: the graphics of the game view, from `seasonal_graphics`, `classicuo_winter` and `seasons.txt`, as tables made once per season (`SeasonMapLook`). Another season drops the tiles and builds them again. A facet other than the player's shows no season, since the server tells only that of the player's map. With the newer winter art snow depends on the tiles around one, so the land ids along each region's sides are kept (4 KB a region).

A facet whose pack regions are not 64 blocks a side is not shown. This is logged; the converter writes only such regions.

`MapTilePackTests` compares 1:1 tiles of a real pack with ClassicUO's way to draw the map (`WholeFacetImage`). One difference is intended: statics show on land that is never drawn.

### `world_map_ground_textures`

Default on, and read when the map opens. From zoom 2 on, land shows its real texture: 2 x 2 pixels per cell at zoom 2, 4 x 4 at zoom 4, and 8 x 8 at zoom 6 and 8. Statics and land without a texture keep one flat colour. The 1:1 tiles show enlarged until the detailed ones are ready. The detailed tiles count towards the texture limit. The averaged textures (`GroundThumbnails`) stay in memory, about 1 MB for a full install. Off: the 1:1 tiles are enlarged.

### Names

The menu entry "Name style" sets how characters are labelled (`MapNameStyle`, stored in the profile): plate, outline, plate and outline, or classic. `WorldMapLabels` draws them and `WorldMapLabelRoles` decides which part of the map draws which character. Every style except classic draws a character once. Classic can draw one more than once.

### Markers

The player's own markers are in `userMarkers.usr`. Every change is saved at once (`WorldMapGump.Markers.cs`):

- `AddUserMarker` appends a line. If that fails, the marker is not added.
- `ChangeUserMarker` edits or removes a marker and replaces the file as a whole.

If the file could not be read, it is read again before a change, and is not overwritten when that fails too. New code must use these two functions.

Marker icons stay loaded until the client closes. A reload finds new icon files; a changed one needs a restart.

### `worldmap_idle_loop`

Default off: an open map keeps the client loop polling. On: the loop waits for the map's next deadline and polls only while the map loads. See [frame-loop.md](frame-loop.md).

## Minimap

It shows the season as the world map does (`SeasonMapLook`) and is drawn again when that changes. Houses and boats keep their colours. The EA client swaps on its radar in 7.0.118 but not in 7.0.103; here every client version does.

`MiniMapGump` writes the map into the atlas slot of its own gump picture. It does so in `Update`, when the player moved, the facet or a house changed, or the size was switched, and then calls `TextureUploads.Changed()`. The dots for mobiles are drawn over it and blink every 500 ms.
