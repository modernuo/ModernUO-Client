# Frame loop

How the client's main loop runs, what it waits for, and when it draws. The defaults of the switches named here are in [settings.md](settings.md), the developer variables in [developer-tools.md](developer-tools.md).

Code:

| File | What is in it |
|---|---|
| `src/ClassicUO.Client/Host/SdlGameHost.cs`, `FnaGameHost.cs` | The outer loop: pump events, `Update`, `Draw`, present, `Wait` |
| `src/ClassicUO.Client/GameController.cs` | `Update` (one pass), `EventLoopWait`, `DecideLoopMode` |
| `src/ClassicUO.Client/GameControllerPresentCap.cs` | The display-rate schedule, present on change, the refresh lock |
| `src/ClassicUO.Client/Loop/LoopTiming.cs` | The decisions as pure functions, with unit tests in `tests/ClassicUO.UnitTests/Loop` |
| `src/ClassicUO.Client/Loop/*LoopWaiter.cs` | The wait on each operating system |
| `src/ClassicUO.Client/Loop/VisualDue.cs`, `LoopDue.cs` | The next visual change, and the next work that is not visual |

## One pass

There is one main thread. It handles events, packets, game state, drawing and the present.

1. The host pumps window and input events.
2. `Update` picks the loop mode, then drains the socket and runs the packet handlers (see [network.md](network.md)).
3. The scene and the UI update.
4. `Update` decides whether this pass draws. If not, it suppresses the draw.
5. Cursor, audio and queued actions (`EnqueueAction`) run. With the event loop, queued packets are sent here. The legacy loop sends them right after step 2.
6. If the pass draws: `Draw`, then the present.
7. `Wait` runs until something needs the next pass.

With present on change (below), the event loop drains and flushes the socket once more before it waits. A reply that arrived during the draw is then handled at once.

## Event loop and legacy loop

The event loop makes one wait for everything. The legacy loop polls.

| System | Loop | Waiter |
|---|---|---|
| Windows | Event loop, always | `Win32LoopWaiter`: `MsgWaitForMultipleObjectsEx` with a high-resolution timer |
| Linux | Event loop with `event_loop_linux`, else legacy | `LinuxEpollLoopWaiter`: `epoll` over the socket, an eventfd for wakes, a timerfd, the X11 or Wayland connection and SDL's events from other threads |
| macOS | Event loop with `event_loop_macos`, else legacy | `MacLoopWaiter`: SDL's Cocoa wait, ended by a kqueue that holds the socket and the wake |

The waiter is created once at startup, so a change of `event_loop_linux` or `event_loop_macos` needs a restart. The log names the loop, for example `main loop: Event (win32-hrt)` or `main loop: Event (epoll-x11)`.

The legacy loop also runs, on every system:

- when the waiter cannot be created, or fails its startup test (three 1 ms waits, at most 2 ms late on average);
- for a while after waits keep returning late (`LateWakeMonitor`): two bad seconds in a row suspend the event loop for 5 s, and the time doubles up to 120 s if it happens again. A bad second has more than one late wait (over 2 ms), and they are at least 10 % of its waits. The log has a warning;
- with `CUO_LOOP_LEGACY=1`.

The legacy loop sleeps 1 ms on passes that an FPS cap, the inactive rate or a minimized window skips. While the display-rate schedule skips draws it does not sleep, so it keeps a CPU core busy. That is on purpose: a sleep there would delay packets. With normal vsync the present itself blocks.

### What ends a wait

| Wake | Cause | Counts as a change on screen |
|---|---|---|
| net | The socket has data or was closed | yes |
| input | A window, input or device event | yes |
| wake | Another part of the client asked: a queued packet, a finished asset load (`asset_ready_wake`), a finished world map tile | not by itself; the asset load and the map tile report their change separately |
| timer | The deadline of this wait | only if a visual change or a queued action came due |

The deadline is the earliest of: the next draw, a queued action, the player's next step, the ping, and the longest wait (next section). A wait of 0.5 ms or less is skipped.

On Linux, input that SDL reads from its own devices (joysticks, input methods) does not end the wait. The next pass picks it up. The same holds for all window input if no X11 or Wayland connection was found; the log then has a warning.

### The longest wait

Some work has no wake of its own and is polled in `Update`. `event_loop_max_wait_ms` (16) limits the wait for it.

With `event_loop_idle_wait` on, the loop collects this work before each wait (`GameController.CollectLoopDue`, `GameScene.NoteLoopDue`):

- Work with a known time is a deadline: the use-item queue, the delayed click, the music refill, the world map with `worldmap_idle_loop`.
- Work that must be polled keeps the 16 ms limit: not being in the game, a held mouse button or movement key, automatic walking or following, a running macro, asset decodes and map chunks that are waiting, property-list requests that are waiting.
- If nothing must be polled, the wait may last up to `event_loop_idle_max_wait_ms` (250), or `event_loop_max_wait_ms` if that is longer.

`worldmap_idle_loop` needs `event_loop_idle_wait`. Off, an open world map always counts as polled work. On, it does so only while a map image or tile is being taken in. Otherwise its party and guild query (250 ms) and its removal of old entries (1 s) are deadlines.

## When a pass draws

`Update` uses the first rule that fits:

| State | Draws |
|---|---|
| Minimized, with `skip_draw_when_minimized` | Never. Packets, game state and audio go on |
| Inactive window, with the profile option to reduce FPS when inactive | 10 times a second |
| FPS cap (`fps` above 0) | At the cap, changed or not |
| Display-rate schedule in force, event loop | On change, at most once per display interval |
| Display-rate schedule in force, legacy loop | Once per display interval, changed or not |
| Otherwise | Every pass |

"Otherwise" includes normal vsync with `vsync_present_on_change` off, or on the legacy loop: the client draws every pass and the present blocks until the display takes the frame.

`fps` goes from 12 to 1000; 0 is no cap. The value 12 means 12.5 FPS, the original game's rate.

### The display-rate schedule

It runs (`DisplayRateSchedule.Enabled`) when all of these hold:

- `present_at_display_rate` is on, or the present mode is mailbox;
- `fps` is 0;
- the window is neither minimized (as above) nor running at the inactive rate;
- the refresh rate of the window's display is known (read again every second);
- vsync is off, or the mode is mailbox, or `vsync_present_on_change` is on and the event loop runs.

What counts for vsync is the state the graphics backend has in force, since a driver can refuse the setting.

While the schedule is in force, the player's FPS counter shows the display rate. The debug overlay shows the frames that were really drawn.

### Present on change

This is what the schedule means with the event loop. If nothing on screen can have changed, no frame is drawn.

A change is any of:

- a handled packet, or a connection that starts or ends. One more frame follows 250 ms later, for UI that polls its data;
- a window, input or device event;
- a queued action that ran;
- a mobile or boat that moves, or a source that changes every frame, such as weather or some effects (`VisualDue.Now`);
- a visual deadline that is reached, such as the next animation frame or the end of a text (`VisualDue.At`);
- a finished asset load, with `asset_ready_wake`.

After a change, the frame is drawn at once if a display interval has passed since the last one, else when it has. With no change there is still one frame a second, in case a source did not report.

New code that changes the picture without a packet or input must report it through `VisualDue`. Otherwise the change can stay unseen for up to a second.

A ping that is due close to a present is sent right after it, at most 50 ms late, so that the draw does not add to the measured round trip.

### Assets that arrive late

A frame can be drawn while a sprite or a chunk is still loading. With `asset_ready_wake` on, such a frame is marked as incomplete (`AssetWake`). The next finished load (art, texture map, gump and animation decodes, GPU page loads, chunk bakes, map regions) then ends the wait and counts as a change. If none finishes, a new frame is due after 33 ms. Off, the sprite shows with the next change of another kind. The switch matters only with present on change; other modes draw again anyway.

## Vsync, mailbox and extra presents

| Mode | Set by | The present |
|---|---|---|
| Immediate | `vsync` off, where the window supports it | Does not block, can tear |
| Vsync | `vsync` on | Waits in a queue, blocks when the queue is full |
| Mailbox | `vsync` and `vsync_mailbox` on, where supported | Does not block, does not tear; the newest frame replaces a waiting one |

Mailbox needs an SDL_GPU backend and support from the window. Direct3D 11, OpenGL and OpenGL ES have none and use normal vsync. The log line `present mode` gives the mode in force at startup. The options window then shows "VSync (True Triple Buffering)".

In mailbox mode an FPS cap above the display rate is lowered to the display rate.

**Refresh lock.** A mailbox present does not wait for the display, so the client's clock drifts against the refresh, and a frame can be shown twice or not at all. `RefreshLock` prevents this: it starts frames so that their CPU work ends at a fixed point (0.4) of the refresh interval. It takes the refresh times from the Windows compositor and works only with present on change. Without usable times (another system, or monitors with different rates) frames only match the refresh rate, and an occasional repeat or skip remains.

**`present_rate_multiple`** (1 to 4) allows that many presents per refresh while something moves. Weather alone does not count as movement. It has an effect only with present on change in immediate or mailbox mode. It costs that many times the draws while moving.

## Minimized and inactive windows

| | Event loop | Legacy loop |
|---|---|---|
| Minimized, `skip_draw_when_minimized` on | Waits for packets, events and deadlines; no draw deadline | Sleeps 1 ms per pass |
| Inactive, reduced FPS on | Waits until the next of 10 frames a second, or an earlier wake | Sleeps 1 ms on passes that skip the draw |

`throttle_update_when_inactive` changes these two legacy sleeps from 1 ms to 12 ms. A packet then waits up to 12 ms, and the client uses less CPU. The event loop does not sleep, so the switch does nothing there.

The option to reduce FPS is part of the character's profile and is on by default. It does not apply before a profile is loaded. Wayland does not tell the client that a window is minimized, so `skip_draw_when_minimized` does nothing there.

## How the switches interact

| Switch | Needs | Is overruled by |
|---|---|---|
| `present_at_display_rate` | A known refresh rate | `fps` above 0, inactive, minimized. Mailbox runs the schedule even with it off |
| `vsync_present_on_change` | `vsync`, `present_at_display_rate`, the event loop | The same. In mailbox mode it is not needed |
| `vsync_mailbox` | `vsync`, a backend that supports it | |
| `present_rate_multiple` | Present on change, immediate or mailbox mode | |
| `event_loop_max_wait_ms` | The event loop | A longer idle wait |
| `event_loop_idle_wait`, `event_loop_idle_max_wait_ms` | The event loop, in the game | Polled work |
| `worldmap_idle_loop` | `event_loop_idle_wait` | A map image that loads |
| `asset_ready_wake` | Present on change | |
| `throttle_update_when_inactive` | The legacy loop | |

## Checkers and variables

All of these need a build with `CuoDevTools=true`. Do not measure performance with a checker on. Each checker logs a summary every 5 s.

| Variable | What it does |
|---|---|
| `CUO_PRESENT_CAP_CHECK=1` | `present_at_display_rate`: counts the draws it avoided, late frames and too many presents |
| `CUO_VSYNC_PRESENT_CHECK=1` | `vsync_present_on_change`: counts avoided draws, time blocked in the present and missed refreshes |
| `CUO_MOTION_RATE_CHECK=1` | `present_rate_multiple`: counts the extra draws, and draws closer than half the period in force |
| `CUO_LOOP_IDLE_CHECK=1` | `event_loop_idle_wait`: deadlines served late, packets sent by work the loop does not track, music that ran dry. `busy_by` names what kept the loop polling |
| `CUO_WORLDMAP_IDLE_CHECK=1` | `worldmap_idle_loop`: late map images and queries, map changes the loop did not plan for. Logs only while the map is open |
| `CUO_ASSET_WAKE_CHECK=1` | `asset_ready_wake`: loads that finished but were not drawn, or were drawn late, and the causes of the 33 ms fallback |
| `CUO_EVENT_LOOP_MACOS`, `CUO_WORLDMAP_IDLE_LOOP`, `CUO_ASSET_READY_WAKE` (`1` or `0`) | Override the setting of the same name |
| `CUO_LOOP_LEGACY=1` | Use the legacy loop, also on Windows |
| `CUO_FPS=<n>` | FPS cap. It replaces the `fps` setting, and a normal exit saves it |
| `CUO_IGNORE_FOCUS=1` | Treat the window as active and not minimized |
| `CUO_MAILBOX_LOCK=0` or `sweep` | Turn the refresh lock off, or move its finish point through eight positions, one second each |
| `CUO_PRESENT_MARKER=1` | Draw frame number, game time and pacing as black and white cells in the top left corner. `research/vblank-probe` reads them from the screen |
| `CUO_LOOP_STATS=1`, `CUO_LOOP_STATS_SEC=<s>` | Log the `[loop]` line every 5 s, or every `<s>` seconds |

## Reading the `[loop]` line

`LoopStats.Report` writes it. With `CUO_DIAG=1` the line goes to the diagnostics output instead of the log.

| Field | Meaning |
|---|---|
| `mode` | `event` or `legacy` |
| `ticks/s` | Passes (`Update` calls) |
| `draws/s`, `presents/s` | Frames drawn and presented |
| `drains/s` | Reads of the socket, with or without data |
| `sleeps/s`, `waits/s` | Legacy sleeps; event loop waits, skipped ones included |
| `wakes(none/timer/net/input/wake/failed)` | Why the waits ended, as counts for the whole period. `none`: something was already due |
| `late` | Timed waits that returned more than 2 ms late |
| `cpu_ms/s` | CPU time of the whole process, all threads. 1000 is one full core |

The other fields are times in microseconds, with count, mean, percentiles and maximum. A percentile is the upper limit of its bucket.

| Field | From, to |
|---|---|
| `net_wait` | Data ready, to the start of the read |
| `net_handled` | Data ready, to its packets handled |
| `input` | Input event, to the `Update` that sees it |
| `frame` | One present to the next |
| `wait_late` | Deadline, to the return of a timed wait |
| `net_wake`, `input_wake` | Return of the wait, to the next `Update` |
| `net_present` | Data read, to the end of the present that shows it |
| `input_present` | Input event, to the end of the present of the first frame after it was handled |

When nothing happens in the game, expect few ticks, few draws and mostly `timer` wakes. Many ticks with few draws mean that something is polled; `CUO_LOOP_IDLE_CHECK=1` names it. Long `frame` times are normal on a still screen, because no frame is needed.
