# Developer documentation

Start with the [runbook](runbook.md) to build, convert, run and test. Then read the page of the part you work on. Players and testers go to [../testing](../testing/README.md).

## Work on the client

| Page | Read it to |
|---|---|
| [runbook.md](runbook.md) | Build the client, convert a pack, run against a server, run the tests |
| [macos.md](macos.md) | Do the same on Apple silicon |
| [settings.md](settings.md) | Look up a key of `settings.json`, or add one |
| [developer-tools.md](developer-tools.md) | Use checkers, DevBench and the session driver, or measure performance |
| [diagnostics.md](diagnostics.md) | Write a checker or diagnostic code |
| [replay.md](replay.md) | Record a session and play it back |
| [upstream.md](upstream.md) | See which ClassicUO commits are in, and bring in new ones |

## How the client works

| Page | About |
|---|---|
| [world-state.md](world-state.md) | Items and mobiles: the record store, `WorldWriter`, adding a packet's effect |
| [network.md](network.md) | From the socket to a packet handler and back, adding a packet |
| [frame-loop.md](frame-loop.md) | What wakes the client, when it draws, vsync and frame rate |
| [movement.md](movement.md) | Steps, pace, animation timing, fades |
| [asset-loading.md](asset-loading.md) | From the pack to the screen: decoding, prefetch, atlases, GPU pages |
| [buffer-pools.md](buffer-pools.md) | Which array pool to use |
| [user-interface.md](user-interface.md) | Gumps, server gumps, text, world map, minimap |

## Drawing

| Page | About |
|---|---|
| [renderers.md](renderers.md) | The two world renderers, choosing renderer and backend, their switches |
| [graphics-interface.md](graphics-interface.md) | Our graphics interface and its backends |
| [shaders.md](shaders.md) | Changing and compiling shaders |
| [render-order.md](render-order.md) | What is drawn in front of what. Read it before you change any order |
| [effect-mobile-order.md](effect-mobile-order.md), [gpu-tie-order.md](gpu-tie-order.md), [land-surface-clip.md](land-surface-clip.md) | Three order rules in detail |
| [lights.md](lights.md) | Lights, and the margin around the view |
| [displays-and-device-loss.md](displays-and-device-loss.md) | Monitors, display changes, a lost graphics device |

## The asset pack

| Page | About |
|---|---|
| [pack-format.md](pack-format.md) | Files and layout of a pack |
| [data-formats.md](data-formats.md) | The tables inside, and the original UO formats |
| [signed-packs.md](signed-packs.md) | Signing, checks and shard rules |
| [bodies.md](bodies.md) | Choosing creature bodies when converting |
| [layer-rules.md](layer-rules.md) | Which equipment covers which |
| [render-placement-patches.md](render-placement-patches.md), [render-groups.md](render-groups.md), [render-enclosures.md](render-enclosures.md), [animation-phase.md](animation-phase.md) | Optional facts for drawing |
