# Test scenarios

Short tests that anyone can do while playing. Pick one that fits your time, do the steps, and report with the [form](README.md#6-report). Use the scenario's number, for example "D1, GPU renderer: feet over the wall at ...".

- **No switches needed.** Every scenario is useful with the default settings. The switches listed under *Try* are optional; [switches.md](switches.md) says how to change one and what it does.
- **Compare.** If something looks wrong, do the same steps with the switch off, or with the other renderer (Options > Video). Say in the report which of the two was right.
- **Place matters.** Give facet and coordinates (`[where` on a ModernUO shard), the direction you faced and the zoom.

| If you have | Do |
|---|---|
| 5 minutes | [B2](#b2-the-short-tour) |
| 15 minutes | B2, then one scenario from the part you care about |
| A second person | [D2](#d2-mounts-and-crowds), [D3](#d3-spells-around-people), [M1](#m1-following-someone), [M2](#m2-the-edge-of-your-view) |
| A long evening of normal play | [L4](#l4-a-long-session) |
| AMD, Intel, Linux or a Mac | The [hardware runs](README.md#which-runs-to-do), with B2 in each |
| Two monitors | [W2](#w2-two-monitors) |

## Basics

### B1. First start

1. Follow [the start page](README.md) from the download to the first login, on a computer that never had this client.
2. Write down every step that was unclear, failed or needed something the page does not mention.

**Good:** you reach the game with only what the page says. **Wrong:** a missing tool, a command that fails, a message you do not understand.

### B2. The short tour

The basic test, about ten minutes. Use it for each hardware run, and do it in the same order each time.

1. Log in. Walk and run through a busy town. Zoom in and out.
2. Visit a place with many players or creatures.
3. Go into a house and a dungeon. Look at a lit town at night.
4. Open your paperdoll, backpack, the world map and a crafting or vendor menu. Type in chat.
5. Resize the window, maximize it, go to borderless and back, Alt+Tab away for a minute.
6. Listen: footsteps, spells, music, the volume sliders.
7. Close the client with the X and start it again.

**Good:** nothing stands out, and the window comes back at the same size and place. **Wrong:** missing or wrongly coloured pictures, flicker while you walk, black areas, a cursor that lags, stutter, sound that crackles or stops.

### B3. GPU and Compatibility side by side

1. Choose GPU in Options > Video, restart, and take screenshots at five places: a town, a forest, a coast, inside a house, a dungeon.
2. Choose Compatibility, restart, and take the same five from the same spots, direction and zoom.
3. Compare the pairs.

**Good:** the same picture. **Wrong:** something in front in one and behind in the other, a missing piece, another colour, shadow or light. **Try:** `gpu_shadow_source_parity` if shadows differ.

## Drawing

### D1. Walls, doors and stairs

1. Walk close along the outside and inside of a house wall, on all four sides.
2. Stand in an open doorway, then beside the open door.
3. Go up and down stairs, and stop on single steps.
4. Repeat mounted, and in a robe. If you can, look at a large creature (dragon, ogre) beside a wall.

**Good:** what is behind the wall is hidden by it, all else is whole. **Wrong:** feet, a robe or hooves drawn on the front of the wall; a body or head cut off where nothing is in front of it; feet that disappear into stairs. **Try:** `mobile_wall_order`.

### D2. Mounts and crowds

1. Stand directly south, then east, of a horse with a rider, then of a pack animal.
2. Stand in a crowd, at a bank for example. Turn and step around in it.

**Good:** the one in front covers the one behind. **Wrong:** legs that show through a person in front, equipment on the wrong body, people that flicker in front of each other. **Try:** `mobile_strip_order`.

### D3. Spells around people

1. Cast fields, explosions and summons beside, on and behind a standing player. Do it again with a mounted one.
2. Watch bolts and arrows that pass people and walls.
3. Repeat beside a hill or a slope.

**Good:** an effect is wholly in front of a body or wholly behind it. **Wrong:** an effect that cuts a body in two, that loses its lower part, has the wrong colour or goes to the wrong target. **Try:** `effect_mobile_order`.

### D4. Hills and water

1. Walk behind a hill, up its slope and over the top. Look at trees, walls and people behind it.
2. Walk into shallow water, a swamp and along a shore. Look at a boat on the water.

**Good:** the hill hides what is behind it, and a body in water ends at the water line. **Wrong:** things that shine through the ground, floating feet, seams or holes in the land. **Try:** `land_surface_clip` or `wet_surface_depth`, one at a time.

### D5. Roofs and upper floors

1. Enter a house with several floors. Go up floor by floor.
2. Walk in and out under the roof a few times. Do it in a dungeon with several levels too.

**Good:** roof and upper floors fade out when you are below them and come back when you leave. **Wrong:** missing floor pieces or items, a roof that stays, parts that fade at another moment than their neighbours. **Try:** `walk_maxz_continue`.

### D6. Circle of transparency

1. Turn it on in the options. Test the types Full and Gradient, with a small and a large radius.
2. Walk behind walls and trees, along a long wall, and inside a house.
3. Stand beside a raised house floor with an item under it. Click the item, then the bare floor.
4. Turn on "Also see through the floor you stand on" and stand on that floor.

**Good:** what hides you becomes see-through, evenly with Gradient. Floors stay faint, and what lies under them shows and can be clicked. **Wrong:** pieces at the edge of the circle that jump, flicker or stay solid, a light that shines where its wall is hidden.

### D7. Click what you see

1. Move the mouse over a person who stands in front of a wall, a tree or another person. Look at what is highlighted, then click or double-click.
2. Do the same with items lying on each other, and with items on a table.

**Good:** you get the thing you see in front. **Wrong:** the one behind is chosen, or nothing. **Try:** `pick_drawn_order`.

### D8. Edges of the screen

1. Walk through a forest and a town and look only at the edges of the game view.
2. Repeat zoomed in and zoomed out, and in a small and a large window.

**Good:** trees, roofs and people slide into view. **Wrong:** they pop in or out at the edge, or are cut. **Try:** the High preset, or `view_margin`; then `view_margin_walk`, `view_margin_cull` and `view_margin_body` with it.

### D9. Lights at night

1. Go to a town at night, without a night sight spell and with the light level option off.
2. Walk past houses with lit windows, street lamps, candles and a forge. Look at them through walls and from both sides.
3. Go inside, with the circle of transparency on.
4. Zoom out in a large city.

**Good:** lights stay where their lamp is and move with the world. **Wrong:** a window that glows through a wall in front of it, a glow that floats in the air, lights that flash, trail behind while you walk or vanish near you. **Try:** `light_occlusion`, `light_alpha_fade`, `light_range`; the Medium and Low presets.

### D10. A pack with drawing facts

Only with a pack that has a `render` folder.

1. Turn on `render_metadata`, then also `render_group_metadata`.
2. Walk through houses, look at furniture, doors, fences, plants and mounted people, from all sides.

**Good:** the same as before, or better. **Wrong:** a piece that was right before and is wrong now. Tell us the item's number if you can (`[props` on it, or the name).

## Movement

### M1. Following someone

1. Follow another player for a few minutes: walking, running, mounted, with many turns and stops.
2. Watch a pet that follows you, and an escort or another slow walker.
3. If your connection has lag, do it at a busy time too.

**Good:** even steps at the right speed. **Wrong:** jumps, sliding feet, stop and go on a straight way, someone who runs too fast to catch up. **Try:** `step_drain`; then `step_pace_slow` with it for slow walkers.

### M2. The edge of your view

1. Stand still while a second person walks along the edge of your view range, in and out.
2. Mount and dismount near them.

**Good:** the person walks in. **Wrong:** they appear on the next tile, twice, or without their clothes or horse. **Try:** `mobile_reentry_step`.

### M3. Appearing and disappearing

1. Enter a town with many people. Watch them appear.
2. Drop items, kill something and look at the corpse, change your clothes and weapon.
3. Turn quickly in place, mount, dismount, go into war mode.

**Good:** everyone is dressed at once, and a change is shown without a gap. **Wrong:** naked or invisible moments, a flashing horse, items that never appear. **Try:** `asset_prefetch_on_packet`, `asset_ready_wake`; `mobile_fade_in` and `item_fade_in` for the classic fades.

### M4. Smooth motion

1. Set the frame limit to your usual value. Run in a straight line through a town for 30 seconds.
2. Watch a fight with arrows and spells.
3. Do both with vsync on, then with `vsync_mailbox` on, then with vsync off.

**Good:** even motion without tearing. **Wrong:** a small hitch that comes and goes, tearing, a high load on the processor or graphics card while you stand still (Task Manager). Report the refresh rate of each monitor and whether G-Sync or FreeSync is on.

## Loading and memory

### L1. Running through a town

1. Start the client fresh. Run or ride through the largest town without stopping, then over open land.
2. Do the same way again.

**Good:** the ground and buildings are there before you. **Wrong:** black or missing ground, late pictures, a hitch, above all on the second round. **Try:** `chunk_ring_prefetch`, `gpu_page_steps`.

### L2. Recall and gates

1. Recall or gate between a town, a dungeon and an island, ten times in a row.
2. Log out and in at a crowded place.

**Good:** the new place appears complete within about a second. **Wrong:** ground with holes, people without a floor, a picture that stands still for longer. **Try:** `land_ready`.

### L3. A lot of different art

1. Go to the most decorated houses, vendor malls or events you know. Zoom out and walk around.

**Good:** everything is drawn. **Wrong:** missing pictures, a long freeze, a message about the renderer. **Try:** `gpu_art_starvation`; with the Compatibility renderer `anim_atlas_lru`.

### L4. A long session

1. Set `"performance_log": true` and play normally for two hours or more, in different places.
2. Look at the memory of the client in Task Manager after 10 minutes and at the end.
3. Send the log.

**Good:** memory settles after a while. **Wrong:** it keeps growing, or the game gets slower. **Try:** `net_ring`, `opl_request_budget` at `30`, `effect_pool` off, one at a time.

## Windows and menus of the game

### U1. Server menus

1. Use every server menu your shard has: crafting, vendors, house, quests, shard menus.
2. Craft ten things in a row. Type a text or a number into a menu that refreshes itself, scroll it, tick boxes.

**Good:** menus look as before, and what you typed stays. **Wrong:** missing parts, wrong text, a menu that jumps, does not refresh or shows an old value. **Try:** `gump_layout_v2`; then `gump_layout_cache` and `gump_resend_patch` with it.

### U2. Bags and paperdoll

1. Open a full bank box, bags in bags, and a corpse. Move items between them. Hover over many items quickly.
2. Dress and undress on the paperdoll, also someone else's.

**Good:** pictures and tooltips are there at once and belong to the item. **Wrong:** empty icons, a wrong or old tooltip, an item in the wrong place or that cannot be taken. **Try:** `art_container_prefetch`, `legacy_chunk_items` (items on the ground).

### U3. World map

1. Open it. Drag it around at every zoom, with the turn on and off. Make its window large.
2. Zoom in on a town, a forest and a coast. Change the facet.
3. Add, change and delete a marker. Close the client, start it again and look for it.
4. Leave the map open for ten minutes while you play.

**Good:** the map follows the mouse, and markers are kept. **Wrong:** lines between squares, squares that stay black, stutter, wrong ground, lost markers. **Try:** `world_map_ground_textures`, `worldmap_idle_loop`.

### U3a. Season on the maps

1. Open the minimap and the world map on a server that changes seasons. Wait for, or ask for, another season.
2. Zoom the world map in and out. Look at another facet.

**Good:** both maps change at once without a step, and have the trees and snow of the game view. Houses and boats stay as they are; another facet shows no season. **Wrong:** old colours that stay, lines in the snow every 512 tiles, a stutter at each step in winter. **Try:** `classicuo_winter`, `seasonal_graphics`.

### U4. Names on the world map

1. Open the map with party or guild members near and far. Right-click it and try each name style.

**Good:** names, bars and dots can be read on light and dark ground. **Wrong:** a name or bar cut off or over its own marker, colours you cannot tell apart, a style that is forgotten after the next login.

### U5. Minimap and boats

1. Open the minimap. Walk past houses. Place or watch a house being placed.
2. Sail a boat, or watch one, with the minimap open.

**Good:** houses and boats show when they appear and move with the boat. **Wrong:** something that stays where it no longer is, or shows only after a step.

### U6. Text

1. Read the journal, long tooltips, books, overhead speech in a crowd, and texts in your language with accents.

**Good:** all letters are there. **Wrong:** wrong or missing letters, text that stays over someone who left, a placeholder in a sentence. **Try:** `text_quad_cache`, `ui_gump_dirty`.

## Window, sound and computer

### W1. The window

1. Resize by the edges, maximize, minimize, go to borderless and back, snap it to a side of the screen, Alt+Tab.
2. Type in chat after each change. Close it from the login screen and from the game.

**Good:** the game fills the window, the mouse points where it should, and the window comes back at its place after a restart. **Wrong:** a black border, a stretched picture, clicks beside the cursor, no typing. **Try:** `own_window`.

### W2. Two monitors

1. Move the window from one monitor to the other, best with different scaling or refresh rate. Drag it so that it lies on both.
2. Play a minute on each. Then turn one monitor off, or unplug it, while the client runs.

**Good:** the game goes on at a sensible size on a monitor that is on. **Wrong:** a window out of reach, a wrong size, a freeze or a crash.

### W3. Sound

1. Listen to footsteps, a crowded fight, music that loops and the volume sliders.
2. Alt+Tab with background sounds off. Unplug or change headphones while music plays.

**Good:** it sounds as before, and moves to the new device. **Wrong:** clicks, stutter, music that stops, an effect cut off at its end, distortion in a fight, no sound. **Try:** `sdl_audio`.

### W4. A reset of the graphics driver

**Do not provoke this.** It can take the whole computer down. But if the picture freezes while the title says `Graphics device lost`, or comes back by itself, send the log, even if you test nothing else. **Try:** `device_recreate`, and leave it on while you play.

### W5. Several clients

1. Start two to four clients with the same pack. Log in with different accounts. Play with one, leave the others in the background, then switch.
2. Close them in another order than you started them.

**Good:** each keeps its own character settings, and the ones in the background need little. **Wrong:** a client that disturbs another, lost settings, high load in the background. **Try:** `shared_cliloc`, `throttle_update_when_inactive`.

## Connection

### N1. Staying connected

1. Play an hour or more. Include crowded places, many recalls and a weak connection if you have one (a phone hotspot).
2. Pull the network plug or turn Wi-Fi off for a minute.

**Good:** you stay connected as long as with your usual client, and the client says so when the connection ends. **Wrong:** a disconnect that others do not have, growing lag, a client that hangs. Send the log. **Try:** `net_ring`; on Linux `event_loop_linux`, on macOS `event_loop_macos`.

## Packs

### P1. A signed pack

Only if your shard signs its pack.

1. Set `pack_signature` to `warn` and `pack_keys` to the shard's fingerprint. Start with the shard's pack, then with one you converted yourself.
2. Do both again with `require`.

**Good:** the shard's pack is accepted without a message. The other one gets a warning with `warn`, and with `require` the client does not start and says why. **Wrong:** a good pack is reported as changed, the start is much slower, a message covers something.

### P2. An update of the pack

Only if you have a pack that was updated in place several times.

1. Turn on `art_layout_cache`. Play ten minutes, close the client and start it again.
2. Look at many different places, as in L3.

**Good:** no difference. **Wrong:** stutter in the first minutes, wrong or missing pictures after the second start.
