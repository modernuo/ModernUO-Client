// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;
using static ClassicUO.UnitTests.Ecs.MirrorParityTests;
using ParityAssets = ClassicUO.UnitTests.Ecs.MirrorParityTests.Assets;
using Mobile = ClassicUO.Game.GameObjects.Mobile;

namespace ClassicUO.UnitTests.Replay
{
    /// <summary>
    /// A recording gives the same world at every frame, whichever record store made it and whichever plays it. A session is
    /// recorded from a world driven by packets, updates, client actions and draws; every frame of the recording has a
    /// StateCheckpointHash, and ReplaySession refuses the recording at the first one that its own state does not match.
    /// <para>
    /// A build has one store (CuoRecordStore), so recordings cross through a folder: with CUO_REPLAY_EXCHANGE=folder the test writes
    /// this build's recording there, asks that every other recording in it has the same bytes, and plays it. Run the friflo
    /// build, the own build and the friflo build again with the same, first empty folder: both directions are then played
    /// (played.txt there lists them). CUO_REPLAY_EXCHANGE_REQUIRED=1, for the second and the third run, fails a run that played no
    /// other recording. Without the folder a build plays its own recording. No recording is committed: its
    /// header lists every setting, so each new setting would make a committed one unusable.
    /// </para>
    /// <para>
    /// ReplayAcrossStores.txt has one hash of every frame's records and SemanticWorld digest, so that an ordinary run of either
    /// build notices a difference too. The settings are in none of the two (they are in the DrawInput digest and the header).
    /// CUO_PARITY_REGEN=1 writes it as it does MirrorParity.txt: after a change on purpose, in the friflo build only.
    /// </para>
    /// </summary>
    public sealed class ReplayAcrossStoresTests
    {
        private const uint PLAYER = 1;
        private const string EXCHANGE = "CUO_REPLAY_EXCHANGE", REQUIRED = "CUO_REPLAY_EXCHANGE_REQUIRED", EXTENSION = ".cuoreplay";

        [Fact]
        public void Every_Frame_Of_A_Recording_Has_The_Same_State_In_Both_Stores() => ReplayCpuProbe.Run(typeof(ReplayAcrossStoresTests), nameof(ProbeRecordings),
            ("CUO_REPO_ROOT", WriteSiteScanner.FindRepoRoot()), (EXCHANGE, Environment.GetEnvironmentVariable(EXCHANGE) is { Length: > 0 } folder ? Path.GetFullPath(folder) : null));

        [Fact]
        public void A_Different_State_Names_The_Frame_And_The_Record() => ReplayCpuProbe.Run(typeof(ReplayAcrossStoresTests), nameof(ProbeDifference));

        public static void ProbeRecordings()
        {
            // read before the client: it clears these variables
            string folder = Environment.GetEnvironmentVariable(EXCHANGE);
            bool required = Environment.GetEnvironmentVariable(REQUIRED) == "1", regenerate = Environment.GetEnvironmentVariable("CUO_PARITY_REGEN") == "1";
            string path = Path.Combine(WriteSiteScanner.FindRepoRoot(), "tests", "ClassicUO.UnitTests", "Replay", "ReplayAcrossStores.txt");
            Assert.True(!required || folder != null, $"{REQUIRED} needs the folder in {EXCHANGE}");
            Assert.True(!regenerate || RecordLibrary.IsReference, "the library's build writes the file (CuoRecordStore=friflo); this build is checked against it");
            using var client = new HeadlessClient();
            Recording recording = Record();

            Play(recording, "this build's recording");
            Exchange(recording, folder, required);

            if (regenerate)
            {
                File.WriteAllLines(path, new[] { recording.Hash() });
                Assert.Fail($"{path} is written: run again without CUO_PARITY_REGEN");
            }

            string expected = File.ReadAllText(path).Trim();
            Assert.True(expected == recording.Hash(), $"the frames are not those of {path}: {recording.Hash()}, not {expected}. Run the friflo build and the own build with the same " +
                $"{EXCHANGE}=folder to see the first frame that differs");
        }

        private static void Exchange(Recording recording, string folder, bool required)
        {
            if (folder == null)
            {
                return;
            }

            Directory.CreateDirectory(folder);
            recording.Write(Path.Combine(folder, Records.HandleTypeName + EXTENSION));
            int played = 0;

            foreach (string file in Directory.GetFiles(folder, "*" + EXTENSION).Where(f => Path.GetFileNameWithoutExtension(f) != Records.HandleTypeName))
            {
                string name = "the recording of " + Path.GetFileNameWithoutExtension(file);
                Recording other = Recording.Read(file);
                Play(other, name);
                Assert.True(recording.Bytes.AsSpan().SequenceEqual(other.Bytes), $"{name} has other bytes than this build's: {FirstDifference(recording, other)}");
                played++;
                File.AppendAllText(Path.Combine(folder, "played.txt"), $"{Records.HandleTypeName} played {name}: {other.Worlds.Count} frames, {other.Bytes.Length} bytes, sha256 {Convert.ToHexStringLower(SHA256.HashData(other.Bytes))}\n");
            }

            Assert.True(!required || played > 0, $"{folder} has no recording of another build: nothing was compared");
        }

        public static void ProbeDifference()
        {
            using var client = new HeadlessClient();
            Recording recording = Record();
            const int FRAME = 20;

            // a checkpoint of another state
            Recording changed = recording with { Bytes = recording.Rewrite(e => e.Kind == ReplayEventKind.StateCheckpointHash && e.Frame == FRAME ? e with { Payload = Flip(e.Payload, 8) } : e) };
            string message = Assert.ThrowsAny<Exception>(() => Play(changed, "changed")).Message;
            Assert.Contains($"changed: frame {FRAME}:", message);
            Assert.Contains("SemanticWorld", message);

            // a record that the recorded world had otherwise
            string[] worlds = recording.Worlds.ToArray();
            string entry = worlds[FRAME - 1].Split(' ').First(p => p.StartsWith($"0x{MOB:X8}=", StringComparison.Ordinal));
            worlds[FRAME - 1] = worlds[FRAME - 1].Replace(entry, $"0x{MOB:X8}=0");
            message = Assert.ThrowsAny<Exception>(() => Play(recording with { Worlds = worlds }, "changed")).Message;
            Assert.Contains($"changed: frame {FRAME}: 1 of", message);
            Assert.Contains($"0x{MOB:X8}", message);

            static byte[] Flip(byte[] payload, int at)
            {
                payload = (byte[])payload.Clone();
                payload[at] ^= 1;

                return payload;
            }
        }

        // ---- the session that is recorded

        private static void Script(Source s)
        {
            const uint CHEST = BAG + 0x20, BOOK_ITEM = BAG + 0x22;
            s.Frame(50,
                new PacketBuilder(0x1B, false).U32(PLAYER).U32(0).U16(0x190).U16(X).U16(Y).U16(0).U8(3).Zero(19),
                PlayerAt(PLAYER, X, Y),
                MirrorParityTests.Mobile(PLAYER, 0x190, X, Y, (BAG, BAG_GRAPHIC, Layer.Backpack, 0), (BAG + 1, SHIRT, Layer.Shirt, 0x21), (BAG + 2, SWORD, Layer.OneHanded, 0)),
                new PacketBuilder(0x11, true).U32(PLAYER).Ascii("Player", 30).U16(80).U16(100).U8(0).U8(1).U8(1)
                    .U16(90).U16(80).U16(70).U16(60).U16(61).U16(50).U16(51).U32(1000).U16(20).U16(100),
                new PacketBuilder(0x72, false).U8(1).U8(0).U8(0x32).U8(0),
                new PacketBuilder(0x55, false));

            // mobiles of several kinds, dressed, one rides; things on the ground, a chest with content, a spellbook, a light
            for (uint m = 0; m < 6; m++)
            {
                (uint, ushort, Layer, int)[] worn = Outfit(m, 6);
                s.Frame(50, MobileWith(m == 1 ? 0x02 : m == 2 ? 0x40 : 0, MOB + m, m == 4 ? HORSE : 0x190 + (int)m % 2, X + (int)m, Y + 2, m == 0 ? worn.Append((BAG + 0x40, MOUNT, Layer.Mount, 0x44)).ToArray() : worn));
            }

            Assert.True(s.World.Mobiles.Get(MOB).IsMounted);
            s.Frame(50, Group(Enumerable.Range(0, 30).Select(i => Item(ITEM + 0x100 + (uint)i, (ushort)(0xF00 + i), X - 8 + i % 16, Y - 6 + i / 16, 0, 1 + i, i % 3 * 0x21, 0))));
            s.Frame(50, OnGround(CHEST, BAG_GRAPHIC, X + 1, Y, 0, 1, 0, 0), Contents(CHEST, Enumerable.Range(0, 12).Select(i => (ITEM + 0x200 + (uint)i, (ushort)(0xF00 + i), 1 + i))),
                OnGround(ITEM + 0x300, LIGHT, X, Y + 1, 0, 1, 0, 0, direction: 3), Contained(BOOK_ITEM, BOOK, 1, BAG));
            s.Frame(50, new PacketBuilder(0xBF, true).U16(0x1B).U16(1).U32(BOOK_ITEM).U16(BOOK).U16(1).Bytes(0xFF, 1, 0, 0x80, 7, 0, 0, 0));

            // they walk and turn, in steps longer and shorter than a frame
            for (int step = 1; step <= 8; step++)
            {
                s.Frame(120, Enumerable.Range(0, 6).Select(m => MobileMove(MOB + (uint)m, m == 4 ? HORSE : 0x190 + m % 2, X + m + (m % 2 == 0 ? step : 0), Y + 2 + (m % 2 == 0 ? 0 : step),
                    (m % 2 == 0 ? 2 : 4) | (m % 3 == 0 ? 0x80 : 0))).ToArray());
                s.Frame(45);
                s.Frame(45, skipped: step % 4 == 0);
            }

            // effects: of a mobile and an item, of a mobile and the ground, of nothing; one follows a walker
            for (int type = 0; type <= 3; type++)
            {
                s.Frame(40, Effect(type, MOB, ITEM + 0x103), Effect(type, ITEM + 0x104, MOB + 1), Effect(type, 0, 0));
            }

            s.Frame(40, new PacketBuilder(0xC0, false).U8(0).U32(MOB + 1).U32(0).U16(0x36D4).U16(X).U16(Y).I8(0).U16(X + 5).U16(Y + 5).I8(20).U8(5).U8(10).U16(0).U8(0).U8(1).U32(0x44).U32(3));
            s.Act(new ReplayAction(ReplayActionKind.LocalEffect, ReplayActionOrigin.User, 0, 0, MOB + 2, 3, 0x36D4, 500_000, 5, 0x21), 24, X, Y, 0, X + 2, Y + 2, 0);
            s.Act(new ReplayAction(ReplayActionKind.Selection, ReplayActionOrigin.User, 0, 0, MOB + 2, 0, s.GenerationOf(MOB + 2), 0, 0, 0));
            s.Act(new ReplayAction(ReplayActionKind.Camera, ReplayActionOrigin.User, 0, 0, PLAYER, 0, X, Y, 0, 2));
            s.Frame(40, new PacketBuilder(0x6E, false).U32(MOB + 1).U16(9).U16(5).U16(2).U8(0).U8(0).U8(1),
                Effect(0, MOB + 1, ITEM + 0x103), Effect(1, ITEM + 0x104, 0));
            Assert.False(s.HasEffect(EffectState.END_SOURCE_GONE) || s.HasEffect(EffectState.END_TARGET_GONE));

            // a moving effect loses its target and lightning its source, and both go on (the other kinds end with their source)
            s.Frame(60, new PacketBuilder(0x1D, false).U32(ITEM + 0x103), new PacketBuilder(0x1D, false).U32(ITEM + 0x104), MobileMove(MOB, 0x190, X + 9, Y + 2, 2));
            Assert.True(s.HasEffect(EffectState.END_SOURCE_GONE), "no live effect lost its source");
            Assert.True(s.HasEffect(EffectState.END_TARGET_GONE), "no live effect lost its target");

            for (int i = 0; i < 8; i++)
            {
                s.Frame(70, skipped: i == 5);
            }

            // two die: a corpse takes what they wore, one comes back while the old body falls; the corpse is an active item
            for (uint m = 0; m < 2; m++)
            {
                uint mob = MOB + m, corpse = CORPSE + m;
                s.Frame(80, new PacketBuilder(0xAF, false).U32(mob).U32(corpse).U32(0), OnGround(corpse, 0x2006, X + 3 + (int)m, Y + 3, 0, 0x190, 0, 0),
                    Contents(corpse, Outfit(m, 6).Select(o => (o.Item1, o.Item2, 1))), new PacketBuilder(0x1D, false).U32(mob));
                Assert.True(s.World.Ecs.Mirror.TryGetEntity(mob | DYING, out _), "the record moved to the dying serial");
                s.Frame(80, m == 0 ? new[] { MirrorParityTests.Mobile(mob, 0x190, X, Y + 2, Outfit(m, 2)) } : Array.Empty<PacketBuilder>());
                s.Frame(80);
            }

            // items change their place, a container goes with what is in it, others are deleted
            Assert.Equal(12, s.World.Ecs.Mirror.GetContents(CHEST).Count);
            s.Frame(80, Contained(ITEM + 0x201, 0xF01, 1, BAG), Equip(ITEM + 0x202, 0x1502, Layer.Ring, PLAYER, 0x21), OnGround(ITEM + 0x203, 0xF03, X, Y - 1, 0, 1, 0, 0));
            s.Frame(80, new PacketBuilder(0x1D, false).U32(CHEST));
            Assert.Null(s.World.Items.Get(ITEM + 0x204));
            s.Frame(80, Enumerable.Range(0, 10).Select(i => new PacketBuilder(0x1D, false).U32(ITEM + 0x100 + (uint)i)).ToArray());
            s.Frame(80, Enumerable.Range(0, 10).Select(i => OnGround(ITEM + 0x400 + (uint)i, 0xF10, X - 5 + i, Y - 3, 0, 1, 0, 0)).ToArray());
            s.Frame(80, new PacketBuilder(0x1D, false).U32(CORPSE), new PacketBuilder(0x1D, false).U32(MOB + 2));

            // the rest of the deaths and of the effects, then long enough to fidget
            for (int i = 0; i < 25; i++)
            {
                s.Frame(90);
            }

            for (int i = 0; i < 10; i++)
            {
                s.Frame(4000);
            }

            // the deleted items' objects are free again by now
            s.Frame(80, Enumerable.Range(0, 10).Select(i => OnGround(ITEM + 0x500 + (uint)i, 0xF20, X - 5 + i, Y - 4, 0, 1 + i, 0x21, 0)).ToArray());
            s.Frame(80, MobileMove(MOB + 3, 0x191, X, Y + 4, 6));
            s.Frame(80);
            Assert.True(s.World.ItemPoolIfCreated?.Reused > 0, "the item pool handed no item out again");
            Assert.Null(s.World.Effects.Items);
            Assert.False(s.World.Ecs.Mirror.TryGetEntity(MOB | DYING, out _));
        }

        private static PacketBuilder OnGround(uint serial, ushort graphic, int x, int y, int z, int amount, int hue, int flags, int direction = 0)
        {
            byte[] packet = Item(serial, graphic, x, y, z, amount, hue, flags, direction);

            return new PacketBuilder(packet[0], false).Bytes(packet[1..]);
        }

        // ---- recording

        // The session is driven once and gives the events; then ReplaySession plays them to give the hash of every frame, the
        // only place that computes it, and the recording is written with the hashes. The hash is of a replay, so each frame's
        // records are also kept from the world that was driven, and every replay is compared with those too.
        // Only those have the order of a parent's children: the hash accepts a world where it differs.
        private static Recording Record()
        {
            ReplayHeader header = Header(ServerIds.Select(id => (ReplayPacketDirection.Server, id)));
            List<Event> events;
            List<string> worlds;

            using (var source = new Source(header))
            {
                Script(source);
                source.End();
                (events, worlds) = (source.Events, source.Worlds);
                source.AssertSubjects();
            }

            header = Header(ServerIds.Select(id => (ReplayPacketDirection.Server, id)).Concat(events.Where(e => e.Kind == ReplayEventKind.OutgoingPacket)
                .Select(e => (ReplayPacketDirection.Client, e.Payload[36])).Distinct().Order()));
            var hashes = new List<byte[]>();
            var plain = new Recording(Write(header, events), worlds);
            Play(plain, "the events", hashes);
            int next = 0;
            Assert.Equal(worlds.Count, hashes.Count);

            // the hash takes the place of the clock sample, so no sequence number changes
            return plain with { Bytes = plain.Rewrite(e => e.Kind == ReplayEventKind.ClockBoundary ? e with { Kind = ReplayEventKind.StateCheckpointHash, Payload = hashes[next++] } : e) };
        }

        private static readonly byte[] ServerIds = { 0x11, 0x1B, 0x1D, 0x20, 0x25, 0x2E, 0x3C, 0x55, 0x6E, 0x70, 0x72, 0x77, 0x78, 0xAF, 0xBF, 0xC0, 0xF3, 0xF7 };

        private static ReplayHeader Header(IEnumerable<(ReplayPacketDirection, byte)> packets)
        {
            var table = new PacketsTable(PacketPipe.Version);
            ReplayPacketDefinition[] rows = packets.Select(p => new ReplayPacketDefinition(p.Item1, p.Item2, table.GetPacketLength(p.Item2), (byte)(table.GetPacketLength(p.Item2) < 0 ? 1 : 0))).ToArray();

            return ReplayManifestTests.Header() with
            {
                Provenance = ReplayProvenance.Normalized, CaptureMode = ReplayCaptureMode.FullClient, WireVersion = new(7, 0, 13, 0),
                PacketTable = rows, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(rows), Clocks = ReplayClock.Inventory(), Bootstrap = new(PLAYER, 0, 0, 0, 0, true)
            };
        }

        // six by six blocks around the scene; both the driven world and the replay publish them when the map is made
        private static ReplaySceneManifest Manifest(ReplayHeader header, string sha256) =>
            new ReplaySceneManifest(header, sha256, ReplaySceneManifest.UnionFootprint(new[] { new ReplayMapRegion(0, 5, 10, 6, 6) }));

        private sealed record Event(ReplayEventKind Kind, ulong Sequence, ulong TimeUs, ulong Frame, ReplayPhase Phase, byte[] Payload)
        {
            public static Event From(in ReplayEvent e) => new Event(e.Kind, e.Sequence, e.TimeUs, e.FrameId, e.Phase, e.Payload.ToArray());

            public ReplayEvent View() => new ReplayEvent(Kind, Sequence, TimeUs, Frame, Phase, Payload);
        }

        private static byte[] Write(ReplayHeader header, IEnumerable<Event> events)
        {
            using var stream = new MemoryStream();

            using (var writer = new ReplayWriter(stream, header, new ReplayLimits()))
            {
                foreach (Event e in events)
                {
                    writer.Append(e.View());
                }

                writer.Complete();
            }

            return stream.ToArray();
        }

        /// <summary>A recording, and beside it what the records of the driven world were at each frame (a line per frame).</summary>
        private sealed record Recording(byte[] Bytes, IReadOnlyList<string> Worlds)
        {
            public (ReplayHeader Header, List<Event> Events) Open()
            {
                using var reader = ReplayReader.Open(new MemoryStream(Bytes, false), new ReplayLimits());
                var events = new List<Event>();

                while (reader.ReadNext(out ReplayEvent e))
                {
                    events.Add(Event.From(e));
                }

                return (reader.Header, events);
            }

            public byte[] Rewrite(Func<Event, Event> change)
            {
                (ReplayHeader header, List<Event> events) = Open();

                return ReplayAcrossStoresTests.Write(header, events.Select(change));
            }

            public void Write(string file)
            {
                File.WriteAllBytes(file, Bytes);
                File.WriteAllLines(Path.ChangeExtension(file, ".worlds"), Worlds);
            }

            /// <summary>One hash of what every frame's records and SemanticWorld digest are.</summary>
            public string Hash()
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                int frames = 0;

                foreach (Event e in Open().Events.Where(e => e.Kind == ReplayEventKind.StateCheckpointHash))
                {
                    hash.AppendData(System.Text.Encoding.ASCII.GetBytes(Worlds[frames++]));
                    hash.AppendData(e.Payload, 8 + (int)ReplayDigestKind.SemanticWorld * 32, 32);
                }

                return $"{frames} frames, {Convert.ToHexStringLower(hash.GetHashAndReset().AsSpan(0, 16))}";
            }

            public static Recording Read(string file) => new Recording(File.ReadAllBytes(file), File.ReadAllLines(Path.ChangeExtension(file, ".worlds")));
        }

        private static string FirstDifference(Recording a, Recording b)
        {
            (ReplayHeader headerA, List<Event> eventsA) = a.Open();
            (ReplayHeader headerB, List<Event> eventsB) = b.Open();

            for (int i = 0; i < Math.Min(eventsA.Count, eventsB.Count); i++)
            {
                if (eventsA[i] with { Payload = null } != eventsB[i] with { Payload = null } || !eventsA[i].Payload.AsSpan().SequenceEqual(eventsB[i].Payload))
                {
                    return $"{eventsA[i]} {Convert.ToHexStringLower(eventsA[i].Payload)} <> {eventsB[i]} {Convert.ToHexStringLower(eventsB[i].Payload)}";
                }
            }

            return eventsA.Count != eventsB.Count ? $"{eventsA.Count} and {eventsB.Count} events" : $"the header or the container: {headerA} <> {headerB}";
        }

        // ---- playing

        // every frame: the records against those of the world that was recorded, and the frame's hash, by ReplaySession itself or (when
        // the recording has none yet) into hashes
        private static void Play(Recording recording, string what, List<byte[]> hashes = null)
        {
            (ReplayHeader header, List<Event> events) = recording.Open();
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(recording.Bytes));
            Event last = events.Last(e => e.Kind == ReplayEventKind.FrameEnd);
            Assert.Equal((ulong)recording.Worlds.Count, last.Frame);
            Assert.Equal(recording.Worlds.Count, events.Count(e => e.Kind == (hashes == null ? ReplayEventKind.StateCheckpointHash : ReplayEventKind.ClockBoundary)));
            var bytes = new ReplayCanonicalBuffer(1 << 16);
            using var session = new ReplaySession();
            session.Reset(header, new ReplayArmOptions(Manifest(header, sha256),
                new ReplayVariantPolicy("source", ReplayPlaybackMode.Exact, ReplayTier.Low, ReplayRenderer.Gpu, "source", ReplayFreezePolicy.None, null, null),
                new SnapshotSelector(sha256, 1, last.Frame, last.Sequence, "source", ReplayTier.Low, "base", ReplayFreezePolicy.None), 1,
                () => new MemoryStream(recording.Bytes, false), events.Select(e => ReplayTimelineEntry.Observe(e.View())).ToArray())
            {
                CaptureSourceCheckpoints = hashes != null, Participant = new Drawing(), Prepare = (_, _) => true, Draw = (owner, _) => DrawMobiles(owner.World)
            });

            foreach (Event e in events)
            {
                try
                {
                    if (e.Kind is ReplayEventKind.StateCheckpointHash or ReplayEventKind.ClockBoundary)
                    {
                        CompareRecords(recording.Worlds[(int)e.Frame - 1], Describe(session.World, session.Actions, bytes));
                    }

                    session.Apply(e.View());

                    if (e.Kind == ReplayEventKind.ClockBoundary)
                    {
                        ReplayInputDigest digest = session.CaptureSourceCheckpoint();
                        var digests = new byte[320];

                        for (int i = 0; i < 10; i++)
                        {
                            digest.Get((ReplayDigestKind)i).Write(digests.AsSpan(i * 32));
                        }

                        var payload = new byte[328];
                        Assert.Equal(payload.Length, ReplayPayloads.StateHash(payload, e.Frame, digests));
                        hashes.Add(payload);
                    }
                }
                catch (Exception error)
                {
                    throw new InvalidDataException($"{what}: frame {e.Frame}: {error.Message} (event {e.Sequence}, {e.Kind})", error);
                }
            }
        }

        private static void CompareRecords(string recorded, string played)
        {
            if (recorded != played)
            {
                string[] a = recorded.Split(' '), b = played.Split(' ');
                string[] names = a.Except(b).Concat(b.Except(a)).Select(p => p[..p.IndexOf('=')]).Distinct().ToArray();
                throw new InvalidDataException($"{names.Length} of {b.Length} records differ from the recorded world: {string.Join(", ", names.Take(10))}" + (names.Length == 0 ? "only their order" : null));
            }
        }

        // a part of the render host's work that the records depend on; ReplaySession puts the statics back
        private sealed class Drawing : IReplayArmParticipant
        {
            public void Begin(ReplaySession session, ReplayEpochLease lease) => Prepare();

            public static void Prepare()
            {
                AnimFrameCount.OnOverride = true;
                AnimFrameCount.GpuWorld = true;
                ParityAssets.SetDirectionOrders(0);
            }

            public void Retire() { }
        }

        /// <summary>name=hash of every record in the store's own numbering-free terms: the objects in the order of the serial map with
        /// their children in order, the effects, the entries of the active items, and the mirror's counters.</summary>
        private static string Describe(World world, ReplayClientActions actions, ReplayCanonicalBuffer bytes)
        {
            WorldMirror mirror = world.Ecs.Mirror;
            var parts = new List<string>();
            bytes.Actions = actions;
            actions.ObserveWorld();
            bytes.Clear();

            void Add(string name)
            {
                parts.Add($"{name}={Convert.ToHexStringLower(SHA256.HashData(bytes.Written).AsSpan(0, 8))}");
                bytes.Clear();
            }

            foreach (uint serial in mirror.Serials)
            {
                Assert.True(mirror.TryGetEntity(serial, out Record record));
                ReplayComponentCodec.Write(bytes, record);

                foreach (RecordSet children in new[] { mirror.GetEquipment(serial), mirror.GetContents(serial) })
                {
                    bytes.Value(children.Count);

                    foreach (Record child in children)
                    {
                        bytes.Value(Records.Get<Serial>(child).Value);
                    }
                }

                Add($"0x{serial:X8}");
            }

            int effects = 0;

            for (GameEffect effect = world.Effects.Items; effect != null; effect = (GameEffect)effect.Next)
            {
                ReplayComponentCodec.Write(bytes, effect.EcsEntity);
                Add($"effect{effects++}");
            }

            foreach (Item item in world.ActiveItems)
            {
                ReplayComponentCodec.Write(bytes, world.ActiveItemEntryOf(item));
                Add($"active0x{item.Serial:X8}");
            }

            foreach (ulong counter in new ulong[] { (ulong)mirror.Count, (ulong)mirror.ItemCount, (ulong)mirror.MobileCount, mirror.ChildStamp })
            {
                bytes.Value(counter);
            }

            Add("counters");

            return string.Join(' ', parts);
        }

        // ---- the client without a window, and the world that is driven

        private sealed class HeadlessClient : IDisposable
        {
            private readonly int? _frameDelay = Mobile.FrameDelayOverride;
            private readonly ParityAssets _assets = new ParityAssets();

            public HeadlessClient()
            {
                // the probe's own variables: a replay refuses to start with any CUO_ override
                foreach (string name in Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().Select(e => (string)e.Key).Where(n => n.StartsWith("CUO_", StringComparison.OrdinalIgnoreCase)))
                {
                    Environment.SetEnvironmentVariable(name, null);
                }

                Mobile.FrameDelayOverride = 16;
                Settings.GlobalSettings = new Settings { ReplaySchedule = true };
                var blocks = new Uo.Pack.BlockData[32 * 32];

                for (int i = 0; i < blocks.Length; i++)
                {
                    blocks[i] = new Uo.Pack.BlockData(new Uo.Pack.LandCell[64], Array.Empty<Uo.Pack.StaticCell>());
                }

                string path = ClassicUO.Client.Game.UO.FileManager.Pack.PathOf("map/0/r_0_0.bin");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                Uo.Pack.RegionFile.Write(path, new Uo.Pack.RegionHeader { Facet = 0, BlocksW = 32, BlocksH = 32 }, blocks);
            }

            public void Dispose()
            {
                Mobile.FrameDelayOverride = _frameDelay;
                _assets.Dispose();
            }
        }

        private sealed class Source : IDisposable
        {
            private readonly Settings _settings = Settings.GlobalSettings;
            private readonly ReplayClock _clock;
            private readonly ReplayOfflineHost _host;
            private readonly ReplayMapSchedule _maps;
            private readonly ReplayClientActions _actions;
            private readonly ReplayCanonicalBuffer _bytes = new ReplayCanonicalBuffer(1 << 16);
            private readonly byte[] _payload = new byte[1 << 16];
            private readonly List<(ReplayAction Action, byte[] Data)> _pending = new List<(ReplayAction, byte[])>();
            private readonly HashSet<string> _seen = new HashSet<string>();
            private ulong _sequence, _frame, _time, _packets, _lastUpdate, _lastDraw, _updates, _draws;
            private int _outgoing;

            public List<Event> Events { get; } = new List<Event>();
            public List<string> Worlds { get; } = new List<string>();
            public World World => _host.World;

            public Source(ReplayHeader header)
            {
                Settings.GlobalSettings = ReplayRuntimeSettings.Settings(header.Settings);
                Settings.GlobalSettings.Language = header.Language;
                _time = _lastUpdate = _lastDraw = header.InitialTimeUs;
                _clock = new ReplayClock(header, ReplayClockMode.Capture);
                _host = new ReplayOfflineHost(new World { WarmupDone = true }, ReplayRuntimeSettings.Profile(header.Profile));
                _host.Begin(header);
                _actions = new ReplayClientActions(_host, header);
                _maps = new ReplayMapSchedule(Manifest(header, new string('0', 64)), World);
                Drawing.Prepare();
                _frame = 1;
                Add(ReplayEventKind.BeginWorld, ReplayPhase.BeforeUpdate, ReplayPayloads.World(_payload, 1, 0, 0));
                World.MapIndex = 0;
                World.UpdateSeasonGraphics(0);
            }

            /// <summary>A live effect has the flag in its <see cref="EffectState.Ends"/>.</summary>
            public bool HasEffect(byte end)
            {
                for (GameEffect effect = World.Effects.Items; effect != null; effect = (GameEffect)effect.Next)
                {
                    if (!effect.IsDestroyed && (Records.Get<EffectState>(effect.EcsEntity).Ends & end) != 0)
                    {
                        return true;
                    }
                }

                return false;
            }

            public long GenerationOf(uint serial) => (long)_actions.GenerationOf(World.Get(serial));

            private ulong Add(ReplayEventKind kind, ReplayPhase phase, int length)
            {
                Events.Add(new Event(kind, ++_sequence, _time, _frame, phase, _payload.AsSpan(0, length).ToArray()));
                _maps.SetBoundary(_sequence);

                return _sequence;
            }

            private void Outgoing(ReplayPhase phase)
            {
                for (; _outgoing < _host.Effects.OutgoingCount; _outgoing++)
                {
                    Add(ReplayEventKind.OutgoingPacket, phase, ReplayPayloads.OutgoingPacket(_payload, (ulong)_outgoing + 1, _time, 0, _host.Effects.OutgoingCause(_outgoing),
                        ReplayOutgoingDisposition.Suppressed, _host.Effects.Outgoing(_outgoing)));
                }
            }

            /// <summary>A client action of the next frame, with its data as numbers of 4 bytes.</summary>
            public void Act(ReplayAction action, int length = 0, params int[] data)
            {
                byte[] bytes = data.SelectMany(BitConverter.GetBytes).ToArray();
                Assert.Equal(length, bytes.Length);
                _pending.Add((action, bytes));
            }

            /// <summary>The update of a frame with these packets, in the order the client has: the packets, the update, the actions,
            /// the draw. The first frame, the login, has no update.</summary>
            public void Frame(uint milliseconds, params PacketBuilder[] packets) => Frame(milliseconds, false, packets);

            public void Frame(uint milliseconds, bool skipped, params PacketBuilder[] packets)
            {
                _time += milliseconds * 1000;
                bool update = _packets != 0;

                if (update)
                {
                    var schedule = new ReplaySchedule(_time, _time - _lastUpdate, ++_updates, _draws, _time - _lastUpdate, false);
                    Add(ReplayEventKind.Update, ReplayPhase.BeforeUpdate, ReplayPayloads.Schedule(_payload, schedule));
                    _clock.Schedule(ReplayEventKind.Update, schedule);
                    _lastUpdate = _time;
                }

                _clock.Latch(_time);

                foreach (PacketBuilder builder in packets)
                {
                    byte[] packet = builder.Build();
                    _host.Dispatch(packet, Add(ReplayEventKind.ServerPacket, ReplayPhase.Packet, ReplayPayloads.ServerPacket(_payload, ++_packets, _time, packet)));
                    _actions.ObserveWorld();
                    Outgoing(ReplayPhase.Packet);
                }

                if (update)
                {
                    // there are no animation files to load; a replay leaves that stage of the update out itself
                    while (World.AsyncTurn.TryTake(out _)) { }

                    ClassicUO.Client.Game.GetScene<GameScene>().ReplayUpdate();
                    _actions.ObserveWorld();
                    Outgoing(ReplayPhase.LocalInput);
                }

                foreach ((ReplayAction action, byte[] data) in _pending)
                {
                    Add(ReplayEventKind.ClientAction, ReplayPhase.LocalInput, ReplayPayloads.ClientAction(_payload, action, data));
                    _actions.Apply(Events[^1].View());
                    Outgoing(ReplayPhase.LocalInput);
                }

                _pending.Clear();

                if (skipped)
                {
                    Add(ReplayEventKind.PresentationDecision, ReplayPhase.Draw, ReplayPayloads.Presentation(_payload, ReplayPresentationKind.SkippedDraw, 0, 0, 0));
                }

                var draw = new ReplaySchedule(_time, _time - _lastDraw, _updates, ++_draws, _time - _lastDraw, skipped);
                Add(ReplayEventKind.DrawBoundary, ReplayPhase.Draw, ReplayPayloads.Schedule(_payload, draw));
                _clock.Schedule(ReplayEventKind.DrawBoundary, draw);
                _lastDraw = _time;

                if (skipped)
                {
                    ClassicUO.Client.Game.GetScene<GameScene>().OnDrawSkipped(draw.ElapsedUs / 1000.0);
                }
                else
                {
                    DrawMobiles(World);
                }

                // Record() puts the frame's hash in the place of this sample
                Add(ReplayEventKind.ClockBoundary, ReplayPhase.Draw, ReplayPayloads.Clock(_payload, 0, _time));
                Worlds.Add(Describe(World, _actions, _bytes));
                See();
                Add(ReplayEventKind.FrameEnd, ReplayPhase.FrameEnd, 0);
                _frame++;
            }

            public void Frame(uint milliseconds, IEnumerable<PacketBuilder> packets) => Frame(milliseconds, false, packets.ToArray());

            public void End()
            {
                _frame--;
                Add(ReplayEventKind.EndWorld, ReplayPhase.FrameEnd, ReplayPayloads.World(_payload, 1, 0, 0));
            }

            // what the frames had
            private void See()
            {
                foreach (Mobile mobile in World.Mobiles.Values)
                {
                    Assert.True(World.Ecs.Mirror.TryGetEntity(mobile.Serial, out Record record));

                    if (mobile.Steps.Count > 0)
                    {
                        _seen.Add("a step");
                    }

                    if ((Records.Get<AnimationState>(record).Flags & AnimStateFlags.Walking) != 0)
                    {
                        _seen.Add("a walk animation");
                    }

                    if (Records.Get<AnimationState>(record).Frame > 0)
                    {
                        _seen.Add("a later animation frame");
                    }
                }

                for (GameEffect effect = World.Effects.Items; effect != null; effect = (GameEffect)effect.Next)
                {
                    _seen.Add(effect.GetType().Name);
                    EffectState state = Records.Get<EffectState>(effect.EcsEntity);

                    if (!Records.IsNull(state.SourceEntity))
                    {
                        _seen.Add("an effect of a record");
                    }
                }

                if (World.ActiveItemCount > 0)
                {
                    _seen.Add("an active item");
                }
            }

            public void AssertSubjects()
            {
                foreach (string what in new[] { "a step", "a walk animation", "a later animation frame", nameof(MovingEffect), nameof(FixedEffect), nameof(LightningEffect), "an effect of a record", "an active item" })
                {
                    Assert.Contains(what, _seen);
                }

                Assert.Contains(Events, e => e.Kind == ReplayEventKind.OutgoingPacket);
            }

            public void Dispose()
            {
                _maps?.Dispose();
                _host?.Dispose();
                _clock?.Dispose();
                Settings.GlobalSettings = _settings;
            }
        }
    }
}
#endif
