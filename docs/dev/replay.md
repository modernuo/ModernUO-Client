# Replay

A session can be recorded and played back without a server, with the same packets, clock and random numbers. It is for comparing two builds or the two renderers on the same input. All of it is compiled only with `MUOC_DEVTOOLS`. Code: `src/MUOC.Client/Replay`, `MUOC.Replay.*`.

There are two separate tools:

| Tool | Use |
|---|---|
| `MUOC_NET_CAPTURE` and `MUOC_NET_REPLAY` ([network.md](network.md)) | Record and replay the network stream of a normal client |
| `ReplaySession` (this page) | Drive an isolated world from a recording, frame by frame, from tests and tools |

**Recordings can hold account data and chat. Do not publish them.**

## Rules for a session

- `replay_schedule` must be `true` in `settings.json`, and the recording must be admitted with its manifest.
- Reset, Apply, Reach, CaptureInput and Dispose run on the thread that owns the world.
- Reach always builds the state again from the start of the recording. Use a new arm generation for each Reset.
- Resources are prepared while the logical time stands still. If something is not ready, the result is INCOMPLETE, never a passed comparison.
- Before a capture, check `RequireScoredFrame` after Reach, and the receipt of the native target.

## Clock and publication

`MUOC.Replay.ReplayClock` is a developer-only boundary clock. Its version 1
inventory contains game microseconds, atlas page milliseconds, GPU policy
microseconds and a logical UTC journal calendar relative to the Unix epoch.
Capture and replay latch all four domains before a callback. Update delta comes
from consecutive recorded update boundaries; draw elapsed is recorded separately.
Skipped-draw settle time uses the same whole-microsecond value as the recording.
Invalid ranges are rejected before changing any clock domain.

`ReplayClockSource`, `ReplayRenderClock`, and RandomHelper's explicit 32-byte
little-endian state codec compile only with `MUOC_DEVTOOLS`. The existing live
clock paths remain active when no recording clock is installed. World-thread
clock and RNG reads reject worker access. Disposal restores the previous game
and atlas clock values and removes both adapters. RNG/world/profile ownership
is composed by ReplaySession using the offline host.

`ReplayMapSchedule` publishes a normalized segment's fixed footprint at facet
activation, before dynamic placement. Exact sources publish at their recorded
block boundaries. Renderer demand and `MUOC_CHUNK_SYNC` cannot publish extra
world blocks. Public world reads outside the footprint invalidate the scope;
land stretching has a bounded private pack-height halo that creates no neighboring
world chunks. CPU publication leaves art pending for the render host to prepare
with logical time held. Unsupported publication kinds invalidate the scope.

`ReplaySession` requires developer-only `replay_schedule=true` (default false).
The startup control is excluded from captured settings; it does not change the
header inventory or the portable file format. Reset admits an immutable source and
its complete timeline before installing isolated settings/profile/world owners.
Typed actions execute once; outgoing audit events compare actual suppressed
bytes, cause, order and logical enqueue time. They never execute an action.

`MUOC_REPLAY_SCHEDULE_CHECK=1` enables the independent scalar clock checker in
`ReplayScheduleCheck.cs`. It reports at most 16 individual mismatches, summarizes
every 256 events and at teardown, and fails a mismatched arm. The control,
checker and session implementation are absent from `MuocDevTools=false` builds.
Retire the checker with the replay scheduler after its proving period. Clock/RNG
site inventory tests scan both sides of conditional branches and reject additions
without a reviewed semantic/resource/telemetry/excluded disposition.

Reset revokes epoch leases before returning any world owner to a pool. Worker
completion must publish through the current lease on the mutation thread.
Reset also pins the recorded profile's effective movement policy; profile actions
update FastRotation and container scale, and disposal restores their prior values.
Mobile look-hold and first-sight timers, cap/completion flags, retained-look
eligibility and presented sprite identities belong to the semantic digest.
Exact playback retains backend availability for renderer actions; parity uses
its pinned renderer. Prepare must preserve this history as well as world state.
The host supplies Prepare and Draw delegates: Prepare holds semantic time fixed and must
leave the canonical input digest unchanged; false readiness ends the arm as
INCOMPLETE. Historical draws require both delegates. Reach validates the selected
frame and attached checkpoint metadata. RequireFrame checks logical identity;
RequireScoredFrame additionally requires completed Reach validation and rejects
skipped, held or unready frames. The host must
also verify its submitted native target receipt before readback.

CaptureInput uses the frozen `CUORID4` pair identity and the actual world, tile walk,
configuration, visual, queue, prediction, timer and RNG records. Optional source
checkpoint capture uses `CUOCHK1` over those same records without the final file
SHA/selector seed, avoiding a self-referential embedded recording hash. A test must
bring its own expectations; replay output cannot become its own reference.
Portable checkpoint bundles are validated and replayed through; restoring one
is not implemented. Map entry/patch/custom-house publication kinds remain unsupported.
Exact non-skipped draws currently require fade_time_based=true: effective source
display pacing is absent from the frozen recording contract. Held-item local
lift/drop history likewise has no registered typed action and fails explicitly.
CPU tests establish neither native readiness nor device pixel parity.
The tests need a separate audit build: [runbook](runbook.md#the-replay-tests).

Source checkpoint bookkeeping rents the existing pooled byte-buffer family.
Its private unmanaged scratch layout is never serialized; canonical records still
write explicit little-endian fields. This preserves LargeBufferPool's finite
process-lifetime element-type budget for renderer arrays.

## Recording and import

`ReplayRecordingSink`, `ReplayCaptureScope`, and the offline import/record commands
are developer tools under `MUOC_DEVTOOLS`. Source hook activation requires the
existing default-off `replay_schedule` control and an exclusive capture-mode
`ReplayClock`. Ordinary hooks perform one static flag check while inactive; the
shipping variant contains neither the hooks nor these recording types. 

The sink copies decoded packet spans and typed observations into bounded storage.
The defaults are 4,096 queued events and 4 MiB of payload storage, plus reusable
encoding scratch. Serialization, compression and stream writes occur only at an
explicit cold `Drain` or `Complete` boundary. Source receive timestamps use an
8,192-entry bounded timeline and identify the last contributing decoded slice.
Overflow, unknown framing, missing clean game entry and forbidden traffic make
the recording incomplete. Disposal never finalizes a file. Active recording is
fail-stop: unsupported traffic or overflow may interrupt an opted-in test
session. Successful completion detaches source hooks; dispose the scope, sink
and caller-owned clock on their mutation thread.

Account/login/relay packets, credential/connection metadata fields and fast-walk
key material are refused before copying or header output. A clean `0x1B` prefix
must match the anonymous bootstrap serial. Outgoing observations copy bytes
before encryption and retain their causal input sequence; failed send-ring
admission invalidates capture. Normalized timer sends use `AfterUpdate`.
Post-draw sends start a new logical frame without inventing an update or draw.
These boundaries do not establish historical source-frame identity.

The CLI commands read files only; neither command connects to a shard:

```text
Uo.Net.Cli replay-record --metadata identity.cuoreplay --input packets.bin --output new.cuoreplay
Uo.Net.Cli replay-import --metadata identity.cuoreplay --input transport.netc --connection 1 --output new.cuoreplay
```

The metadata template is a finalized replay container; only its validated header is
used. `packets.bin` contains little-endian 32-bit packet lengths followed by
complete decoded packet bytes. Import requires an explicit game connection from
`CUONETC1`, complete framing/disconnection and a terminated Huffman stream.
Known pre-world character-list, version and feature packets are framed using the
production table and discarded before clean entry. The character list flags
(`0xA9`) are therefore not taken from the input: put them in the template's
`ServerFeatures`, which playback restores (0 keeps a new world's flags). The
flag `0x10000` decides the season art with `seasonal_graphics`. Its original outgoing and
login/relay records never enter the output. In-packet
compressed house data stays opaque. The existing transport codec is unchanged.
Both adapters pin a fixed 16,000-us packet/update schedule, no draws and normalized
provenance, including when called directly. The Uo.Net tap also captures packets
its world sink does not handle. Callers supply supported local actions explicitly;
encrypted headless input is unsupported.

Exact activation is refused. Independent live-world CUOCHK1 observations,
automatic live local-action/publication/fade coverage, checkpoint cadence and
exact record/replay identity are not implemented here. Supplied typed observation
bytes are not an independently captured source oracle. Normalized inputs still
need complete downstream source/manifest admission and a declared canonical
source run before use as scored corpus evidence.
