# Monitors, display changes and a lost graphics device

## The monitor

`window_display` or `-display` picks the monitor the window opens on: an SDL display index from 0, or a display name. A name is compared as a whole first, then as a part, without regard to case. `-display 1` and `-display "LG HDR"` both work, and `-display` also writes the key.

- The window keeps its saved `window_position` if that lies on the chosen monitor, and is centred there otherwise. A maximized or borderless window fills that monitor.
- An index or name that matches nothing opens on the primary monitor.
- Without `window_display`, `window_position` alone decides. Positions left of or above the primary monitor are negative. A position on no monitor opens at the top left of the primary one.

At the start the client logs a `[display]` line: the monitor and what chose it, the graphics adapter and its driver, and `FNA3D_PREFER_LOW_POWER`.

## Drawing on the integrated graphics chip

1. Set `FNA3D_PREFER_LOW_POWER=1` in the environment. FNA3D's Direct3D 11 driver and the SDL_GPU device then prefer the low-power chip. Check the `[display]` line.
2. If the other chip is still used: Windows Settings > System > Display > Graphics, add `muoc.exe`, Options > Power saving. It applies at the next start.

A window on a monitor of one chip that another chip draws works, but each frame is copied between them. Measure on the chip that owns the monitor.

## When displays change

Code: `DisplayChangeGuard.cs`, `GameControllerDisplayGuard.cs`. The log lines start with `[display]`.

| Change | Settles after | Frames are shown meanwhile |
|---|---|---|
| Displays added, removed, turned off, or their mode, scale or orientation changed | 1.5 s without another event | No |
| The window moves to another display, or its scale changes | 250 ms | Yes |

- Until a change settles, resizes that the client asks for, device resets and the scaling of the window wait. They are then applied once.
- A change that still gets events after 8 seconds is cut off: what waited is applied and frames are shown again. A change that begins less than 1.5 s after the last one counts as the same run.
- Sizes that the client sets itself are limited to the usable part of the display. Sizes that the user or the system sets are not, so a window can span monitors.
- Nothing is shown while the window has no output, is minimized, covered or hidden. Automated runs ignore the last three.

## When the graphics device is lost

A reset of the driver does not end the session. Code: `GpuDeviceLost.cs`, `DeviceLostSurvive.cs`, `MUOC.Renderer/FnaErrorHook.cs`.

**What goes on:** packets, world updates, sound and input. The character stays logged in.

**What stops:** drawing and presenting, all uploads, building of meshes, freeing of atlas pages, the pictures of the maps, and resizes that would reset the device. Requests for new art count as done.

**What the player sees:** the title says `Graphics device lost: still connected, close the window to log out` (or `disconnected`), and the taskbar button flashes once. A `[device-lost]` line is logged every 30 seconds. Closing the window logs out normally with exit code 0.

- While in this state, the client does not log in again by itself, and a login that completes is ended again.
- A loss that FNA3D reports through its error callback goes through `FnaErrorHook`. A Direct3D 11 Map that failed with a device-removed code enters this state. Every other FNA3D error is still logged and thrown. A failed fence submit of FNA3D's SDL_GPU driver saves and ends the client with 0xDEAD, because FNA3D waits for that fence next.
- An automated run (a DevBench plan, a `-ecsdriver` script, a `MUOC_NET_REPLAY` replay) ends with exit code 0xDEAD instead, without a message box, so that scripts notice.
- With `graphics_backend` `gles`, a lost context enters the same state.
- With `device_recreate` and `gles` or `sdlgpu`, the client makes a new device and goes on, automated runs included. See [A new device after a loss](graphics-interface.md#a-new-device-after-a-loss).

**Testing it.** `MUOC_SIMULATE_DEVICE_LOST=<s>` simulates a loss after that many seconds, in every build. In developer builds `MUOC_SIMULATE_DEVICE_LOST_VIA=fna3d-d3d11|fna3d-sdlgpu` sends it through FNA3D's error callback, and `MUOC_DEVICE_LOST_STATUS_MS` sets the interval of the status line. Do not force a real reset to test: it can take the whole computer down.
