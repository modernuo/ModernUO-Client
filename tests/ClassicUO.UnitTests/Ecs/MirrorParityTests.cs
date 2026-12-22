// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.Replay;
using Uo.Pack;
using Uo.Replay;
using Xunit;
using GameEntity = ClassicUO.Game.GameObjects.Entity;

namespace ClassicUO.UnitTests.Ecs
{
    /// <summary>
    /// Both record stores give the same world. A build has one store (CuoRecordStore), so the two are compared through a file:
    /// server packets go through the real handlers, and after every packet and every frame the whole state is hashed; each
    /// scene's hashes are chained into one, and <c>MirrorParity.txt</c> has the chain of each scene. The same file has to pass
    /// in the friflo build and in the own build.
    /// <para>
    /// CUO_PARITY_REGEN=1 writes the file anew, after a change of the state on purpose, and only in the library's build, which is
    /// the reference; both builds must then pass without it. To find a difference, run both builds with the same CUO_PARITY_DUMP=folder: each writes there what every step
    /// changed, and the one that finds the other's dump fails with the first packet after which the states differ, the
    /// records and the components (as the bytes ReplayComponentCodec writes) of each side.
    /// </para>
    /// </summary>
    public sealed partial class MirrorParityTests
    {
        [Fact]
        public void Every_Packet_Leaves_The_Same_World_In_Both_Stores() => InItsOwnProcess(nameof(ProbeParity));

        [Fact]
        public void A_Difference_Names_The_Packet_The_Record_And_The_Component() => InItsOwnProcess(nameof(ProbeDifference));

        // what other tests leave in the client's statics must not reach the state that is hashed; and a chunk loads at its first
        // use, not within a time budget
        private static void InItsOwnProcess(string probe) => ReplayCpuProbe.Run(typeof(MirrorParityTests), probe,
            ("CUO_CHUNK_SYNC", "1"), ("CUO_REPO_ROOT", WriteSiteScanner.FindRepoRoot()), ("CUO_PARITY_DUMP", DumpFolder is { } folder ? Path.GetFullPath(folder) : null));

        public static void ProbeParity()
        {
            bool regenerate = Environment.GetEnvironmentVariable("CUO_PARITY_REGEN") == "1";
            Assert.True(!regenerate || RecordLibrary.IsReference, "the library's build writes the file (CuoRecordStore=friflo); this build is checked against it");
            string path = Path.Combine(WriteSiteScanner.FindRepoRoot(), "tests", "ClassicUO.UnitTests", "Ecs", "MirrorParity.txt");
            var coverage = new Coverage();
            var lines = new List<string>();

            foreach ((string name, Action<Session> play) in new (string, Action<Session>)[]
            {
                ("login", s => Login(s, Session.PLAYER)), ("walk", Walk), ("containers", Containers), ("equipment", Equipment), ("death", Death),
                ("map change", MapChange), ("relogin", Relogin), ("picking up", PickingUp), ("drawn state", DrawnState), ("effects and boats", EffectsAndBoats), ("mixed traffic", MixedTraffic)
            })
            {
                using var session = new Session(name, coverage);
                play(session);
                lines.Add(session.Result());
            }


            if (DumpFolder != null)
            {
                string difference = FirstDifference(DumpFolder);
                Assert.True(difference == null, difference);
            }

            coverage.Check();

            if (regenerate)
            {
                File.WriteAllLines(path, lines);
                Assert.Fail($"{path} is written: run again without CUO_PARITY_REGEN");
            }

            Assert.True(File.ReadAllLines(path).SequenceEqual(lines), $"the states are not those of {path}:{Environment.NewLine}" +
                string.Join(Environment.NewLine, lines.Except(File.ReadAllLines(path))) + Environment.NewLine +
                "run the friflo build and the own build with the same CUO_PARITY_DUMP=folder to see the first packet that differs");
        }

        // ---- where two builds differ

        private static string DumpFolder => Environment.GetEnvironmentVariable("CUO_PARITY_DUMP") is { Length: > 0 } folder ? folder : null;

        public static void ProbeDifference()
        {
            string folder = Path.Combine(Path.GetTempPath(), "cuo-parity-" + Guid.NewGuid().ToString("N"));

            try
            {
                foreach (string side in new[] { Records.HandleTypeName, "other" })
                {
                    using var session = new Session("small", new Coverage(), Path.Combine(folder, side));
                    Login(session, Session.PLAYER);
                    session.Send(Item(ITEM, 0x0F00, X, Y, 0, 1, 0, 0));
                    session.Send(Item(ITEM, 0x0F00, X, Y, 0, 1, side == "other" ? 0x21 : 0x22, 0));
                    session.Send(Item(ITEM + 1, 0x0F00, X, Y, 0, side == "other" ? 1 : 2, 0, 0));
                }

                string difference = FirstDifference(folder);
                Assert.Contains("0xF3", difference);
                Assert.Contains($"0x{ITEM:X8}", difference);
                Assert.DoesNotContain($"0x{ITEM + 1:X8}", difference);
                // this build's side is 0x22 (its packet differs too, on the line of the step); the component's first byte
                Assert.Contains("Hue[0] 22 <> 21", difference);
                Assert.DoesNotContain("Position", difference);

                File.Copy(Path.Combine(folder, "other", "small.txt"), Path.Combine(folder, Records.HandleTypeName, "small.txt"), true);
                Assert.Null(FirstDifference(folder));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // this build's dumps against every other one in the folder; null when they are equal or there is no other one
        private static string FirstDifference(string folder)
        {
            string own = Path.Combine(folder, Records.HandleTypeName);

            foreach (string other in Directory.GetDirectories(folder).Where(d => Path.GetFileName(d) != Records.HandleTypeName))
            {
                foreach (string file in Directory.GetFiles(own))
                {
                    string counterpart = Path.Combine(other, Path.GetFileName(file));

                    if (!File.Exists(counterpart))
                    {
                        continue;
                    }

                    // what each side has now; a dump has only the changes
                    Dictionary<string, string> state = new Dictionary<string, string>(), otherState = new Dictionary<string, string>();
                    using IEnumerator<List<string>> a = Steps(file).GetEnumerator(), b = Steps(counterpart).GetEnumerator();

                    while (true)
                    {
                        bool more = a.MoveNext(), moreThere = b.MoveNext();

                        if (!more && !moreThere)
                        {
                            break;
                        }

                        List<string> here = more ? a.Current : new List<string> { "(ended)" }, there = moreThere ? b.Current : new List<string> { "(ended)" };

                        Apply(state, here);
                        Apply(otherState, there);

                        if (!here.SequenceEqual(there))
                        {
                            return $"{Path.GetFileNameWithoutExtension(file)}: the states differ after step {here[0]}{Environment.NewLine}" +
                                string.Join(Environment.NewLine, Differences(here, there, state, otherState, Path.GetFileName(own), Path.GetFileName(other)).Take(20));
                        }
                    }
                }
            }

            return null;
        }

        // a step's line and the lines of what it changed
        private static IEnumerable<List<string>> Steps(string file)
        {
            List<string> step = null;

            foreach (string line in File.ReadLines(file))
            {
                if (line[0] != ' ')
                {
                    if (step != null)
                    {
                        yield return step;
                    }

                    step = new List<string>();
                }

                step.Add(line);
            }

            if (step != null)
            {
                yield return step;
            }
        }

        private static void Apply(Dictionary<string, string> state, List<string> step)
        {
            foreach (string line in step.Skip(1))
            {
                state[line[..line.IndexOf(':')]] = line[(line.IndexOf(':') + 2)..];
            }
        }

        private static IEnumerable<string> Differences(List<string> here, List<string> there, Dictionary<string, string> state, Dictionary<string, string> otherState, string own, string other)
        {
            if (here[0] != there[0])
            {
                yield return $"  the step: {own} {here[0]} | {other} {there[0]}";
            }

            foreach (string key in here.Concat(there).Where(l => l[0] == ' ').Select(l => l[..l.IndexOf(':')]).Distinct())
            {
                string x = state.GetValueOrDefault(key, "(none)"), y = otherState.GetValueOrDefault(key, "(none)");

                if (x != y)
                {
                    string[] xs = x.Split(" | "), ys = y.Split(" | ");
                    string[] onlyHere = xs.Except(ys).ToArray(), onlyThere = ys.Except(xs).ToArray();
                    IEnumerable<string> parts = onlyHere.Select(p => (Here: p, There: onlyThere.FirstOrDefault(q => q[..(q.IndexOf('=') + 1)] == p[..(p.IndexOf('=') + 1)] && q.Length == p.Length)))
                        .Where(p => p.There != null).Select(p => Bytes(p.Here, p.There));
                    string[] named = parts.ToArray();
                    yield return $"{key}: {own} <> {other}: " + (named.Length == onlyHere.Length && named.Length == onlyThere.Length
                        ? string.Join("; ", named)
                        : string.Join(" | ", onlyHere) + " <> " + string.Join(" | ", onlyThere));
                }
            }
        }

        // the bytes that differ of two values as long as each other: name[offset] here <> there
        private static string Bytes(string here, string there)
        {
            int start = here.IndexOf('=') + 1;
            var parts = new List<string>();

            for (int i = start; i < here.Length; i += 2)
            {
                if (string.CompareOrdinal(here, i, there, i, 2) != 0)
                {
                    parts.Add($"[{(i - start) / 2}] {here.Substring(i, 2)} <> {there.Substring(i, 2)}");
                }
            }

            return here[..Math.Max(0, start - 1)] + string.Join(", ", parts.Take(8)) + (parts.Count > 8 ? $" and {parts.Count - 8} more bytes" : null);
        }

        // ---- the scenes

        internal const uint DYING = 0x8000_0000, MOB = 0x0000_0100, ITEM = 0x4000_0100, BAG = 0x4000_0010, CORPSE = 0x4000_0050;
        internal const ushort BAG_GRAPHIC = 0x0E75, SWORD = 0x13B9, SHIRT = 0x1517, BOOK = 0x0EFA, LIGHT = 0x0A28, BOAT = 0x4000, LAMP = 0x0A22, MOUNT = 0x3EB4, CHAIR = 0x0B2C, HORSE = 0xC8;
        internal const int X = 60, Y = 100;

        private static void Login(Session s, uint player)
        {
            s.Send(new PacketBuilder(0x1B, false).U32(player).U32(0).U16(0x190).U16(X).U16(Y).U16(0).U8(3).Zero(19));
            s.Send(PlayerAt(player, X, Y));
            s.Send(Mobile(player, 0x190, X, Y, (BAG, BAG_GRAPHIC, Layer.Backpack, 0), (BAG + 1, SHIRT, Layer.Shirt, 0x21), (BAG + 2, SWORD, Layer.OneHanded, 0)));
            s.Send(new PacketBuilder(0x11, true).U32(player).Ascii("Player", 30).U16(80).U16(100).U8(0).U8(1).U8(1)
                .U16(90).U16(80).U16(70).U16(60).U16(61).U16(50).U16(51).U32(1000).U16(20).U16(100));
            s.Send(new PacketBuilder(0x72, false).U8(1).U8(0).U8(0x32).U8(0));
            if (!s.LoginCompleted)
            {
                s.Send(new PacketBuilder(0x55, false));
            }

            s.Send(new PacketBuilder(0xBF, true).U16(0x26).U8(2));
            s.Frames(4);
            s.Send(new PacketBuilder(0x72, false).U8(0).U8(0).U8(0x32).U8(0));
            Assert.Equal(player, s.World.Player.Serial);
            Assert.Equal(3, s.Mirror.GetEquipment(player).Count);
            Assert.Equal(80, s.World.Player.Hits);
        }

        // 5,000 items on the ground around the player, who then walks: the sweep takes the columns left behind, and new items,
        // mobiles and moves arrive at every step
        private static void Walk(Session s)
        {
            const int ITEMS = 5000, RANGE = 24;
            Login(s, Session.PLAYER);
            s.Send(new PacketBuilder(0xC8, false).U8(RANGE));
            uint next = ITEM;

            byte[] GroundItem(int x, int y) => Item(next, (ushort)(0x0F00 + next % 200), x, y, (int)(next % 5) - 2, 1 + (int)(next % 60), (int)(next % 7) * 0x21, (int)(next++ % 3) * 0x20);

            for (int i = 0; i < 200; i++)
            {
                s.Send(GroundItem(X - RANGE + i % 49, Y - RANGE + i / 49));
            }

            for (int sent = 200; sent < ITEMS; sent += 100)
            {
                s.Send(Group(Enumerable.Range(sent, 100).Select(i => GroundItem(X - RANGE + i % 49, Y - RANGE + i / 49 % 49))));
            }

            s.Frames(2);
            Assert.InRange(s.World.Ecs.Mirror.ItemCount, ITEMS, ITEMS + 10);

            for (int step = 1; step <= 40; step++)
            {
                int x = X + step;
                s.Send(PlayerAt(Session.PLAYER, x, Y));
                s.Send(Group(Enumerable.Range(0, 98).Select(i => GroundItem(x + RANGE, Y - RANGE + i % 49))));

                if (step % 4 == 1)
                {
                    uint mob = MOB + (uint)step;
                    s.Send(Mobile(mob, 0x190 + step % 2, x + 10, Y - 5 + step % 10, (mob + ITEM + 0x10000, SHIRT, Layer.Shirt, step), (mob + ITEM + 0x20000, SWORD, Layer.OneHanded, 0)));
                }

                for (int m = 1; m <= step; m += 4)
                {
                    s.Send(MobileMove(MOB + (uint)m, 0x190 + m % 2, X + m + 10 - (step - m) / 2, Y - 5 + m % 10, 6 | (m % 8 == 1 ? 0x80 : 0)));
                }

                s.Send(new PacketBuilder(0x1D, false).U32(next - (uint)(step * 3)));
                s.Frames(3, 60);
            }

            Assert.InRange(s.World.Ecs.Mirror.ItemCount, 4000, 6000);
            Assert.False(s.Has(ITEM), "the sweep took the first column");
            s.AssertItemsReused();
        }

        private static void Containers(Session s)
        {
            Login(s, Session.PLAYER);
            uint chest = BAG + 0x20, inner = BAG + 0x21, book = BAG + 0x22;
            s.Send(Item(chest, BAG_GRAPHIC, X + 1, Y, 0, 1, 0, 0));
            s.Send(new PacketBuilder(0x24, false).U32(chest).U16(0x3C).U16(0));
            s.Send(Contents(chest, Enumerable.Range(0, 20).Select(i => (ITEM + (uint)i, (ushort)(0xF00 + i), 1 + i))));
            s.Send(Contained(inner, BAG_GRAPHIC, 1, chest));

            // each item to the inner bag, some back, some to the ground and onto the player
            for (uint i = 0; i < 20; i++)
            {
                s.Send(Contained(ITEM + i, 0xF00 + (int)i, 1 + (int)i, inner));

                switch (i % 4)
                {
                    case 1:
                        s.Send(Contained(ITEM + i, 0xF00 + (int)i, 5, chest));

                        break;

                    case 2:
                        s.Send(Item(ITEM + i, (ushort)(0xF00 + i), X, Y + (int)i, 0, 5, 0, 0));

                        break;

                    case 3:
                        s.Send(Equip(ITEM + i, 0xF00 + (int)i, (Layer)(3 + i / 4), Session.PLAYER, 0));

                        break;
                }
            }

            // the bag's items sent again, fewer and in another order; the bag itself moves, then goes with what is in it
            s.Send(Contents(inner, new uint[] { 8, 0, 16, 4 }.Select(i => (ITEM + i, (ushort)(0xF00 + i), 9))));
            s.Send(Contained(inner, BAG_GRAPHIC, 1, BAG));
            // (moving it dropped them)
            s.Send(Contents(inner, new uint[] { 8, 0, 16, 4 }.Select(i => (ITEM + i, (ushort)(0xF00 + i), 9))));
            s.Send(new PacketBuilder(0x1D, false).U32(ITEM + 16));
            s.Frames(2);
            Assert.Equal(3, s.Mirror.GetContents(inner).Count);
            s.Send(new PacketBuilder(0x1D, false).U32(inner));
            Assert.False(s.Has(inner));
            Assert.Equal(0, s.Mirror.GetContents(inner).Count);
            s.Send(new PacketBuilder(0x24, false).U32(chest).U16(0x3C).U16(0));
            s.Frames(2);

            // a spellbook's content
            s.Send(Contained(book, BOOK, 1, BAG));
            s.Send(new PacketBuilder(0xBF, true).U16(0x1B).U16(1).U32(book).U16(BOOK).U16(1).Bytes(0xFF, 1, 0, 0x80, 7, 0, 0, 0));
            s.Send(new PacketBuilder(0xBF, true).U16(0x1B).U16(1).U32(book).U16(BOOK).U16(1).Bytes(1, 1, 0, 0, 0, 0, 0, 0));

            Assert.True(s.Mirror.TryGetEntity(book, out Record spells) && Records.Has<SpellbookContent>(spells));

            // a vendor's stock with prices; one that sorts it (0x2AF8) and one that does not
            for (uint v = 0; v < 2; v++)
            {
                uint vendor = MOB + v, stock = BAG + 0x30 + v;
                s.Send(Mobile(vendor, 0x190, X + 2, Y + (int)v, (stock, v == 0 ? (ushort)0x2AF8 : BAG_GRAPHIC, Layer.ShopBuyRestock, 0)));
                s.Send(Contents(stock, Enumerable.Range(0, 6).Select(i => (ITEM + 0x100 + v * 0x10 + (uint)i, (ushort)(0xF00 + i), 20 - i))));
                var prices = new PacketBuilder(0x74, true).U32(stock).U8(6);

                for (int i = 0; i < 6; i++)
                {
                    prices.U32((uint)(100 + i)).U8(5).Ascii("thing", 5);
                }

                s.Send(prices);
                Assert.True(s.Mirror.TryGetEntity(ITEM + 0x100 + v * 0x10, out Record sold) && Records.Has<ItemPrice>(sold));
            }

            s.Frames(3);
        }

        private static void Equipment(Session s)
        {
            Login(s, Session.PLAYER);

            for (uint m = 0; m < 6; m++)
            {
                s.Send(Mobile(MOB + m, 0x190, X + (int)m, Y + 2, Outfit(m, 8)));
            }

            s.Frames(1);

            // the same outfit again, another one, two items on one layer, items that change their wearer, and an item for a
            // wearer that is not there yet
            for (uint round = 0; round < 6; round++)
            {
                uint m = round % 6, other = (round + 1) % 6;
                s.Send(Mobile(MOB + m, 0x190, X + (int)m, Y + 2, Outfit(m, 8)));
                s.Send(Mobile(MOB + m, 0x191, X + (int)m, Y + 2, Outfit(m, 3 + (int)round)));
                s.Send(Equip(ITEM + 0x500 + round, SHIRT, Layer.Shirt, MOB + m, 0x30));
                s.Send(Equip(ITEM + 0x500 + round, SHIRT, Layer.Shirt, MOB + other, 0x31));
                s.Send(Equip(ITEM + m * 0x10, SWORD, Layer.TwoHanded, MOB + other, 0));
                s.Send(Equip(ITEM + 0x600 + round, SWORD, Layer.OneHanded, MOB + 0x40 + round, 0));
                s.Send(new PacketBuilder(0x1D, false).U32(ITEM + m * 0x10 + 1));
                s.Send(Mobile(MOB + 0x40 + round, 0x190, X, Y + 3));
                s.Frames(1);
            }

            Assert.True(s.Mirror.GetEquipment(MOB + 2).Count > 0);
            s.Send(new PacketBuilder(0x1D, false).U32(MOB + 2));
            Assert.False(s.Has(MOB + 2));
            Assert.Equal(0, s.Mirror.GetEquipment(MOB + 2).Count);
            s.Send(new PacketBuilder(0x78, true).U32(Session.PLAYER).U16(0x190).U16(X).U16(Y).U8(0).U8(3).U16(0).U8(0).U8(1).U32(0));
            s.Frames(3);
        }

        internal static (uint, ushort, Layer, int)[] Outfit(uint mobile, int items) => Enumerable.Range(0, items)
            .Select(i => (ITEM + mobile * 0x10 + (uint)i, (ushort)(0x1500 + i), (Layer)(3 + i), i % 2 * (0x10 + (int)mobile))).ToArray();

        // a mobile dies: its record moves to serial | 0x80000000 with what it wears, a corpse takes the items, and the serial
        // comes back
        private static void Death(Session s)
        {
            Login(s, Session.PLAYER);

            for (uint m = 0; m < 4; m++)
            {
                uint mob = MOB + m, corpse = CORPSE + m;
                s.Send(Mobile(mob, 0x190, X + (int)m, Y + 1, Outfit(m, 6)));
                s.Send(new PacketBuilder(0xA1, false).U32(mob).U16(100).U16(10));
                s.Send(new PacketBuilder(0x98, true).U32(mob).Ascii("mobile " + m, 30));
                s.Send(MobileMove(mob, 0x190, X + (int)m, Y + 2, 4));
                s.Frames(1);
                s.Send(new PacketBuilder(0xAF, false).U32(mob).U32(corpse).U32(m % 2));
                Assert.True(s.Has(mob | DYING) && !s.Has(mob), "the record moved to the dying serial");
                s.Send(Item(corpse, 0x2006, X + (int)m, Y + 2, 0, 0x190, 0, 0));
                s.Send(Contents(corpse, Outfit(m, 6).Select(o => (o.Item1, o.Item2, 1))));

                foreach ((uint item, ushort graphic, Layer layer, int hue) in Outfit(m, 3))
                {
                    s.Send(Equip(item, graphic, layer, corpse, hue));
                }

                s.Send(new PacketBuilder(0x1D, false).U32(mob));

                if (m % 2 == 0)
                {
                    // resurrected while the old body still falls
                    s.Send(Mobile(mob, 0x190, X + (int)m, Y + 2, Outfit(m, 2)));
                }

                s.Frames(4, 90);
                Assert.True(s.Has(mob | DYING), "the death lasts several frames");
            }

            s.Frames(30, 90);
            Assert.DoesNotContain(s.Mirror.Serials, serial => serial > DYING && serial < DYING + 0x1000);

            for (uint m = 0; m < 4; m++)
            {
                s.Send(new PacketBuilder(0x1D, false).U32(CORPSE + m));
                s.Frames(1);
            }
        }

        private static void MapChange(Session s)
        {
            Login(s, Session.PLAYER);
            Surroundings(s, 0);

            for (int map = 1; map >= 0; map--)
            {
                s.Send(new PacketBuilder(0xBF, true).U16(8).U8(map));
                Assert.Equal(map, s.World.MapIndex);
                s.Send(PlayerAt(Session.PLAYER, X + 20, Y));
                s.Frames(2);
                Surroundings(s, 20);
                s.Frames(3);
            }
        }

        private static void Surroundings(Session s, int dx)
        {
            for (uint i = 0; i < 40; i++)
            {
                s.Send(Item(ITEM + i, (ushort)(0xF00 + i), X + dx + (int)i % 7, Y + (int)i % 5, 0, 1, 0, 0));
            }

            s.Send(Contents(ITEM, Enumerable.Range(40, 8).Select(i => (ITEM + (uint)i, (ushort)(0xF00 + i), 1))));
            s.Send(Mobile(MOB, 0x190, X + dx + 1, Y, Outfit(0x20, 5)));
            s.Send(Mobile(MOB + 1, 0x191, X + dx + 2, Y, Outfit(0x21, 5)));
        }

        // the world is emptied and filled again in the same store, by another character and then by the first one
        private static void Relogin(Session s)
        {
            Login(s, Session.PLAYER);
            Surroundings(s, 0);
            s.Frames(2);
            s.Do("logout", w => w.Clear());
            Assert.Equal(0, s.Mirror.Count);
            Login(s, Session.PLAYER + 1);
            Surroundings(s, 3);
            s.Frames(2);
            // a login on top of a world
            Login(s, Session.PLAYER);
            Surroundings(s, 0);
            s.Frames(2);
        }

        private static void EffectsAndBoats(Session s)
        {
            Login(s, Session.PLAYER);
            Surroundings(s, 0);
            s.Send(Item(ITEM + 0x80, LIGHT, X, Y + 1, 0, 1, 0, 0, direction: 3));

            for (int type = 0; type <= 3; type++)
            {
                // a mobile and an item, a mobile and the ground, nothing
                s.Send(Effect(type, MOB, ITEM + 3));
                s.Send(Effect(type, ITEM + 4, MOB + 1));
                s.Send(Effect(type, 0, 0));
            }

            // a hue and a blend mode; up a slope; an item dragged from one mobile to another
            s.Send(new PacketBuilder(0xC0, false).U8(0).U32(MOB).U32(0).U16(0x36D4).U16(X).U16(Y).I8(0).U16(X + 5).U16(Y + 5).I8(20).U8(5).U8(10).U16(0).U8(0).U8(1).U32(0x44).U32(3));
            s.Send(new PacketBuilder(0x23, false).U16(0x0F10).U8(0).U16(0).U16(1).U32(MOB).U16(X).U16(Y).I8(0).U32(MOB + 1).U16(X + 2).U16(Y).I8(5));
            Assert.True(new RecordQueries(s.Mirror.Store).EffectCount >= 8);
            s.Send(new PacketBuilder(0x6E, false).U32(MOB).U16(9).U16(5).U16(1).U8(0).U8(0).U8(1));
            s.Frames(3, 60);
            s.Send(MobileMove(MOB + 1, 0x191, X + 3, Y, 2));
            s.Send(new PacketBuilder(0x1D, false).U32(ITEM + 3));
            s.Send(new PacketBuilder(0xAF, false).U32(MOB).U32(0).U32(0));
            s.Frames(12, 60);

            s.Do("smooth boats", _ => ProfileManager.CurrentProfile.UseSmoothBoatMovement = true);

            for (uint b = 0; b < 2; b++)
            {
                s.Send(Item(CORPSE + b, BOAT, X + 5 + (int)b * 10, Y, 0, 1, 0, 0, type: 2));
            }

            for (int step = 1; step <= 6; step++)
            {
                for (uint b = 0; b < 2; b++)
                {
                    int x = X + 5 + (int)b * 10 + step;
                    s.Send(new PacketBuilder(0xF6, true).U32(CORPSE + b).U8(4).U8(2).U8(2).U16(x).U16(Y).U16(step * 3).U16(2)
                        .U32(ITEM + 10 + b).U16(x + 1).U16(Y).U16(1).U32(MOB + 1).U16(x + 1).U16(Y + 1).U16(1));
                }

                Assert.True(s.Mirror.TryGetEntity(CORPSE, out Record boat) && Records.Has<BoatSteps>(boat));
                // GameScene.Update runs the boats, not World.Update
                s.Do("boats", w => w.BoatMovingManager.Update());
                s.Frames(1, 70);
                s.Do("boats", w => w.BoatMovingManager.Update());
            }

            s.Send(new PacketBuilder(0x1D, false).U32(CORPSE));
            s.Do("boats", w => w.BoatMovingManager.Update());
            s.Frames(4, 200);
        }

        // packets of every kind in a seeded random order over few serials, so that records are replaced, re-parented and
        // reused far more often than in a session
        private static void MixedTraffic(Session s)
        {
            const int MOBILES = 12, BAGS = 10, ITEMS = 60;
            var random = new Random(4711);
            Login(s, Session.PLAYER);
            uint Mob() => MOB + (uint)random.Next(MOBILES);
            int bag = 0;
            uint Bag() => ITEM + 0x1000 + (uint)(bag = random.Next(BAGS));
            uint Thing() => ITEM + (uint)random.Next(ITEMS);
            int Near() => random.Next(-8, 9);
            Layer Worn() => (Layer)random.Next(1, 0x1A);
            int dying = 0, wornLeft = 0, contentsLeft = 0;

            for (int i = 0; i < 3000; i++)
            {
                uint mob = Mob(), thing = Thing();

                switch (random.Next(24))
                {
                    case 0 or 1 or 2:
                        s.Send(Item(thing, (ushort)random.Next(0xF00, 0xF20), X + Near(), Y + Near(), random.Next(-5, 5), random.Next(1, 100), random.Next(3) * 0x21, random.Next(2) * 0x20, random.Next(8)));

                        break;

                    case 3 or 4 or 5:
                        s.Send(Contained(thing, random.Next(0xF00, 0xF20), random.Next(1, 100), Bag()));

                        break;

                    case 6 or 7 or 8:
                        s.Send(Equip(thing, random.Next(0x1500, 0x1510), Worn(), mob, random.Next(3) * 0x21));

                        break;

                    case 9 or 10:
                        s.Send(Mobile(mob, 0x190 + random.Next(2), X + Near(), Y + Near(),
                            Enumerable.Range(0, random.Next(6)).Select(_ => (Thing(), (ushort)random.Next(0x1500, 0x1510), Worn(), random.Next(2) * 0x44)).DistinctBy(t => t.Item1).ToArray()));

                        break;

                    case 11 or 12:
                        s.Send(MobileMove(mob, 0x190, X + Near(), Y + Near(), random.Next(8)));

                        break;

                    case 13:
                        s.Send(Item(Bag(), BAG_GRAPHIC, X + Near(), Y + Near(), 0, 1, 0, 0));

                        break;

                    case 14:
                        // only into a bag of a lower number: no circles
                        uint moved = Bag();
                        s.Send(bag == 0 ? Contained(moved, BAG_GRAPHIC, 1, BAG) : Contained(moved, BAG_GRAPHIC, 1, ITEM + 0x1000 + (uint)random.Next(bag)));

                        break;

                    case 15:
                        s.Send(Contents(Bag(), Enumerable.Range(0, random.Next(1, 9)).Select(_ => Thing()).Distinct().Select(t => (t, (ushort)random.Next(0xF00, 0xF20), random.Next(1, 50)))));

                        break;

                    case 16:
                        uint gone = random.Next(4) switch { 0 => mob, 1 => Bag(), _ => thing };
                        bool wore = s.Mirror.GetEquipment(gone).Count > 0, held = s.Mirror.GetContents(gone).Count > 0;
                        s.Send(new PacketBuilder(0x1D, false).U32(gone));
                        wornLeft += wore && !s.Has(gone) ? 1 : 0;
                        contentsLeft += held && !s.Has(gone) ? 1 : 0;

                        break;

                    case 17:
                        s.Send(new PacketBuilder((byte)(0xA1 + random.Next(3)), false).U32(mob).U16(100).U16(random.Next(100)));

                        break;

                    case 18:
                        s.Send(new PacketBuilder(0x98, true).U32(random.Next(2) == 0 ? mob : thing).Ascii("name " + random.Next(5), 30));

                        break;

                    case 19:
                        uint corpse = CORPSE + (uint)random.Next(4);
                        s.Send(new PacketBuilder(0xAF, false).U32(mob).U32(corpse).U32(0));
                        dying += s.Has(mob | DYING) ? 1 : 0;
                        s.Send(Item(corpse, 0x2006, X + Near(), Y + Near(), 0, 0x190, 0, 0));

                        break;

                    case 20:
                        s.Send(Effect(random.Next(4), random.Next(2) == 0 ? mob : thing, random.Next(2) == 0 ? Mob() : Thing()));

                        break;

                    case 21:
                        s.Send(new PacketBuilder(0x24, false).U32(Bag()).U16(0x3C).U16(0));

                        break;

                    case 22 when random.Next(20) == 0:
                        s.Send(new PacketBuilder(0xBF, true).U16(8).U8(1 - s.World.MapIndex));

                        break;

                    default:
                        s.Frames(1, (uint)random.Next(10, 120));

                        break;
                }
            }

            Assert.True(dying > 10 && wornLeft > 5 && contentsLeft > 5, $"{dying} deaths, {wornLeft} wearers and {contentsLeft} containers deleted with their items");
            s.AssertItemsReused();
        }

        // the client lifts an item: it leaves the world at the next frame (World.ObjectToRemove), and the server places or
        // refuses it
        private static void PickingUp(Session s)
        {
            Login(s, Session.PLAYER);
            uint chest = BAG + 0x20;
            s.Send(Item(chest, BAG_GRAPHIC, X + 1, Y, 0, 1, 0, 0));
            s.Send(Contents(chest, Enumerable.Range(0, 6).Select(i => (ITEM + (uint)i, (ushort)(0xF00 + i), 1))));
            s.Send(Item(ITEM + 10, 0x0F20, X, Y + 1, 0, 1, 0x21, 0));

            void Lift(uint serial)
            {
                s.Do($"pick up 0x{serial:X8}", w => Assert.True(GameActions.PickUp(w, serial, 0, 0, 1)));
                Assert.Equal(serial, s.World.ObjectToRemove);
                Assert.True(s.Has(serial));
            }

            void Removed(uint serial)
            {
                s.Frames(1);
                Assert.False(s.Has(serial));
                Assert.Equal(0u, s.World.ObjectToRemove);
            }

            // out of the chest into the backpack, from the ground onto the player
            Lift(ITEM + 1);
            Removed(ITEM + 1);
            Assert.Equal(5, s.Mirror.GetContents(chest).Count);
            s.Send(Contained(ITEM + 1, 0xF01, 1, BAG));
            s.Send(new PacketBuilder(0x29, false));
            Assert.True(s.Has(ITEM + 1));
            Lift(ITEM + 10);
            Removed(ITEM + 10);
            s.Send(Equip(ITEM + 10, 0x0F20, Layer.Ring, Session.PLAYER, 0x21));
            s.Send(new PacketBuilder(0x29, false));
            // refused after the removal: from the hand, out of the chest
            Lift(BAG + 2);
            Removed(BAG + 2);
            s.Send(new PacketBuilder(0x27, false).U8(5));
            Assert.True(s.Has(BAG + 2));
            Lift(ITEM + 2);
            Removed(ITEM + 2);
            s.Send(new PacketBuilder(0x27, false).U8(5));
            // refused before it: the item never leaves
            Lift(ITEM + 3);
            s.Send(new PacketBuilder(0x27, false).U8(5));
            s.Frames(1);
            Assert.True(s.Has(ITEM + 3));
            // the container itself goes with what is in it; and one the server deletes first
            Lift(chest);
            Removed(chest);
            Assert.Equal(0, s.Mirror.GetContents(chest).Count);
            s.Send(new PacketBuilder(0x29, false));
            Lift(ITEM + 1);
            s.Send(new PacketBuilder(0x1D, false).U32(ITEM + 1));
            Removed(ITEM + 1);
            s.Frames(2);
        }

        // what the draw path keeps in the records: equipment slots, the selected animation and the render state, for bodies of
        // every kind, moving, riding, sitting, hidden, at war, dead
        private static void DrawnState(Session s)
        {
            Login(s, Session.PLAYER);
            uint worn = ITEM;
            s.Do("learned step paces", _ => StepDrain.OverrideForTests = StepDrain.SlowOverrideForTests = true);
            // an item that can be damaged, and a corpse that fell the other way
            s.Send(Item(CORPSE + 1, 0x0F30, X, Y, 0, 1, 0, 0, type: 3));
            s.Send(Item(CORPSE + 2, 0x2006, X + 1, Y, 0, 0x190, 0, 0, direction: 0x83));

            (uint, ushort, Layer, int)[] Dressed(int seed, bool rides, bool lamp)
            {
                var all = new List<(uint, ushort, Layer, int)>();

                foreach (Layer layer in Enum.GetValues<Layer>().Distinct().Where(l => l >= Layer.OneHanded && l <= Layer.Legs && l != Layer.Backpack))
                {
                    ushort graphic = lamp && (layer == Layer.TwoHanded || layer == Layer.OneHanded && seed == 3) ? (seed % 4 == 1 ? LAMP : LIGHT) : (ushort)(0x1500 + ((int)layer + seed) % 16);
                    all.Add((worn++, graphic, layer, ((int)layer + seed) % 3 * 0x21));
                }

                if (rides)
                {
                    all.Add((worn++, MOUNT, Layer.Mount, 0x44));
                }

                return all.ToArray();
            }

            s.Send(Item(CORPSE, CHAIR, X + 6, Y + 2, 0, 1, 0, 0));
            (int Flags, int Body)[] kinds = { (0, 0x190), (0x02, 0x191), (0x80, 0x190), (0x40, 0x190), (0x04, 0x190), (0x01, 0x191), (0, 0x190), (0, 0x29A), (0x02, 0x29B), (0, HORSE), (0, 0x192) };

            for (int m = 0; m < kinds.Length; m++)
            {
                s.Send(MobileWith(kinds[m].Flags, MOB + (uint)m, kinds[m].Body, X + m, Y + 2, Dressed(m, m % 4 == 0 && m != 8, m % 2 == 1)));
            }

            s.Frames(3, 60);
            Assert.True(Slots(MOB).Count > 10 && Slots(MOB).Mounted);
            Assert.True((Drawn(MOB).Flags & AnimStateFlags.MountDrawn) != 0 && Drawn(MOB).MountBody == HORSE);
            Assert.True((Drawn(MOB + 6).Flags & AnimStateFlags.Sitting) != 0, "sits on the chair");
            Assert.Contains(Enumerable.Range(0, Slots(MOB).Count), i => Slots(MOB).Slots[i] is { ConvColor: 0x35 } slot && (slot.Bits & EquipSlotBits.Converted) != 0);

            // they walk, one by one step or two in a frame, and turn
            for (int step = 1; step <= 6; step++)
            {
                for (int m = 0; m < kinds.Length; m++)
                {
                    s.Send(MobileMove(MOB + (uint)m, kinds[m].Body, X + m + (m % 2 == 0 ? step : 0), Y + 2 + (m % 2 == 0 ? 0 : step), (m % 2 == 0 ? 2 : 4) | (m % 3 == 0 ? 0x80 : 0)));
                }

                s.Frames(step % 3 + 1, 70);
            }

            Assert.True((Drawn(MOB + 1).Flags & AnimStateFlags.Walking) != 0);

            // a steady walk uphill, slower than the table: the pace is learned and the steps last as long
            for (int step = 1; step <= 14; step++)
            {
                s.Send(new PacketBuilder(0x77, false).U32(MOB + 6).U16(0x190).U16(X + 12 - step).U16(Y + 2).I8(step * 2).U8(6).U16(0x83EA).U8(0).U8(1));
                s.Frames(6, 90);

                if (step == 5)
                {
                    // follows the walker, between the tiles too
                    s.Send(Effect(3, MOB + 6, 0));
                }
            }

            Assert.True(s.Mirror.TryGetEntity(MOB + 6, out Record walker) && Records.GetCold<Steps>(walker).Cadence.Count > 0);

            // the server's animations, forward, backward and repeated; the mount and a glove go; one dies
            for (uint m = 0; m < 4; m++)
            {
                s.Send(new PacketBuilder(0x6E, false).U32(MOB + m).U16(9 + (int)m).U16(5).U16(1 + (int)m).U8((int)m % 2).U8((int)m / 2).U8((int)m));
            }

            s.Frames(5, 90);
            uint mount = Slots(MOB).MountItem;
            s.Send(new PacketBuilder(0x1D, false).U32(mount));
            s.Send(new PacketBuilder(0x1D, false).U32(Slots(MOB + 1).Slots[3].Item));
            s.Send(new PacketBuilder(0xAF, false).U32(MOB + 3).U32(0).U32(0));
            s.Frames(6, 90);
            Assert.False(Slots(MOB).Mounted);
            s.Send(MobileMove(MOB + 1, 0x192, X + 1, Y + 8, 4));
            // one held at a frame
            s.Send(new PacketBuilder(0xBF, true).U16(0x2B).U16((int)MOB + 5).U8(4).U8(2));
            s.Frames(2);
            // the visual facts of the bodies, which keep the selection by the original rules beside the drawn one; and the shared
            // table of drawing orders is full and has none of them, so that an outfit keeps its order in the record
            s.Do("render metadata", _ =>
            {
                Settings.GlobalSettings.RenderMetadata = true;
                Assets.SetDirectionOrders(ushort.MaxValue);
            });
            s.Send(MobileWith(0, MOB + 7, 0x29A, X + 7, Y + 8, Dressed(1, false, false)));
            s.Send(MobileWith(0, MOB + 6, 0x190, X + 8, Y + 8, Dressed(2, false, true)));
            s.Frames(3);
            Assert.True(Slots(MOB + 7).CanonicalCount > 0);
            // idle long enough to fidget
            s.Frames(12, 4000);

            EquipmentSlots Slots(uint serial) => s.Mirror.TryGetEntity(serial, out Record e) ? Records.GetCold<EquipmentSlots>(e) : default;
            AnimationState Drawn(uint serial) => s.Mirror.TryGetEntity(serial, out Record e) ? Records.GetCold<AnimationState>(e) : default;
        }

        // ---- the packets (ReplayAcrossStoresTests sends them too)

        internal static PacketBuilder PlayerAt(uint player, int x, int y) =>
            new PacketBuilder(0x20, false).U32(player).U16(0x190).U8(0).U16(0).U8(0).U16(x).U16(y).U16(0).U8(2).I8(0);

        internal static byte[] Item(uint serial, ushort graphic, int x, int y, int z, int amount, int hue, int flags, int direction = 0, int type = 0) =>
            new PacketBuilder(0xF3, false).U16(1).U8(type).U32(serial).U16(graphic).U8(0).U16(amount).U16(amount).U16(x).U16(y).I8(z).U8(direction).U16(hue).U8(flags).U16(0).Build();

        internal static PacketBuilder Group(IEnumerable<byte[]> items)
        {
            byte[][] all = items.ToArray();
            var group = new PacketBuilder(0xF7, true).U16(all.Length);

            foreach (byte[] item in all)
            {
                group.Bytes(item);
            }

            return group;
        }

        internal static PacketBuilder Mobile(uint serial, int body, int x, int y, params (uint Serial, ushort Graphic, Layer Layer, int Hue)[] worn) =>
            MobileWith(0, serial, body, x, y, worn);

        internal static PacketBuilder MobileWith(int flags, uint serial, int body, int x, int y, params (uint Serial, ushort Graphic, Layer Layer, int Hue)[] worn)
        {
            var p = new PacketBuilder(0x78, true).U32(serial).U16(body).U16(x).U16(y).I8(0).U8(1).U16(0x83EA).U8(flags).U8(1 + (int)(serial % 3));

            foreach ((uint item, ushort graphic, Layer layer, int hue) in worn)
            {
                p.U32(item).U16(graphic | (hue != 0 ? 0x8000 : 0)).U8((int)layer);

                if (hue != 0)
                {
                    p.U16(hue);
                }
            }

            return p.U32(0);
        }

        internal static PacketBuilder MobileMove(uint serial, int body, int x, int y, int direction) =>
            new PacketBuilder(0x77, false).U32(serial).U16(body).U16(x).U16(y).I8(0).U8(direction).U16(0x83EA).U8(0).U8(1);

        internal static PacketBuilder Equip(uint serial, int graphic, Layer layer, uint wearer, int hue) =>
            new PacketBuilder(0x2E, false).U32(serial).U16(graphic).U8(0).U8((int)layer).U32(wearer).U16(hue);

        internal static PacketBuilder Contained(uint serial, int graphic, int amount, uint container) =>
            new PacketBuilder(0x25, false).U32(serial).U16(graphic).U8(0).U16(amount).U16(12).U16(13).U8(0).U32(container).U16(2);

        internal static PacketBuilder Contents(uint container, IEnumerable<(uint Serial, ushort Graphic, int Amount)> items)
        {
            var all = items.ToArray();
            var p = new PacketBuilder(0x3C, true).U16(all.Length);

            foreach ((uint serial, ushort graphic, int amount) in all)
            {
                p.U32(serial).U16(graphic).U8(0).U16(amount).U16(20).U16(30).U8(0).U32(container).U16(0);
            }

            return p;
        }

        internal static PacketBuilder Effect(int type, uint source, uint target) =>
            new PacketBuilder(0x70, false).U8(type).U32(source).U32(target).U16(0x36D4).U16(X).U16(Y).I8(0).U16(X + 5).U16(Y + 5).I8(0).U8(5).U8(10).U16(0).U8(0).U8(1);

        // ---- a client without a window, and its state

        // what the renderer does to the records of the mobiles in view (here: of all): the fade-in, then the sampling and
        // selection, then the mirror bit
        internal static void DrawMobiles(World world)
        {
            foreach (Mobile mobile in world.Mobiles.Values)
            {
                mobile.AlphaHue = (byte)Math.Min(0xFF, mobile.AlphaHue + 60);
                world.Ecs.Animation.Update(world, mobile);

                // both renderers keep the mirror bit in the object, and the next sample starts from it
                if (world.Ecs.Mirror.TryGetEntity(mobile.Serial, out Record drawn))
                {
                    mobile.ViewFlipped = (Records.GetCold<AnimationState>(drawn).Flags & AnimStateFlags.Mirror) != 0;
                }
            }
        }

        /// <summary>What the client would read from a pack: tiles, animations, a chair, visual facts of two bodies.</summary>
        internal sealed class Assets : IDisposable
        {
            private readonly Settings _settings = Settings.GlobalSettings;
            private readonly StaticTiles[] _statics = ClassicUO.Game.Map.Chunk.StaticTileData;
            private readonly GameSeam _seam;

            public Assets()
            {
                Settings.GlobalSettings = new Settings();
                _seam = new GameSeam(mapBlocks: 32, facets: 2);
                StaticTiles[] statics = _seam.Game.UO.FileManager.TileData.StaticData;
                ClassicUO.Game.Map.Chunk.StaticTileData = statics;
                statics[LIGHT] = new StaticTiles((ulong)TileFlag.LightSource, 1, 0, 0, 0, 0, 0, 1, "light");
                statics[BAG_GRAPHIC] = new StaticTiles((ulong)TileFlag.Container, 1, 0, 0, 0, 0, 0, 1, "bag");
                statics[LAMP] = new StaticTiles((ulong)TileFlag.LightSource, 1, 0, 0, 599, 0, 0, 1, "lamp");
                statics[MOUNT] = new StaticTiles(0, 1, 0, 0, HORSE, 0, 0, 1, "horse");
                statics[SWORD] = new StaticTiles(0, 1, 0, 0, 598, 0, 0, 1, "sword");

                for (int i = 0; i < 16; i++)
                {
                    statics[0x1500 + i] = new StaticTiles((ulong)(i % 3 == 0 ? TileFlag.PartialHue : 0), 1, 0, 0, (ushort)(500 + i), 0, 0, 1, "clothes");
                }

                PackAssets pack = _seam.Game.UO.FileManager.Pack;
                var poses = new RenderPoses(new[] { 0x29A, 0x190 }.Select(body => new RenderPoseRecord((ushort)body, PoseKind.Live, null, null, null, 0, null,
                    new(PoseVisualFields.VisualBodyKind, 0, VisualBodyKind: VisualBodyKind.Human))).ToArray(), RenderProfiles.Empty);
                typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses));
                SetAnimations(_seam.Game.UO.FileManager.Animations);
                // the frame counts from those tables, as with the Gpu renderer: the other one decodes and uploads the frames
                ChairTable.Table[CHAIR] = new AnimationsLoader.SittingInfoData(CHAIR, 2, 4, 6, 0, 5, 6, false);
                AnimFrameCount.OnOverride = true;
                AnimFrameCount.GpuWorld = true;
                SetDirectionOrders(0);
            }

            /// <summary>The shared table of drawing orders without an entry, and how many it says it has: every scene starts with 0, so
            /// that its hash does not depend on the scenes before it.</summary>
            public static void SetDirectionOrders(int count)
            {
                typeof(EquipDirOrders).GetField("_count", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, count);
                ((Dictionary<ulong, int>)typeof(EquipDirOrders).GetField("_byHash", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)).Clear();
            }

            private static void SetAnimations(AnimationsLoader loader)
            {
                // a human's piece of clothing that is drawn with another body and in the conversion's own color
                var conversions = (Dictionary<ushort, Dictionary<ushort, EquipConvData>>)loader.EquipConversions;
                conversions[0x190] = new Dictionary<ushort, EquipConvData> { [501] = new EquipConvData(502, 502, 0x35) };
                var bodies = new AnimBodyEntry[0x1000];
                var directions = new List<AnimDirEntry>();
                int frames = 0;

                for (int body = 0; body < bodies.Length; body++)
                {
                    bodies[body].AliasBody = bodies[body].CorpseBody = AnimConst.NoBody;
                }

                foreach (int body in new[] { 0x190, 0x191, 0x192, 0x29A, 0x29B, HORSE }.Concat(Enumerable.Range(500, 16)))
                {
                    bodies[body].Type = body == HORSE ? AnimType.Animal : body is 0x29A or 0x29B ? AnimType.Equipment : AnimType.Human;
                    bodies[body].FirstDir = (uint)directions.Count;
                    bodies[body].ActionCount = 80;

                    for (int i = 0; i < 80 * AnimConst.Directions; i++)
                    {
                        // no two neighbours have the same count
                        int count = 3 + i % 7;
                        directions.Add(new AnimDirEntry { FirstFrame = (uint)frames, FrameCount = (ushort)count });
                        frames += count;
                    }
                }

                loader.SetTablesForTests(bodies, directions.ToArray(), new AnimFrameEntry[frames]);
            }

            public void Dispose()
            {
                ChairTable.Table.Remove(CHAIR);
                SetDirectionOrders(0);
                AnimFrameCount.OnOverride = null;
                AnimFrameCount.GpuWorld = false;
                ClassicUO.Game.Map.Chunk.StaticTileData = _statics;
                _seam.Dispose();
                Settings.GlobalSettings = _settings;
            }
        }

        private sealed class Session : IDisposable
        {
            public const uint PLAYER = 1;

            private readonly string _scene;
            private readonly Coverage _coverage;
            private readonly HashSet<uint> _parents = new HashSet<uint>();
            private readonly Dictionary<string, int> _covered = new Dictionary<string, int>();
            private readonly uint _ticks = Time.Ticks;
            private readonly float _delta = Time.Delta;
            private readonly int? _frameDelay = ClassicUO.Game.GameObjects.Mobile.FrameDelayOverride;
            private readonly Assets _assets;
            private readonly ReplayOfflineHost _host;
            private readonly PacketsTable _lengths = new PacketsTable(PacketPipe.Version);
            private readonly ReplayCanonicalBuffer _bytes = new ReplayCanonicalBuffer(1 << 16), _part = new ReplayCanonicalBuffer(1 << 16);
            private readonly TextWriter _steps;
            private readonly Dictionary<string, byte[]> _dumped = new Dictionary<string, byte[]>();
            private readonly HashSet<string> _present = new HashSet<string>();
            private byte[] _chain = Array.Empty<byte>();
            private ulong _sequence;
            private int _step;

            private uint _nextDelete;
            private readonly Action<World, WorldStage, bool> _runStage =
                typeof(World).GetMethod("RunStage", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate<Action<World, WorldStage, bool>>();

            public World World { get; } = new World { WarmupDone = true };

            public bool LoginCompleted => _host.LoginCompleted;

            public WorldMirror Mirror => World.Ecs.Mirror;

            public bool Has(uint serial) => Mirror.TryGetEntity(serial, out _);

            public void AssertItemsReused() => Assert.True(World.ItemPoolIfCreated?.Reused > 0, "the item pool handed no item out again");

            public Session(string scene, Coverage coverage, string dump = null)
            {
                _scene = scene;
                _coverage = coverage;
                _assets = new Assets();
                Time.Delta = 0.05f;
                coverage.TakeCreationValues();
                Time.Ticks = 100_000;
                ClassicUO.Game.GameObjects.Mobile.FrameDelayOverride = 16;

                var definitions = new[] { new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x1B, _lengths.GetPacketLength(0x1B)) };
                ReplayHeader header = ReplayFormatTests.Header() with
                {
                    WireVersion = new(7, 0, 13, 0), PacketTable = definitions, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(definitions),
                    Bootstrap = new(PLAYER, 0, 0, 0, 0, true)
                };

                // the host cuts the client off from the network, the sound, the gumps and the disk; the packets go past its
                // policy, which is about what a recording may hold
                _host = new ReplayOfflineHost(World, new Profile(), 1 << 18, 1 << 24);
                _host.Begin(header);
                _bytes.Actions = _part.Actions = new ReplayClientActions(_host, header);

                dump ??= DumpFolder is { } folder ? Path.Combine(folder, Records.HandleTypeName) : null;

                if (dump != null)
                {
                    Directory.CreateDirectory(dump);
                    _steps = File.CreateText(Path.Combine(dump, scene + ".txt"));
                }
            }

            public void Send(PacketBuilder packet) => Send(packet.Build());

            public void Send(byte[] packet)
            {
                int length = _lengths.GetPacketLength(packet[0]);
                Assert.True(length == -1 || length == packet.Length, $"0x{packet[0]:X2} has {length} bytes, not {packet.Length}");
                _host.BeginClientAction(++_sequence);
                PacketHandlers.Handler.DispatchDecoded(World, packet, length == -1 ? 3 : 1);
                Note($"0x{packet[0]:X2}", packet);
            }

            public void Frames(int count, uint milliseconds = 50)
            {
                for (int i = 0; i < count; i++)
                {
                    Time.Ticks += milliseconds;
                    Do("frame", Update);
                    Do("draw", DrawMobiles);
                }
            }

            // World.Update without its first stage: that prefetches art and animation frames into atlases, for which this client has
            // no device
            private void Update(World world)
            {
                bool delete = _nextDelete < Time.Ticks;

                if (delete)
                {
                    _nextDelete = Time.Ticks + 50;
                }

                foreach (WorldStage stage in new[] { WorldStage.ObjectToRemove, WorldStage.Mobiles, WorldStage.ActiveItems, WorldStage.EffectsText, WorldStage.EcsBookkeeping })
                {
                    _runStage(world, stage, delete);
                }
            }

            public void Do(string what, Action<World> action)
            {
                _host.BeginClientAction(++_sequence);
                action(World);
                Note(what);
            }

            /// <summary>The scene, its steps and the chain of their hashes.</summary>
            public string Result() => $"{_scene}: {_step} steps, {Convert.ToHexStringLower(_chain)}";

            private void Note(string what, byte[] packet = null)
            {
                _step++;
                _steps?.WriteLine($"{_step} {what} {(packet != null ? Convert.ToHexStringLower(packet.AsSpan(0, Math.Min(packet.Length, 64))) : null)}");
                _chain = SHA256.HashData(_chain.Concat(Fingerprint()).ToArray())[..16];
            }

            // one line for what this step changed or removed; describe is asked only then
            private void Dump(string what, Func<string> describe = null)
            {
                _present.Add(what);

                if (!_dumped.TryGetValue(what, out byte[] last) || !_bytes.Written.SequenceEqual(last))
                {
                    _dumped[what] = _bytes.Written.ToArray();
                    _steps.WriteLine($"  {what}: {(describe != null ? describe() : Convert.ToHexStringLower(_dumped[what]))}");
                }
            }

            private void DumpRemoved()
            {
                foreach (string gone in _dumped.Keys.Where(k => !_present.Contains(k)).ToArray())
                {
                    _dumped.Remove(gone);
                    _steps.WriteLine($"  {gone}: (gone)");
                }

                _present.Clear();
            }

            private string Describe(Record record)
            {
                var parts = new List<string>();

                foreach (DataKind kind in DataKind.All)
                {
                    if (kind.SeamValue(record) is { } value)
                    {
                        _part.Clear();
                        typeof(ReplayComponentCodec).GetMethod("Write", BindingFlags.Static | BindingFlags.NonPublic, new[] { typeof(ReplayCanonicalBuffer), kind.Type.MakeByRefType() })
                            .Invoke(null, new[] { _part, value });
                        parts.Add($"{kind.Type.Name}={Convert.ToHexStringLower(_part.Written)}");
                    }
                }

                parts.AddRange(TagKind.All.Where(t => t.OnSeam(record)).Select(t => t.Type.Name));

                return string.Join(" | ", parts);
            }

            // Everything the store holds, read through the seam: the serial map in its order with every component and tag of each
            // record, each parent's children in their order, the effects, the active items, the counts, and what the queries
            // find (as sums: their order is the store's own).
            private byte[] Fingerprint()
            {
                WorldMirror mirror = World.Ecs.Mirror;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                _bytes.Actions.ObserveWorld();

                void Add(string what, Record record = default)
                {
                    hash.AppendData(_bytes.Written);

                    if (!Records.IsNull(record))
                    {
                        See(what, record);
                    }

                    if (_steps != null)
                    {
                        Dump(what, Records.IsNull(record) ? null : () => Describe(record));
                    }

                    _bytes.Clear();
                }

                _bytes.Value(mirror.Count);
                _bytes.Value(mirror.ItemCount);
                _bytes.Value(mirror.MobileCount);
                _bytes.Value(mirror.ItemOffsetCount);
                _bytes.Value(mirror.Epoch);
                _bytes.Value(mirror.ChildStamp);
                _bytes.Value(mirror.EquipChanges);
                _bytes.Value(mirror.ItemWrites);
                _bytes.Value(mirror.WornWrites);
                Add("counts");

                foreach (uint serial in mirror.Serials)
                {
                    Assert.True(mirror.TryGetEntity(serial, out Record record));
                    var handle = (GameEntity)mirror.GetHandle(serial);
                    _bytes.Value(serial);
                    _bytes.Value(handle?.Serial ?? 0);
                    _bytes.Value(handle != null && ReferenceEquals(handle, World.Get(serial)));
                    ReplayComponentCodec.Write(_bytes, record);
                    Add($"0x{serial:X8}", record);

                    if (mirror.ParentOf(serial) is var parent && parent != WorldMirror.NO_CONTAINER)
                    {
                        _parents.Add(parent);
                    }
                }

                if (_steps != null)
                {
                    // the order of the map is hashed with the records; only the dump needs it by itself
                    _bytes.Bytes(SHA256.HashData(MemoryMarshal.AsBytes<uint>(mirror.Serials.ToArray())));
                    Dump("serial order");
                    _bytes.Clear();
                }

                // every record, and every serial that was a parent at any step before: a store that kept a child too long shows
                foreach (uint parent in mirror.Serials.Concat(_parents.Where(p => !mirror.TryGetEntity(p, out _))))
                {
                    RecordSet equipment = mirror.GetEquipment(parent), contents = mirror.GetContents(parent);

                    if (equipment.Count != 0 || contents.Count != 0)
                    {
                        _bytes.Value(parent);
                        Children(equipment);
                        Children(contents);
                        Add($"children of 0x{parent:X8}");
                    }
                }

                int effects = 0;

                for (GameEffect effect = World.Effects.Items; effect != null; effect = (GameEffect)effect.Next)
                {
                    ReplayComponentCodec.Write(_bytes, effect.EcsEntity);
                    Add($"effect {effects++}", effect.EcsEntity);
                }

                foreach (Item item in World.ActiveItems)
                {
                    ReplayComponentCodec.Write(_bytes, World.ActiveItemEntryOf(item));
                    Add($"active item 0x{item.Serial:X8}", World.ActiveItemEntryOf(item));
                }

                Queries(mirror);
                Add("queries");

                if (_steps != null)
                {
                    DumpRemoved();
                }

                return hash.GetHashAndReset();
            }

            private void Children(RecordSet children)
            {
                _bytes.Value(children.Count);

                foreach (Record child in children)
                {
                    _bytes.Value(Records.Get<Serial>(child).Value);
                }
            }

            private void Queries(WorldMirror mirror)
            {
                var queries = new RecordQueries(mirror.Store);
                _bytes.Value(queries.ActiveEntryCount);
                _bytes.Value(queries.EffectCount);
                _bytes.Value(queries.ItemActiveCount);

                var found = new List<uint>();
                var others = new List<uint>();

                foreach (Record e in queries.DirtyEquipment())
                {
                    found.Add(Records.Get<Serial>(e).Value);
                }

                Sum(found);

                // a range of -1: every one is beyond it
                var sweep = new RangeSweepSystem(mirror.Store);
                sweep.CollectItems(0, 0, -1, found);
                _bytes.Value(sweep.Scanned);
                Sum(found);
                sweep.CollectMobiles(0, 0, -1, 0, found, others);
                _bytes.Value(sweep.Scanned);
                Sum(found);
                Sum(others);
                sweep.CollectAllies((byte)NotorietyFlag.Ally, found);
                Sum(found);

                var clock = new MobileClockSystem(mirror.Store);
                clock.CollectDue(Time.Ticks, found);
                _bytes.Value(clock.Scanned);
                _bytes.Value(clock.NextVisualTick);
                Sum(found);

                var sprites = new MirrorSpriteExtract(mirror.Store);

                foreach (ref readonly MirrorSprite sprite in sprites.Run(0, 0, ushort.MaxValue))
                {
                    found.Add(unchecked(sprite.Serial * 31 + sprite.Graphic + (uint)(sprite.X << 16) + sprite.Y + (uint)sprite.Kind));
                }

                Sum(found);
            }

            private void Sum(List<uint> serials)
            {
                ulong sum = 0;

                foreach (uint serial in serials)
                {
                    sum += (serial + 1UL) * 0x9E3779B97F4A7C15UL ^ serial;
                }

                _bytes.Value(serials.Count);
                _bytes.Value(sum);
                serials.Clear();
            }

            // only a record whose bytes changed can add to the coverage
            private void See(string what, Record record)
            {
                var hash = new HashCode();
                hash.AddBytes(_bytes.Written);
                int code = hash.ToHashCode();

                if (!_covered.TryGetValue(what, out int last) || last != code)
                {
                    _covered[what] = code;
                    _coverage.See(record);
                }
            }

            public void Dispose()
            {
                _steps?.Dispose();

                try
                {
                    _host?.Dispose();
                }
                finally
                {
                    StepDrain.OverrideForTests = StepDrain.SlowOverrideForTests = null;
                    _assets.Dispose();
                    Time.Ticks = _ticks;
                    Time.Delta = _delta;
                    ClassicUO.Game.GameObjects.Mobile.FrameDelayOverride = _frameDelay;
                }
            }
        }

        /// <summary>
        /// Whether the scenes reach every tag and every field of every component, down to the fields of nested structs and the
        /// elements of inline arrays (one element is enough). A field counts when some record had a value in it that no record has
        /// at creation. A field whose creation value depends on the clock or on a random draw counts only when it changed in a
        /// record that is still the same one. So a store that lost the value changes the hash; a store that mixed up two records
        /// with equal values does not.
        /// </summary>
        private sealed class Coverage
        {
            // fields no scene reaches, each with its reason
            private static readonly Dictionary<string, string> NotReached = new Dictionary<string, string>
            {
                ["Steps.Head"] = "the client writes only 0: Mobile.RemoveFirstStep shifts the ring",
                ["MobileInputs.WalkingDelay"] = "one of two constants, and both are 150",
            };

            // set by the scenes, but the codec leaves it out, so the hash says nothing about it
            private static readonly Dictionary<string, string> NotHashed = new Dictionary<string, string>
            {
                ["ActiveItemEntry.Handle"] = "an index into the World's table of objects, which differs from run to run",
            };

            private sealed record Leaf(DataKind Kind, string Name, FieldInfo[] Path);

            private readonly List<Leaf> _fields = new List<Leaf>();
            private readonly HashSet<string> _tags = new HashSet<string>(TagKind.All.Select(t => t.Type.Name));
            private readonly Dictionary<(Record, string), object> _first = new Dictionary<(Record, string), object>();
            private Dictionary<string, HashSet<object>> _creation;
            private HashSet<string> _drawn;

            public Coverage()
            {
                foreach (DataKind kind in DataKind.All)
                {
                    AddLeaves(kind, kind.Type, kind.Type.Name, Array.Empty<FieldInfo>());
                }

                Assert.True(NotHashed.Keys.All(n => _fields.RemoveAll(f => f.Name == n) == 1));
            }

            private void AddLeaves(DataKind kind, Type type, string name, FieldInfo[] path)
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    bool element = InlineLength(type) > 0;
                    string fieldName = element ? name + "[]" : name + "." + field.Name;
                    FieldInfo[] fieldPath = path.Append(field).ToArray();
                    Type of = field.FieldType;

                    if (of.IsValueType && !of.IsPrimitive && !of.IsEnum && of != typeof(Record))
                    {
                        AddLeaves(kind, of, fieldName, fieldPath);
                    }
                    else
                    {
                        _fields.Add(new Leaf(kind, fieldName, fieldPath));
                    }
                }
            }

            private static int InlineLength(Type type) => type.GetCustomAttribute<System.Runtime.CompilerServices.InlineArrayAttribute>()?.Length ?? 0;

            private static object[] Elements<TArray, TElement>(object array) where TArray : struct
            {
                var copy = (TArray)array;
                var elements = new object[InlineLength(typeof(TArray))];

                for (int i = 0; i < elements.Length; i++)
                {
                    elements[i] = System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.CompilerServices.Unsafe.As<TArray, TElement>(ref copy), i);
                }

                return elements;
            }

            // the field's values in a component: one, or one per element of the arrays on the way to it
            private static IEnumerable<object> Values(object holder, FieldInfo[] path)
            {
                IEnumerable<object> values = new[] { holder };

                foreach (FieldInfo field in path)
                {
                    Type type = field.DeclaringType;

                    if (InlineLength(type) > 0)
                    {
                        var elements = typeof(Coverage).GetMethod(nameof(Elements), BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(type, field.FieldType).CreateDelegate<Func<object, object[]>>();
                        values = values.SelectMany(elements);
                    }
                    else
                    {
                        values = values.Select(field.GetValue);
                    }
                }

                return values;
            }

            /// <summary>What a mobile, the player and an item have without any packet, and the timer of a new corpse, at two times; 0 or null where none of them has
            /// the component. The fields that differ between the two times are the drawn ones.</summary>
            public void TakeCreationValues()
            {
                if (_creation != null)
                {
                    return;
                }

                _creation = _fields.ToDictionary(f => f.Name, _ => new HashSet<object>());
                _drawn = new HashSet<string>();

                foreach (uint now in new uint[] { 1_000_000, 100_000 })
                {
                    Time.Ticks = now;
                    var world = new World();
                    Mobile mobile = world.GetOrCreateMobile(0x7000);
                    world.Ecs.Sync(mobile);
                    // (its timer starts at the clock, where that of another mobile starts at 0)
                    world.CreatePlayer(0x7001, Array.Empty<SkillEntry>());
                    Item item = world.GetOrCreateItem(0x4000_7000);
                    world.Ecs.Sync(item);
                    world.Ecs.ItemAnimTimerEnabled = true;
                    Item corpse = world.Writer.UpsertWorldItem(0x4000_7001, 0x2006, 0, 0x190, X, Y, 0, Direction.North, 0, ClassicUO.Game.Data.Flags.None, 0, out _, out _);
                    Record[] records = new GameEntity[] { mobile, item, world.Player, corpse }.Select(o => world.Ecs.Mirror.TryGetEntity(o.Serial, out Record r) ? r : default).ToArray();
                    Assert.DoesNotContain(records, r => Records.IsNull(r));
                    Assert.True(Records.Has<AnimationTimer>(records[3]), "a corpse has a timer");

                    foreach (Leaf field in _fields)
                    {
                        // of the corpse only the timer: its other values came with a packet
                        IEnumerable<Record> from = field.Kind.Type == typeof(AnimationTimer) ? records : records.Take(3);
                        object[] values = from.Select(field.Kind.SeamValue).Where(v => v != null).DefaultIfEmpty(Activator.CreateInstance(field.Kind.Type)).SelectMany(v => Values(v, field.Path)).ToArray();

                        if (_creation[field.Name].Count != 0 && !_creation[field.Name].SetEquals(values))
                        {
                            _drawn.Add(field.Name);
                        }

                        _creation[field.Name].UnionWith(values);
                    }
                }

                Assert.Superset(new HashSet<string> { "AnimationTimer.AnimDue", "AnimationTimer.IdleDue" }, _drawn);
            }

            public void See(Record record)
            {
                foreach (IGrouping<DataKind, Leaf> component in _fields.GroupBy(f => f.Kind).ToArray())
                {
                    if (component.Key.SeamValue(record) is { } value)
                    {
                        foreach (Leaf field in component)
                        {
                            object[] now = Values(value, field.Path).ToArray();
                            bool reached = now.Any(v => !_creation[field.Name].Contains(v));

                            if (_drawn.Contains(field.Name))
                            {
                                reached = _first.TryGetValue((record, field.Name), out object first) ? !now[0].Equals(first) : !_first.TryAdd((record, field.Name), now[0]);
                            }

                            if (reached)
                            {
                                _fields.Remove(field);
                            }
                        }
                    }
                }

                _tags.RemoveWhere(t => TagKind.All.Single(k => k.Type.Name == t).OnSeam(record));
            }

            public void Check()
            {
                Assert.True(_tags.Count == 0, "no scene has a record with " + string.Join(", ", _tags));
                string[] missing = _fields.Select(f => f.Name).ToArray();
                Assert.True(missing.ToHashSet().SetEquals(NotReached.Keys),
                    "only creation values in: " + string.Join(", ", missing.Except(NotReached.Keys)) + "; reached, so take off the list: " + string.Join(", ", NotReached.Keys.Except(missing)));
            }
        }
    }
}
#endif
