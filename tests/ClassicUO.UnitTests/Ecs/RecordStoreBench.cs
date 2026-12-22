// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using ClassicUO.Ecs;
using Xunit;
using Flags = ClassicUO.Ecs.Flags;

namespace ClassicUO.UnitTests.Ecs
{
    using OwnRecord = ClassicUO.Ecs.Own.Record;
    using OwnStore = ClassicUO.Ecs.Own.RecordStore;

    // The own store against the library behind the seam, in one process (friflo build only): the same records, handles in the
    // same shuffled order, each pair of arms run back to back in an order that alternates per round. Not a test: it does
    // nothing unless CUO_RECORD_STORE_BENCH=<output file> is set. Run it pinned, with the JIT settled
    // (DOTNET_TieredCompilation=0). In this build ItemDrawRow is a separate column of the own store, so its memory and its
    // create cost are a little higher here than in the own build.
    [Trait("Category", "Manual")]
    public class RecordStoreBench
    {
        private const int ROUNDS = 101;

        private struct Near : IRecordVisitor<Serial, Position>, IRecordVisitor<Serial, Position, MobileClock>, IParentedItemVisitor<EquippedOn>, IMobileClockVisitor
        {
            public ulong Sum;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial s, in Position p)
            {
                if (Math.Abs(p.X - 1000) > 18 || Math.Abs(p.Y - 1000) > 18)
                {
                    Sum += s.Value;
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial s, in Position p, in MobileClock c) => Visit(in s, in p);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial s, in Position p, in EquippedOn e, bool onGround) => Sum += s.Value + e.Parent;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial s, in MobileClock c, ref readonly AnimationTimer t) =>
                Sum += MobileClockRules.IsDue(in c, 5) ? s.Value : Unsafe.IsNullRef(in t) ? 1 : (ulong)MobileClockRules.NextVisualTick(in c, in t, 5);
        }

        // ---- reads, one loop each

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Get(Record[] r)
        {
            ulong s = 0;
            for (int i = 0; i < r.Length; i++) s += Records.Get<Hue>(r[i]).Value;
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Get(OwnRecord[] r)
        {
            ulong s = 0;
            for (int i = 0; i < r.Length; i++) s += OwnStore.Get<Hue>(r[i]).Value;
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong TryGet(Record[] r)
        {
            ulong s = 0;
            for (int i = 0; i < r.Length; i++) s += Records.TryGet(r[i], out Hue h) ? h.Value : 1u;
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong TryGet(OwnRecord[] r)
        {
            ulong s = 0;
            for (int i = 0; i < r.Length; i++) s += OwnStore.TryGet(r[i], out Hue h) ? h.Value : 1u;
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Row5(Record[] r)
        {
            ulong s = 0;

            for (int i = 0; i < r.Length; i++)
            {
                EcsRow d = Records.Row(r[i]);
                s += d.Get<Serial>().Value ^ d.Get<Graphic>().Value ^ d.Get<Hue>().Value ^ d.Get<Position>().X ^ d.Get<Flags>().Value;
            }

            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Row5(OwnRecord[] r)
        {
            ulong s = 0;

            for (int i = 0; i < r.Length; i++)
            {
                ClassicUO.Ecs.Own.EcsRow d = OwnStore.Row(r[i]);
                s += d.Get<Serial>().Value ^ d.Get<Graphic>().Value ^ d.Get<Hue>().Value ^ d.Get<Position>().X ^ d.Get<Flags>().Value;
            }

            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Tags(Record[] r)
        {
            ulong s = 0;

            for (int i = 0; i < r.Length; i++)
            {
                EcsRow d = Records.Row(r[i]);
                s += d.Get<Hue>().Value ^ (d.HasTag<OnGround>() ? 1u : 0u) ^ (d.HasTag<MultiTag>() ? 2u : 0u);
            }

            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Tags(OwnRecord[] r)
        {
            ulong s = 0;

            for (int i = 0; i < r.Length; i++)
            {
                ClassicUO.Ecs.Own.EcsRow d = OwnStore.Row(r[i]);
                s += d.Get<Hue>().Value ^ (d.HasTag<OnGround>() ? 1u : 0u) ^ (d.HasTag<MultiTag>() ? 2u : 0u);
            }

            return s;
        }

        // a rare component (the own store's sparse sets)
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Rare(Record[] r)
        {
            ulong s = 0;
            for (int i = 0; i < r.Length; i++) s += Records.TryGet(r[i], out ItemPrice p) ? p.Value : 1u;
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Rare(OwnRecord[] r)
        {
            ulong s = 0;
            for (int i = 0; i < r.Length; i++) s += OwnStore.TryGet(r[i], out ItemPrice p) ? p.Value : 1u;
            return s;
        }

        // what the health lines read of a mobile
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Hits(Record[] r)
        {
            ulong s = 0;
            for (int i = 0; i < r.Length; i++) s += Records.TryGet(r[i], out Vitals v) ? v.Hits : 1u;
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Hits(OwnRecord[] r)
        {
            ulong s = 0;
            for (int i = 0; i < r.Length; i++) s += OwnStore.TryGet(r[i], out Vitals v) ? v.Hits : 1u;
            return s;
        }

        // what the mobile systems read
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong MobileRow(Record[] r)
        {
            ulong s = 0;

            for (int i = 0; i < r.Length; i++)
            {
                EcsRow d = Records.Row(r[i]);
                s += d.Get<AnimationState>().Body + d.Get<MobileInputs>().Pushes + d.Get<AnimationTimer>().Frame + d.Get<Steps>().Count + d.Get<EquipmentSlots>().Version;
            }

            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong MobileRow(OwnRecord[] r)
        {
            ulong s = 0;

            for (int i = 0; i < r.Length; i++)
            {
                ClassicUO.Ecs.Own.EcsRow d = OwnStore.Row(r[i]);
                s += d.Get<AnimationState>().Body + d.Get<MobileInputs>().Pushes + d.Get<AnimationTimer>().Frame + d.Get<Steps>().Count + d.Get<EquipmentSlots>().Version;
            }

            return s;
        }

        // ---- writes

        private static void Set(Record[] r)
        {
            for (int i = 0; i < r.Length; i++) Records.Set(r[i], new Hue { Value = (ushort)i });
        }

        private static void Set(OwnRecord[] r)
        {
            for (int i = 0; i < r.Length; i++) OwnStore.Set(r[i], new Hue { Value = (ushort)i });
        }

        private static void TagChange(Record[] r)
        {
            for (int i = 0; i < r.Length; i++)
            {
                Records.AddTag<ItemActive>(r[i]);
                Records.RemoveTag<ItemActive>(r[i]);
            }
        }

        private static void TagChange(OwnRecord[] r)
        {
            for (int i = 0; i < r.Length; i++)
            {
                OwnStore.Tag<ItemActive>(r[i]);
                OwnStore.Untag<ItemActive>(r[i]);
            }
        }

        // bag to bag and back
        private static void ParentMove(Record[] r)
        {
            for (int i = 0; i < r.Length; i++) Records.Set(r[i], new ContainedIn { Parent = 1u + (uint)i % 50 });
            for (int i = 0; i < r.Length; i++) Records.Set(r[i], new ContainedIn { Parent = 100u + (uint)i % 50 });
        }

        private static void ParentMove(OwnRecord[] r)
        {
            for (int i = 0; i < r.Length; i++) OwnStore.Set(r[i], new ContainedIn { Parent = 1u + (uint)i % 50 });
            for (int i = 0; i < r.Length; i++) OwnStore.Set(r[i], new ContainedIn { Parent = 100u + (uint)i % 50 });
        }

        // ground to bag to ground, as WorldMirror.SetParent does it
        private static void Pickup(Record[] r)
        {
            for (int i = 0; i < r.Length; i++)
            {
                Records.RemoveTag<OnGround>(r[i]);
                Records.Set(r[i], new ContainedIn { Parent = 7 });
                Records.Remove<ContainedIn>(r[i]);
                Records.AddTag<OnGround>(r[i]);
            }
        }

        private static void Pickup(OwnRecord[] r)
        {
            for (int i = 0; i < r.Length; i++)
            {
                OwnStore.Untag<OnGround>(r[i]);
                OwnStore.Set(r[i], new ContainedIn { Parent = 7 });
                OwnStore.Remove<ContainedIn>(r[i]);
                OwnStore.Tag<OnGround>(r[i]);
            }
        }

        // ---- the run

        private static void Pair(StringBuilder sb, string name, int n, int operations, Action theirs, Action ours)
        {
            // the first calls compile the arms: in the probe they would make the samples a few of the timer's 100 ns steps long
            theirs();
            ours();

            // about 50 us a sample, so that the timer's resolution does not matter
            long probe = Stopwatch.GetTimestamp();
            for (int w = 0; w < 10; w++) { theirs(); ours(); }
            double one = Stopwatch.GetElapsedTime(probe).TotalMicroseconds / 20;
            int passes = Math.Clamp((int)(50 / one), 1, 1000);
            var a = new double[ROUNDS];
            var b = new double[ROUNDS];

            for (int r = 0; r < ROUNDS; r++)
            {
                if ((r & 1) == 0)
                {
                    a[r] = Sample(theirs, passes);
                    b[r] = Sample(ours, passes);
                }
                else
                {
                    b[r] = Sample(ours, passes);
                    a[r] = Sample(theirs, passes);
                }
            }

            double[] ratios = a.Zip(b, (x, y) => y / x).Order().ToArray();
            double Median(double[] v) => v.Order().ElementAt(ROUNDS / 2) * 1000 / passes / operations;
            sb.AppendLine($"| {name} | {n} | {Median(a):F2} | {Median(b):F2} | {ratios[ROUNDS / 2]:F2} | {ratios[ROUNDS / 10]:F2}-{ratios[ROUNDS * 9 / 10]:F2} |");
        }

        private static double Sample(Action arm, int passes)
        {
            long t = Stopwatch.GetTimestamp();
            for (int p = 0; p < passes; p++) arm();
            return Stopwatch.GetElapsedTime(t).TotalMicroseconds;
        }

        [Fact]
        public void Measure()
        {
            string output = Environment.GetEnvironmentVariable("CUO_RECORD_STORE_BENCH");

            if (string.IsNullOrEmpty(output))
            {
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"RecordStoreBench, TieredCompilation={Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "default"}");
            sb.AppendLine("ns per record, medians; ratio = own / library, median (p10-p90) of the rounds' pairs");
            sb.AppendLine("| operation | records | library | own | ratio | p10-p90 |");
            sb.AppendLine("|---|---|---|---|---|---|");
            ulong sink = 0;

            foreach (int n in new[] { 2000, 25000 })
            {
                var theirStore = Records.CreateStore();
                var ourStore = new OwnStore();
                var queries = new RecordQueries(theirStore);
                var theirs = new Record[n];
                var ours = new OwnRecord[n];
                var random = new Random(7);

                for (int i = 0; i < n; i++)
                {
                    var serial = new Serial { Value = 0x4000_0000u + (uint)i };
                    var graphic = new Graphic { Value = (ushort)random.Next(0x4000) };
                    var hue = new Hue { Value = (ushort)random.Next(3000) };
                    var position = new Position { X = (ushort)random.Next(4096), Y = (ushort)random.Next(4096) };
                    var flags = new Flags { Value = (byte)random.Next(256) };
                    theirs[i] = Records.CreateItem(theirStore, serial, graphic, hue, position, default, flags, default, default);
                    ours[i] = ourStore.CreateItem(serial, graphic, hue, position, default, flags, default, default);
                    Records.AddTag<OnGround>(theirs[i]);
                    OwnStore.Tag<OnGround>(ours[i]);

                    if (random.Next(30) == 0)
                    {
                        Records.AddTag<MultiTag>(theirs[i]);
                        OwnStore.Tag<MultiTag>(ours[i]);
                    }

                    if (random.Next(4) == 0)
                    {
                        Records.Set(theirs[i], new ItemPrice { Value = 5 });
                        OwnStore.Set(ours[i], new ItemPrice { Value = 5 });
                    }
                }

                new Random(3).Shuffle(theirs);
                new Random(3).Shuffle(ours);
                Assert.Equal(Row5(theirs), Row5(ours));
                Assert.Equal(Tags(theirs), Tags(ours));
                Assert.Equal(Rare(theirs), Rare(ours));

                Pair(sb, "get", n, n, () => sink += Get(theirs), () => sink += Get(ours));
                Pair(sb, "tryget", n, n, () => sink += TryGet(theirs), () => sink += TryGet(ours));
                Pair(sb, "row x5", n, n, () => sink += Row5(theirs), () => sink += Row5(ours));
                Pair(sb, "row + 2 tags", n, n, () => sink += Tags(theirs), () => sink += Tags(ours));
                Pair(sb, "tryget, rare component", n, n, () => sink += Rare(theirs), () => sink += Rare(ours));

                // the same records in a sequence too long for the branch predictor to learn which one has it
                int[] picks = Enumerable.Range(0, 100_000).Select(_ => random.Next(n)).ToArray();
                Record[] theirPicks = picks.Select(i => theirs[i]).ToArray();
                OwnRecord[] ourPicks = picks.Select(i => ours[i]).ToArray();
                Pair(sb, "tryget, rare, no repeating order", n, picks.Length, () => sink += Rare(theirPicks), () => sink += Rare(ourPicks));

                Record[] theirPriced = theirs.Where(r => Records.Has<ItemPrice>(r)).ToArray(), theirBare = theirs.Where(r => !Records.Has<ItemPrice>(r)).ToArray();
                OwnRecord[] ourPriced = ours.Where(r => OwnStore.Has<ItemPrice>(r)).ToArray(), ourBare = ours.Where(r => !OwnStore.Has<ItemPrice>(r)).ToArray();
                Pair(sb, "tryget, rare, all have it", n, theirPriced.Length, () => sink += Rare(theirPriced), () => sink += Rare(ourPriced));
                Pair(sb, "tryget, rare, none has it", n, theirBare.Length, () => sink += Rare(theirBare), () => sink += Rare(ourBare));

                void Scan(string name, int visits = 0) => Pair(sb, name, n, visits == 0 ? n : visits,
                    () => { var v = new Near(); queries.SweepGroundItems(ref v); sink += v.Sum; }, () => { var v = new Near(); ourStore.SweepGroundItems(ref v); sink += v.Sum; });

                Scan("scan, ground items");
                Pair(sb, "set, present", n, n, () => Set(theirs), () => Set(ours));
                Pair(sb, "tag on + off", n, n, () => TagChange(theirs), () => TagChange(ours));
                Pair(sb, "ground -> bag -> ground", n, n, () => Pickup(theirs), () => Pickup(ours));

                // after the pickups in shuffled order: neither store may depend on the order of arrival
                Scan("scan, after every item moved");

                Record[] theirBag = theirs.Take(1000).ToArray();
                OwnRecord[] ourBag = ours.Take(1000).ToArray();
                Pair(sb, "bag -> bag", n, 2000, () => ParentMove(theirBag), () => ParentMove(ourBag));

                Pair(sb, "create + delete item", n, 100,
                    () =>
                    {
                        for (int i = 0; i < 100; i++) theirBag[i] = Records.CreateItem(theirStore, default, default, default, default, default, default, default, default);
                        for (int i = 0; i < 100; i++) Records.Delete(theirBag[i]);
                    },
                    () =>
                    {
                        for (int i = 0; i < 100; i++) ourBag[i] = ourStore.CreateItem(default, default, default, default, default, default, default, default);
                        for (int i = 0; i < 100; i++) OwnStore.Delete(ourBag[i]);
                    });

                // few of the slots on the ground
                int left = 0;

                for (int i = 0; i < n; i++)
                {
                    if (Records.IsNull(theirs[i]) || i % 50 == 49 && ++left > 0)
                    {
                        continue;
                    }

                    Records.RemoveTag<OnGround>(theirs[i]);
                    OwnStore.Untag<OnGround>(ours[i]);
                }

                Scan("scan, 1 in 50 on the ground", left);
            }

            foreach (int n in new[] { 500, 2000 })
            {
                Mobiles(sb, n, ref sink);
            }

            sb.AppendLine($"sink {sink & 1}");
            File.WriteAllText(output, sb.ToString());
        }

        private static void Mobiles(StringBuilder sb, int n, ref ulong sink)
        {
            var theirStore = Records.CreateStore();
            var ourStore = new OwnStore();
            var queries = new RecordQueries(theirStore);
            var theirs = new Record[n];
            var ours = new OwnRecord[n];
            var equipment = new EquipmentSlots { Version = 3 };
            ulong s = 0;

            Record Theirs(int i)
            {
                var position = new Position { X = (ushort)(i * 7) };
                Record r = Records.CreateMobile(theirStore, new Serial { Value = (uint)i }, default, default, position, default, default, default, default, in equipment, default, false);
                Records.Set(r, new AnimationTimer { IdleDue = 100 }, new Steps(), new MobileClock { AnimDue = 100, IdleDue = 100 });

                return r;
            }

            OwnRecord Ours(int i)
            {
                var position = new Position { X = (ushort)(i * 7) };
                OwnRecord r = ourStore.CreateMobile(new Serial { Value = (uint)i }, default, default, position, default, default, default, default, in equipment, default, false);
                OwnStore.Set(r, new AnimationTimer { IdleDue = 100 });
                OwnStore.Set(r, new Steps());
                OwnStore.Set(r, new MobileClock { AnimDue = 100, IdleDue = 100 });

                return r;
            }

            for (int i = 0; i < n; i++)
            {
                theirs[i] = Theirs(i);
                ours[i] = Ours(i);

                // ten worn items each
                for (uint k = 0; k < 10; k++)
                {
                    Record item = Records.CreateItem(theirStore, new Serial { Value = k }, default, default, default, default, default, default, default);
                    Records.Set(item, new EquippedOn { Parent = (uint)i });
                    OwnRecord own = ourStore.CreateItem(new Serial { Value = k }, default, default, default, default, default, default, default);
                    OwnStore.Set(own, new EquippedOn { Parent = (uint)i });
                }
            }

            new Random(3).Shuffle(theirs);
            new Random(3).Shuffle(ours);
            Assert.Equal(MobileRow(theirs), MobileRow(ours));

            Pair(sb, "mobile: row x5", n, n, () => s += MobileRow(theirs), () => s += MobileRow(ours));
            Pair(sb, "mobile: clock scan", n, n, () => { var v = new Near(); queries.MobileClocks(false, ref v); s += v.Sum; }, () => { var v = new Near(); ourStore.MobileClocks(false, ref v); s += v.Sum; });
            Pair(sb, "mobile: clock scan with timers", n, n, () => { var v = new Near(); queries.MobileClocks(true, ref v); s += v.Sum; }, () => { var v = new Near(); ourStore.MobileClocks(true, ref v); s += v.Sum; });
            Pair(sb, "mobile: range sweep", n, n, () => { var v = new Near(); queries.SweepMobiles(ref v); s += v.Sum; }, () => { var v = new Near(); ourStore.SweepMobiles(ref v); s += v.Sum; });
            Pair(sb, "worn item sweep", n * 10, n * 10, () => { var v = new Near(); queries.SweepWornItems(ref v); s += v.Sum; }, () => { var v = new Near(); ourStore.SweepWornItems(ref v); s += v.Sum; });
            Pair(sb, "mobile: dirty tag on + off", n, n,
                () => { for (int i = 0; i < n; i++) { Records.RemoveTag<EquipmentDirty>(theirs[i]); Records.AddTag<EquipmentDirty>(theirs[i]); } },
                () => { for (int i = 0; i < n; i++) { OwnStore.Untag<EquipmentDirty>(ours[i]); OwnStore.Tag<EquipmentDirty>(ours[i]); } });
            Pair(sb, "mobile: delete + create", n, 50,
                () => { for (int i = 0; i < 50; i++) { Records.Delete(theirs[i]); theirs[i] = Theirs(i); } },
                () => { for (int i = 0; i < 50; i++) { OwnStore.Delete(ours[i]); ours[i] = Ours(i); } });

            for (int i = 0; i < n; i++)
            {
                Records.Set(theirs[i], new Vitals { Hits = 5 });
                OwnStore.Set(ours[i], new Vitals { Hits = 5 });
            }

            Pair(sb, "mobile: tryget vitals", n, n, () => s += Hits(theirs), () => s += Hits(ours));
            sink += s;
        }
    }
}
