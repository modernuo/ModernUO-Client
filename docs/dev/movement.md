# Movement and mobile animation

How a step gets from a packet to the screen, how long it takes, and what plays while a mobile walks or stands.

Switches named here are `settings.json` keys ([settings.md](settings.md)). `MUOC_*` variables work only in developer builds
([developer-tools.md](developer-tools.md)). Draw order while stepping is in [render-order.md](render-order.md).

Code paths are under `src/MUOC.Client` unless noted.

## From packet to screen

1. A packet that places a mobile (0x77, 0x78, 0xD2, 0xD3) calls `WorldWriter.UpsertMobile` (`Game/Ecs/WorldWriter.cs`).
2. `Mobile.PlanStep` compares the packet's tile and direction with the end of the queue. It plans up to three entries: a
   turn, the move, and a turn to the final facing. Nothing is planned when the queue already ends there.
3. The entries go into the mobile's `Steps` record (`src/MUOC.Ecs/Components.cs`), the only copy of the queue. It also
   holds the start time of the current step and the pixel offset.
4. Each update, `World.UpdateMobilesByClock` asks `MobileClockSystem` which mobiles are due: queued steps, opening object
   handles, or an expired frame or idle timer. The others are not touched.
5. `MobileAnimationAdvanceSystem` updates each due mobile in this order: handles, idle, step, footstep sound, animation
   frame.
6. `StepSystem` runs the front step. `StepRules.Decide` turns elapsed time into a pixel offset
   (`WorldWriter.InterpolateStep`). When the time is up, `WorldWriter.CompleteStep` moves the mobile to the new tile, clears
   the offset and removes the entry.

A turn in place takes no time: the next entry runs in the same update. A step that is not to the neighbouring tile in its
own direction is completed at once.

A new packet is accepted while fewer than 5 entries are queued (`Constants.MAX_STEP_COUNT`), so the queue holds at most 7.
A packet that finds the queue full resets the mobile: the queue is cleared and the mobile jumps to the packet's tile.
`step_drain` changes this (below).

## Step durations

`MovementSpeed.TimeToCompleteMovement` is the table:

| | Walk | Run |
|---|---|---|
| On foot | 400 ms | 200 ms |
| Mounted | 200 ms | 100 ms |

Flying and the fast-unmount speed modes count as mounted (`StepSystem.MountedFromEcs`).

With `step_drain` off, and always for the player, a step ends one frame before the table time. Another mobile on foot with
more than one entry queued is timed as if it were mounted, so that it catches up.

## The player's own movement

`PlayerMobile.Walk` moves the player at once and does not wait for the server:

- It refuses to start while walking has failed, the previous request's delay is running, 5 requests are open, or (client
  6.0.14.2 and later) the player is paralyzed.
- `Pathfinder.CanWalk` checks the target tile. The step is queued (`WorldWriter.QueuePlayerStep`), recorded in
  `WalkerManager.StepInfos` and sent with a sequence number.
- The next request waits for the table time after a move, and 80 ms after a turn (45 ms with the profile's fast rotation).
- With 3 or more unconfirmed requests, a turn only changes the direction on screen and sends nothing.

The server answers (`Game/Managers/WalkerManager.cs`):

| Packet | Effect |
|---|---|
| 0x22 confirm | The step is marked accepted, and the range centre (`World.RangeSize`) moves to its tile. A sequence the client does not know sends one resync request and stops walking |
| 0x21 deny | The queue is cleared, the walker is reset, and the player is put on the packet's tile and direction |
| 0x20 player update | The queue and the walker are reset, and the player is put at the packet's position. Walking is allowed again |
| 0x97 move player | The client calls `Walk` in the given direction |

A 0x77 or 0xD2 for the player does not move the player.

## Learned pace: `step_drain`

Default off. Other mobiles only; the player is never affected. Code: `Game/Ecs/StepDrain.cs`.

Servers move NPCs on an AI timer, so their steps can come faster or slower than the table. With the table time alone the
queue fills up and the mobile jumps. With the switch on, a step lasts the pace learned from packet arrival times.

### Learning

`StepDrain.NoteArrival` keeps the last 8 intervals between moves (`StepCadence`), for one run/mount mode.

- Moves less than 25 ms apart give no sample. Neither does a move right after a turn, if its interval is under 70% of the
  table.
- A gap over 1000 ms, or a new run/mount mode, clears the samples.
- After a stall (a pause over 1000 ms, or an interval over twice the table) the delayed moves arrive together. Their short
  samples are dropped once an interval at 70% of the table or more returns. A run of short samples that still goes on
  after the stall's length (at most 1 s) plus one table step is real pace and is kept.

The pace needs 5 samples. It is the larger of two values: the fourth smallest of the newest 5, and the mean of all.

A faster path (`FastPace`) reacts to a sudden charge. It uses the slowest of the newest 3 samples when:

- all three are below 70% of the table,
- their mean is at least 30 ms below that, and
- the last sample before the short run is at most twice the table (2.5 times when walking on foot).

### Duration

The duration is fixed when the step first runs (`WorldWriter.FixStepDuration`).

| Case | Duration |
|---|---|
| Pace at 70% of the table or more, or not learned | The table time |
| Pace below 70% of the table | The pace |
| One move queued behind the step | 75% of the above |
| `k` moves queued behind it, `k` of 2 or more | `1/k` of the above |

A step is never shorter than 50 ms when fixed, and never longer than the table without `step_pace_slow`. If more moves
arrive while it runs and at least two are behind it, `CutBacklog` shortens the rest of the tile. The share already walked is
kept, so the position does not jump. When moves are queued, the next step starts where this one was due, at most one frame
back.

### Full queue

A move to a tile next to the end of a full queue completes front entries at once until it fits. A duplicate of the queue's
end changes nothing. A teleport, a move farther away or a change of Z alone still resets the mobile.

## Slow pace: `step_pace_slow`

Default off. Works only with `step_drain` on.

Without it, a slow walker finishes its tile at the table time, stands, and starts the walk again at frame 0 on the next
move. With it, the step is stretched to the pace when all of this holds:

- 8 samples are learned and steady: their spread is within 12% of the median, or within 100 ms.
- The median is above 115% of the table.
- No move is queued behind the step.

The step lasts the median, at most 1000 ms. Walk frames are slowed by the same factor, at most 2.5 times
(`StepDrain.WalkFrameDelay`).

When a move queues behind a stretched step, `CutStretched` judges it:

- On pace (its interval is no more than the steady band shorter than the step): the step keeps its timing.
- Early: the rest of the tile is walked faster. It ends when an unstretched step would have ended, but moves at most at
  twice the table speed. The walked share is kept, so there is no jump.

## Back into range: `mobile_reentry_step`

Default off. Code: `Game/Ecs/ReentryStep.cs`.

Every 50 ms the range sweep removes mobiles beyond the view range. The server can also remove them with 0x1D. A mobile at
the edge that comes back would otherwise vanish and pop in one tile further on.

With the switch on, a removal is remembered when the mobile's last queued tile is at least `min(view range, 18) - 2` tiles
from the player. Nearer removals (a hide, a mount, a death) are not remembered. If the same serial with the same body
returns within 2 seconds:

- One tile from its last tile: it is created on the old tile and walks the step in.
- Anywhere: it keeps its learned step pace.

`ReentryCache` holds 256 entries per world and is cleared with it.

## Animation

`AnimationAdvanceRules` (`Game/Ecs/MobileAnimationAdvanceSystem.cs`) advances the timer. `AnimationTiming.Advance`
(`Game/Ecs/AnimationRules.cs`) steps the frame.

- A frame lasts 80 ms. A server action lasts `80 + 80 * (interval + 1)` ms per frame.
- A step ends a running server action.
- The walk animation is kept for 150 ms after the last step ends (`Constants.WALKING_DELAY`). No frame advances in that
  time. A move that comes later starts the walk at frame 0.
- A mobile that stands plays an idle action after 30 to 60 s, drawn at random. Each completed step draws a new delay.
  Mounted mobiles and mobiles in war mode do not idle.

`MobileAnimationSystem` picks the body, action and equipment to draw.

### First idle: `idle_on_spawn`

Default off: a new mobile's first idle comes after 0 to 60 s (23 s on average), so a crowd does not move in step. This is
the time left in a 30 to 60 s cycle that is already running (`Mobile.FirstIdleDelayMs`). A mobile that leaves and returns
with the same body within 60 s keeps its old idle time (`IdleCadenceCache`).

On: the first idle plays on the mobile's first update, as in upstream ClassicUO.

### Frame counts: `anim_frame_count_tables`

Default off: the frame count comes from the Legacy frame cache, which decodes the direction and uploads it to the Legacy
atlas. On, while the Gpu world draws: the count comes from the pack's animation tables, with no decode and no upload. The
Gpu world never reads that atlas. Legacy always uses the cache. The switch is read once at startup.

## Fades

Objects fade by stepping `AlphaHue` by 25 every 20 ms, so a full fade takes 11 steps, about 220 ms
(`GameScene.ProcessAlpha`, `FadeSteps` and `CalculateAlpha` in `Game/Scenes/GameSceneDrawingSorting.cs`). Roofs, objects
above the visible Z and new objects use it. With the profile's object fading off, every change is instant.

| Switch | Default | Effect |
|---|---|---|
| `fade_time_based` | on | A long frame catches up the steps it missed, so a fade takes the same time at any frame rate. Off: one step per frame at most, unless drawing is paced by the display |
| `mobile_fade_in` | off | On: a new mobile fades in from invisible, as in upstream. Off: it is drawn at its final alpha from its first frame, so the horse left by a dismount does not flash |
| `item_fade_in` | off | The same for new items in the world. On costs a little time in walking frames |

Turning the two fade-in switches off does not change later fades of the same object.

## Checkers and overrides

Each switch has an override: `1` forces it on, `0` off.

| Switch | Override | Checker |
|---|---|---|
| `step_drain` | `MUOC_STEP_DRAIN` | `MUOC_STEP_DRAIN_CHECK=1`: the old and new decision for each moving step, every frame |
| `step_pace_slow` | `MUOC_STEP_PACE_SLOW` | `MUOC_STEP_PACE_SLOW_CHECK=1`: old and new duration of each step that differs, early cuts, moves kept as on pace, walk starts and restarts. Needs `step_drain` on |
| `mobile_reentry_step` | `MUOC_REENTRY_STEP` | `MUOC_REENTRY_STEP_CHECK=1`: remembered removals, and old and new placement of each return. It remembers removals with the switch off too |
| `anim_frame_count_tables` | `MUOC_ANIM_FRAME_COUNT_TABLES` | `MUOC_ANIM_FRAME_COUNT_CHECK=1`: both counts at every read |
| `mobile_fade_in` | `MUOC_MOBILE_FADE_IN` | `MUOC_MOBILE_FADE_CHECK=1`: new mobiles first drawn below their final alpha, and the time until they reach it |
| `item_fade_in` | `MUOC_ITEM_FADE_IN` | none (unit tests) |
| `fade_time_based` | `MUOC_FADE_TIME_BASED` | none (unit tests) |
| `idle_on_spawn` | `MUOC_IDLE_ON_SPAWN` | none (unit tests) |

The checkers print a summary every 5 s while there is something to check. `MUOC_MOBILE_UPDATE_CHECK=1` prints how many
mobiles are due per frame, and the step and pace counters.
