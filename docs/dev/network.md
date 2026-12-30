# Network

How bytes from the server become calls to packet handlers, how packets are sent, and how to add a packet. The defaults of the switches named here are in [settings.md](settings.md), the developer variables in [developer-tools.md](developer-tools.md). When the socket is read is part of the [frame loop](frame-loop.md).

Everything is in `src/MUOC.Client/Network` unless another path is given.

| File | What is in it |
|---|---|
| `NetClient.cs` | The connection: read, decrypt, decompress, send queue, end of the connection |
| `Socket/TcpSocketWrapper.cs` | The TCP socket |
| `PacketHandlers/PacketHandlers.cs` | Framing, dispatch, the handler table. The handlers are in the other `PacketHandlers.*.cs` files, by topic |
| `OutgoingPackets/OutgoingPackets.*.cs` | One `Send_...` method per outgoing packet, by topic |
| `PacketsTable.cs` | Packet lengths by client version |
| `PacketLayouts.cs` | Layouts of packets that have more than one |
| `NetReader.cs`, `NetWriter.cs` | The reader and writer that packet code uses |

## Receiving

The main thread does all of this. No other thread reads.

1. **Read.** `NetClient.Drain` reads the socket in slices of at most 4 KB until it is empty or a cap is reached.
2. **Decrypt.** Only on the game server connection, and only with an encryption type that encrypts that direction.
3. **Decompress.** The game server's stream is Huffman coded. The login server's is not.
4. **Frame.** `PacketHandlers.ParsePackets` takes the packet id, looks up the length in `PacketsTable` (-1: the length is in the two bytes after the id) and waits until the whole packet is there. A packet may be split over any number of reads. A length smaller than the packet's own header ends the connection.
5. **Dispatch.** `AnalyzePacket` calls the handler from the table. A packet without a handler is skipped.

If the server closes the connection, the data that arrived before is handled first.

### Drain caps

One drain stops after 128 KB, 1,500 packets or 4 ms, whichever comes first, so that a burst cannot stall a frame. The rest stays in the socket for the next pass. The caps are checked between slices, so a drain can go over by one slice.

With the event loop there are fewer passes, so in `Update` the byte and packet caps grow with the time since the last drain, up to four times. The time cap stays.

These variables work in every build: `MUOC_NET_CAP_BYTES`, `MUOC_NET_CAP_PACKETS` and `MUOC_NET_CAP_MS` override the caps. `MUOC_NET_CAP_BYTES=1` reads one slice per drain. `MUOC_NET_TRACE=1` logs a `[net]` line for each frame that had data: bytes available and read, slices, packets, time.

### `span_reader`: a packet that is too short

Handlers read through `NetReader` and outgoing packets are built with `NetWriter`. The switch picks what is behind them. It is read once at startup.

| | On | Off |
|---|---|---|
| Reader and writer | `SpanReader`, `SpanWriter` | `StackDataReader`, `StackDataWriter` |
| A read past the end of the packet | Throws | Gives 0 or an empty string |
| A length that fits no known layout (`PacketLayouts`) | Throws | The layout of the configured client version is used |

With the switch on, the dispatch catches any exception from a handler, not only a short read. It logs the packet id, the length, the error and up to 4,096 bytes of the packet, and ends the connection. The player sees "Invalid packet 0x.. from the server". This log line can hold private data, such as chat text. With the switch off, the dispatch does not catch exceptions.

`MUOC_SPAN_READER_CHECK=1` runs both readers and both writers on every packet and logs differences.

### `net_ring`

Off: decoded bytes go into a growing queue (`CircularBuffer`), and each packet is copied out before its handler runs.

On (`NetRing`, `NetRings`): bytes are decoded into a ring of 256 KB. Its memory is mapped twice in a row, so a packet is always one piece and the handler reads it in place. A handler must therefore not keep a span of the packet. Sending uses a second ring of 128 KB, with a fixed size.

It is read once at startup. If the system cannot map the memory, the log has one warning and the old path is used. `MUOC_NET_RING_CHECK=1` also runs the old path on the same bytes and compares the packets and the sent bytes. It does nothing with the switch off.

## Sending

Call a method from `OutgoingPackets`, for example `NetClient.Socket.Send_Ping(idx)`. It builds the packet and calls `NetClient.Send`, which:

1. encrypts the packet and puts it in the send queue, under one lock, so that the cipher and the queue keep the same order;
2. wakes the event loop.

`NetClient.Flush` writes the queue to the socket on the main thread. `Update` calls it in every pass, and with present on change it runs again before the wait.

Any thread may call `Send`. The connection must have been open when the call began:

- A packet begun on a connection that has ended is dropped.
- During the login steps only the thread that logs in can send. Packets from other threads are kept (up to 256) and follow after. See `BeginLoginHandshake`, `BeginGameHandshake` and `EndHandshake`.

Dropped packets are logged, at most one line a second.

**When the server takes no data.** On Windows with the event loop, a write waits at most 5 s in all, then the connection ends. Elsewhere the write blocks without a limit of our own. With `net_ring`, a packet that does not fit in the send ring first writes the ring out. If that fails, the connection ends with "Send buffer exhausted". Without it the queue grows.

## Encryption

`encryption` in `settings.json`, or the `-encryption` argument, turns it on. 0 is none. With any other value the client picks the type itself from the client version and logs a warning if it differs from the setting (`Encryption/Encryption.cs`).

The login server connection uses the login cipher for sent packets. The game server connection uses Blowfish, Twofish or both. Received data is encrypted only with the newest type, `TWOFISH_MD5`.

## Property-list requests

The text of a tooltip comes from the server on request (packet 0xD6). A crowded place can need thousands of them. `PacketHandlers.Opl.cs` collects the requests and sends some in each `Update`.

| `opl_request_budget` | Order | Rate |
|---|---|---|
| `0` | First in, first out (`OplRequestList`) | One packet of up to 15 objects per `Update` |
| `n` above 0 | Hovered objects and gumps first, then by distance from the player, then the rest (`OplRequestQueue`) | `n` objects a second. Hovered objects and gumps are outside the budget, up to one packet per `Update` |

For a client version before 5.0.9, each object is a packet of its own (0xBF, subcommand 0x10). With budget 0 all waiting requests then leave at once.

In both cases an object waits at most once, is not asked for again while the answer is outstanding, and is dropped from the list when the object leaves the world. A new revision from the server asks again. A hovered object asks again after 10 s without an answer.

The setting is read once at startup; `MUOC_OPL_REQUEST_BUDGET=<n>` overrides it. Two checkers:

- `MUOC_OPL_DEBOUNCE_CHECK=1` counts repeated requests. Summary every 10 s.
- `MUOC_OPL_SPREAD_CHECK=1` checks that each request is sent once, and in time. The limit is 120 s, or `MUOC_OPL_SPREAD_CHECK_SECONDS`. Summary every 5 s.

## Add a packet handler

1. Check the length in `PacketsTable.cs`. If it depends on the client version, set it in the constructor.
2. Write the handler in the `PacketHandlers.*.cs` file of its topic: `private static void Name(World world, ref NetReader p)`. The reader already stands after the id, and after the length if the packet has one.
3. Register it in the static constructor in `PacketHandlers.cs`: `Handler.Add(0x.., Name);`.
4. If the packet has several layouts, choose by the packet's length in `PacketLayouts.cs`, not by the configured version.
5. Change items, mobiles and containers only through `world.Writer` (`WorldWriter`). Add an operation there if none fits; do not set the fields in the handler.
6. Do not keep `p` or a span from it after the handler returns.

An outgoing packet is an extension method in `OutgoingPackets`. Copy a short one such as `Send_Ping`. Integers are written with their exact type: `Write((ushort)x)` writes two bytes, high byte first.

### Its test

The tests are in `tests/MUOC.UnitTests/Network/Packets`. No server or game files are needed.

**Incoming:** the `Incoming*Tests.cs` files. Build the bytes with `PacketBuilder`, send them with `PacketPipe.Deliver` and check the world. `PacketPipe` runs the real path from the socket to the handler. `PacketPipe.Modes()` repeats the test with `span_reader` off and on, with and without `net_ring` and compression, and with reads cut in different ways. Give the test class its own `Modes()` that returns it, as the existing classes do.

```csharp
[Theory]
[MemberData(nameof(Modes))]
public void Hits_0xA1(SpanBufferMode mode, PipeRead read, bool compressed)
{
    World world = WorldWithMobile();
    byte[] packet = new PacketBuilder(0xA1, false).U32(MOB).U16(100).U16(37).Build();

    var r = PacketPipe.Deliver(world, mode, read, compressed, packet);

    r.Packets.Should().Be(1);
    r.Disconnects.Should().Be(0);
    world.Mobiles.Get(MOB).Hits.Should().Be(37);
}
```

`PacketBuilder`'s second argument is true for a packet that carries its length. `Build(cut: n)` makes a packet that is `n` bytes short, to test the end of the connection. A handler that uses `Client.Game` needs a `GameSeam`. Put the class in `[Collection(nameof(SpanBuffersCollection))]`, because the test changes state shared by the whole process.

**Outgoing:** add a case with the expected bytes to `OutgoingPacketTests.cs`, or to `OutgoingGameTests.cs` if the packet needs `Client.Game`.

## Capture, replay and trace

These need a build with `MuocDevTools=true` (`Harness/`). They show whether two builds handle the same stream in the same way.

**A capture holds account data**: character names, chat and the key for the game server. The packets with the account name and password (0x80, 0x91, 0xCF) are stored as id and length only. Do not share a capture, and keep it out of the repository.

| Variable | What it does |
|---|---|
| `MUOC_NET_CAPTURE=<file>` | Record a live session: received data after decryption and before decompression, and sent packets before encryption |
| `MUOC_NET_REPLAY=<file>` | Run the client from a capture instead of a server. The drain caps are off. The client exits 120 frames after the capture is used up |
| `MUOC_NET_REPLAY_CHUNKS=recorded\|byte\|random\|max` | How the replay cuts the reads: as recorded (default), one byte each, random sizes, or full slices |
| `MUOC_NET_REPLAY_STEP_MS=<ms>` | Game time per `Update` in a replay. Default 16 |
| `MUOC_NET_TRACE_OUT=<file>` | Write a trace of a live session or a replay: one line per packet with its id, length, a hash of its bytes and a hash of what it changed in the world |
| `MUOC_NET_TRACE_OPS=1` | Also list each `WorldWriter` operation under its packet |
| `MUOC_NET_TRACE_CHECKPOINT=<n>` | Write a hash of the whole world every `n` packets. Default 500; 0 turns it off |

In a replay the client still has to log in, because the recorded data waits for the client's own login packets. After 30 s of game time it goes on without them and logs a warning.

To compare two builds, replay one capture with each and compare the traces with `tools/net-replay/nettrace_diff.py`. It prints the first difference.

`MUOC_NET_TRACE` (above) is something else: it logs the cost of each drain.

The `-packetlog` argument works in every build. It writes all packets to `Logs/Network` next to the client. The bytes of 0x80 and 0x91 are left out; everything else, chat included, is there.

`MUOC_SPAN_READER=1|0` and `MUOC_NET_RING=1|0` override the settings of the same name in builds with `MuocDevTools=true`. The checkers on this page need such a build too.
