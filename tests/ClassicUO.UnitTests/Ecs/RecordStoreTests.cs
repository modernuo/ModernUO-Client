// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Ecs;
using ClassicUO.UnitTests.TestSupport;
using Xunit;
using Flags = ClassicUO.Ecs.Flags;

namespace ClassicUO.UnitTests.Ecs
{
    // the own store in both builds, whichever store Record means outside
    using Record = ClassicUO.Ecs.Own.Record;
    using RecordStore = ClassicUO.Ecs.Own.RecordStore;

    public class RecordStoreTests
    {
        private static Record Item(RecordStore store, uint serial, bool onGround = false)
        {
            Record r = store.CreateItem(new Serial { Value = serial }, new Graphic { Value = 1 }, new Hue { Value = 2 }, new Position { X = 3, Y = 4, Z = 5 },
                default, default, new ItemData { Amount = 6 }, default);

            if (onGround)
            {
                RecordStore.Tag<OnGround>(r);
            }

            return r;
        }

        private static Record Mobile(RecordStore store, uint serial, bool player = false)
        {
            Record r = store.CreateMobile(new Serial { Value = serial }, default, default, new Position { X = (ushort)serial }, default, default,
                default, default, new EquipmentSlots { Version = serial }, new MobileInputs { Pushes = serial }, player);
            RecordStore.Set(r, new AnimationTimer { IdleDue = serial });
            RecordStore.Set(r, new Steps { LastStepTime = serial });
            RecordStore.Set(r, new MobileClock { AnimDue = serial });

            return r;
        }

        private static uint SerialOf(Record r) => RecordStore.Get<Serial>(r).Value;

        private static List<string> Visits(Action<VisitLog> query)
        {
            var log = new VisitLog { Lines = new List<string>() };
            query(log);
            log.Lines.Sort(StringComparer.Ordinal);

            return log.Lines;
        }

        private static uint[] Serials(ClassicUO.Ecs.Own.RecordList list)
        {
            var found = new List<uint>();

            foreach (Record r in list)
            {
                found.Add(SerialOf(r));
            }

            found.Sort();

            return found.ToArray();
        }

        // ---- handles

        [Fact]
        public void The_Null_Handle_Reads_As_Null_And_Throws()
        {
            Assert.True(RecordStore.IsNull(default));
            Assert.Throws<NullReferenceException>(() => { RecordStore.Get<Hue>(default); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.TryGet(default, out Hue _); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Has<Hue>(default); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Tagged<ItemTag>(default); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Row(default); });
            Assert.Throws<NullReferenceException>(() => RecordStore.Set(default, new Hue()));
            Assert.Throws<NullReferenceException>(() => RecordStore.Delete(default));
            RecordStore.PrefetchSlot(default);
            RecordStore.PrefetchData<Steps>(default);
        }

        [Fact]
        public void A_Deleted_Record_Reads_As_Null_And_Throws()
        {
            var store = new RecordStore();
            Record r = Mobile(store, 7);
            RecordStore.Delete(r);

            Assert.True(RecordStore.IsNull(r));
            Assert.True(RecordStore.Row(r).IsNull);
            Assert.Throws<NullReferenceException>(() => { RecordStore.Row(r).Get<Hue>(); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Row(r).Has<Hue>(); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Row(r).TryGet(out Hue _); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Row(r).HasTag<MobileTag>(); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Get<Hue>(r); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.TryGet(r, out Hue _); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Has<Hue>(r); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Tagged<MobileTag>(r); });
            Assert.Throws<NullReferenceException>(() => RecordStore.Set(r, new Hue()));
            Assert.Throws<NullReferenceException>(() => RecordStore.Remove<Hue>(r));
            Assert.Throws<NullReferenceException>(() => RecordStore.Tag<ItemTag>(r));
            Assert.Throws<NullReferenceException>(() => RecordStore.Untag<ItemTag>(r));
            Assert.Throws<NullReferenceException>(() => RecordStore.Delete(r));
            RecordStore.PrefetchSlot(r);
            RecordStore.PrefetchData<Steps>(r);
        }

        [Fact]
        public void Ids_Start_At_1_And_The_Last_Freed_Is_Used_First()
        {
            var store = new RecordStore();
            Record[] r = Enumerable.Range(0, 5).Select(_ => store.Create()).ToArray();
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, r.Select(x => x.Slot));

            RecordStore.Delete(r[1]);
            RecordStore.Delete(r[3]);
            Assert.Equal(new[] { 4, 2, 6 }, new[] { store.Create().Slot, store.Create().Slot, store.Create().Slot });
            Assert.Equal(6, store.Count);
        }

        [Fact]
        public void A_Stale_Handle_Never_Reaches_The_Slots_Next_Records()
        {
            var store = new RecordStore();
            var stale = new List<Record>();

            // past the 65536 reuses at which a 16-bit revision starts over
            for (int i = 0; i < 70_000; i++)
            {
                Record r = store.Create(new Hue { Value = (ushort)i });
                Assert.Equal(1, r.Slot);

                if (i % 1000 == 0 || i < 3)
                {
                    stale.Add(r);
                }

                RecordStore.Delete(r);
            }

            Record live = store.Create(new Hue { Value = 9 });
            Assert.All(stale, s => Assert.True(RecordStore.IsNull(s)));
            Assert.All(stale, s => Assert.NotEqual(live, s));
            Assert.Equal(9, RecordStore.Get<Hue>(live).Value);
        }

        [Fact]
        public void A_Slot_Whose_Generations_Are_Used_Up_Is_Retired()
        {
            var store = new RecordStore();
            Record first = store.Create();
            Record last = RecordStore.SetGenerationForTests(first, uint.MaxValue - 2);
            RecordStore.Delete(last);
            Record end = store.Create(new Hue { Value = 3 });
            Assert.Equal((1, uint.MaxValue), (end.Slot, end.Generation));
            Assert.Equal(3, RecordStore.Get<Hue>(end).Value);

            RecordStore.Delete(end);
            Assert.Equal(0, store.Count);
            Assert.True(RecordStore.IsNull(first) && RecordStore.IsNull(last) && RecordStore.IsNull(end));
            Assert.True(RecordStore.IsNull(store.ById(1)));
            Assert.Equal(2, store.Create().Slot);

            store.Clear();
            Assert.Equal(new[] { 2, 3 }, new[] { store.Create().Slot, store.Create().Slot });
            Assert.True(RecordStore.IsNull(first) && RecordStore.IsNull(end));
        }

        [Fact]
        public void ById_Gives_The_Living_Record_Or_Null()
        {
            var store = new RecordStore();
            Record a = store.Create(), b = store.Create();
            RecordStore.Delete(a);

            Assert.Equal(b, store.ById(b.Slot));

            foreach (int id in new[] { 0, -1, a.Slot, 3, 5000, int.MaxValue, int.MinValue })
            {
                Assert.True(RecordStore.IsNull(store.ById(id)));
                Assert.Equal(default, store.ById(id));
            }

            Record again = store.Create();
            Assert.Equal(again, store.ById(a.Slot));
            Assert.NotEqual(a, store.ById(a.Slot));
        }

        [Fact]
        public void Equality_Covers_Store_Slot_And_Generation()
        {
            RecordStore one = new RecordStore(), two = new RecordStore();
            Record a = one.Create(), b = two.Create();
            Assert.Equal(a, one.ById(1));
            Assert.True(a == one.ById(1) && a != b);
            Assert.NotEqual(a, b);
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
            Assert.True(new Dictionary<Record, int> { [a] = 1 }.ContainsKey(one.ById(1)));
        }

        // ---- components and tags

        [Fact]
        public void Every_Component_Type_Is_Added_Read_Overwritten_And_Removed()
        {
            Assert.Equal(typeof(WorldMirror).Assembly.GetTypes().Where(t => t.IsValueType && typeof(IRecordData).IsAssignableFrom(t)).Select(t => t.Name).Order(),
                DataKind.All.Select(k => k.Type.Name).Order());

            var store = new RecordStore();
            Record other = store.Create();

            foreach (DataKind kind in DataKind.All)
            {
                Record r = store.Create();
                Assert.Null(kind.ReadOwn(r));
                kind.RemoveOwn(r);
                kind.SetOwn(r, 12345);
                Assert.Equal(kind.Expected(12345), kind.ReadOwn(r));
                Assert.Equal((1, 0), (RecordStore.ComponentCount(r), RecordStore.TagCount(r)));
                Assert.All(DataKind.All.Where(k => k != kind), k => Assert.Null(k.ReadOwn(r)));
                kind.SetOwn(r, 54321);
                Assert.Equal(kind.Expected(54321), kind.ReadOwn(r));
                kind.RemoveOwn(r);
                Assert.Null(kind.ReadOwn(r));
                Assert.Equal(0, RecordStore.ComponentCount(r));
                Assert.Null(kind.ReadOwn(other));
            }
        }

        [Fact]
        public void All_Components_Of_Many_Records_Keep_Their_Own_Values()
        {
            var store = new RecordStore();
            var records = new List<Record>();

            // more than the first capacity of the slots and of the blocks
            for (int i = 0; i < 3000; i++)
            {
                Record r = store.Create();
                records.Add(r);

                // the draw row first: in the own build it is a view of the others
                foreach (DataKind kind in DataKind.All.OrderBy(k => k.Type != typeof(ItemDrawRow)))
                {
                    if (i % 20 == 0 || kind.Type == typeof(Position))
                    {
                        kind.SetOwn(r, i * 7 + 1);
                    }
                }
            }

            // moves blocks and dense values into the holes
            for (int i = 0; i < 3000; i += 60)
            {
                RecordStore.Delete(records[i]);
            }

            // new records take the vacated places at the end: a record still pointing there would show their values
            for (int i = 0; i < 60; i++)
            {
                Record r = store.Create();

                foreach (DataKind kind in DataKind.All)
                {
                    kind.SetOwn(r, 999_983);
                }
            }

            for (int i = 0; i < 3000; i++)
            {
                Assert.Equal(i % 60 == 0, RecordStore.IsNull(records[i]));

                foreach (DataKind kind in DataKind.All.Where(k => i % 60 != 0 && k.Type != typeof(ItemDrawRow)))
                {
                    Assert.Equal(i % 20 == 0 || kind.Type == typeof(Position) ? kind.Expected(i * 7 + 1) : null, kind.ReadOwn(records[i]));
                }
            }
        }

        [Fact]
        public void A_Missing_Component_Throws_And_TryGet_Gives_Default()
        {
            var store = new RecordStore();
            Record r = Item(store, 1);
            Assert.Throws<NullReferenceException>(() => { RecordStore.Get<Vitals>(r); });
            Assert.Throws<NullReferenceException>(() => { RecordStore.Row(r).Get<Vitals>(); });
            Assert.False(RecordStore.TryGet(r, out Vitals v));
            Assert.Equal(0, v.Hits);
        }

        [Fact]
        public void A_Ref_Writes_The_Record_And_Survives_An_Overwrite()
        {
            var store = new RecordStore();
            Record r = Mobile(store, 1);
            ref Steps steps = ref RecordStore.Get<Steps>(r);
            ref Hue hue = ref RecordStore.Get<Hue>(r);
            RecordStore.Set(r, new Steps { LastStepTime = 5 });
            RecordStore.Set(r, new Hue { Value = 6 });
            Assert.Equal((5u, 6), (steps.LastStepTime, hue.Value));
            steps.LastStepTime = 7;
            hue.Value = 8;
            Assert.Equal((7u, 8), (RecordStore.Get<Steps>(r).LastStepTime, RecordStore.Row(r).Get<Hue>().Value));
        }

        [Fact]
        public void Tags_Are_Added_And_Removed_One_By_One()
        {
            Assert.Equal(typeof(WorldMirror).Assembly.GetTypes().Where(t => t.IsValueType && typeof(IRecordTag).IsAssignableFrom(t)).Select(t => t.Name).Order(),
                TagKind.All.Select(k => k.Type.Name).Order());

            var store = new RecordStore();
            Record r = store.Create(), other = store.Create();
            int count = 0;

            foreach (TagKind tag in TagKind.All)
            {
                Assert.False(tag.OnOwn(r));
                tag.ChangeOwn(r, false);
                tag.ChangeOwn(r, true);
                tag.ChangeOwn(r, true);
                Assert.True(tag.OnOwn(r));
                Assert.Equal(++count, RecordStore.TagCount(r));
                Assert.Equal((0, 0), (RecordStore.ComponentCount(r), RecordStore.TagCount(other)));
            }

            Assert.All(TagKind.All, t => Assert.Contains("#" + t.Type.Name, RecordStore.TagsText(r)));
            Assert.Equal("Tags: [#MobileTag, #ItemTag, #PlayerTag, #OnGround, #MultiTag, #EquipmentDirty, #ItemActive]", RecordStore.TagsText(r));

            foreach (TagKind tag in TagKind.All)
            {
                tag.ChangeOwn(r, false);
                Assert.False(tag.OnOwn(r));
                Assert.Equal(--count, RecordStore.TagCount(r));
            }
        }

        [Fact]
        public void A_Reused_Slot_Shows_Nothing_Of_The_Last_Record()
        {
            var store = new RecordStore();
            Record old = store.Create();

            foreach (DataKind kind in DataKind.All)
            {
                kind.SetOwn(old, 99);
            }

            foreach (TagKind tag in TagKind.All)
            {
                tag.ChangeOwn(old, true);
            }

            RecordStore.Delete(old);
            Record r = store.Create();
            Assert.Equal(old.Slot, r.Slot);
            Assert.All(DataKind.All, k => Assert.Null(k.ReadOwn(r)));
            Assert.All(TagKind.All, t => Assert.False(t.OnOwn(r)));

            // a new block starts without the last one's clock
            RecordStore.Set(r, new Steps());
            RecordStore.Tag<MobileTag>(r);
            RecordStore.Set(r, new Serial { Value = 1 });
            Assert.Empty(Visits(log => store.MobileClocks(true, ref log)));
            Assert.Equal((0, 0, 0), (store.ActiveEntryCount, store.EffectCount, store.ItemActiveCount));
        }

        [Fact]
        public void A_Removed_Value_Does_Not_Keep_Objects_Alive()
        {
            var store = new RecordStore();
            Record a = store.Create(new EntityName { Value = "a" }), b = store.Create(new EntityName { Value = "b" });
            string[] Held() => store.Names.AllValuesForTests().Select(n => n.Value).Where(v => v != null).ToArray();

            RecordStore.Delete(a);
            Assert.Equal(new[] { "b" }, Held());
            Assert.Equal("b", RecordStore.Get<EntityName>(b).Value);
            RecordStore.Remove<EntityName>(b);
            Assert.Empty(Held());
            RecordStore.Set(b, new EntityName { Value = "c" });
            store.Clear();
            Assert.Empty(Held());
        }

        [Fact]
        public void Clear_Deletes_Everything_And_Invalidates_Every_Handle()
        {
            var store = new RecordStore();
            var old = new List<Record>();

            for (uint i = 0; i < 50; i++)
            {
                old.Add(Item(store, i, true));
                old.Add(Mobile(store, 100 + i));
                Record child = Item(store, 200 + i);
                RecordStore.Set(child, new EquippedOn { Parent = 100 + i });
                RecordStore.Set(child, new ContainedIn { Parent = i });
                RecordStore.Tag<ItemActive>(child);
                old.Add(child);
                old.Add(store.Create(new ActiveItemEntry()));
                old.Add(store.Create(new EffectState()));
            }

            RecordStore.Delete(old[3]);
            store.Clear();

            Assert.Equal(0, store.Count);
            Assert.All(old, r => Assert.True(RecordStore.IsNull(r)));
            Assert.Equal((0, 0, 0), (store.ActiveEntryCount, store.EffectCount, store.ItemActiveCount));
            Assert.Equal((0, 0), (store.WornBy(110).Count, store.ContainedBy(10).Count));
            Assert.Empty(Serials(store.DirtyEquipment()));
            Assert.Empty(Visits(log => store.SweepGroundItems(ref log)));
            Assert.Empty(Visits(log => store.SweepWornItems(ref log)));
            Assert.Empty(Visits(log => store.SweepContainedItems(ref log)));
            Assert.Empty(Visits(log => store.MobileClocks(true, ref log)));
            Assert.Empty(Visits(log => store.MobileSprites(ref log)));

            // the same ids as a new store, and none of the old handles comes back
            Assert.Equal(Enumerable.Range(1, 300), Enumerable.Range(0, 300).Select(i => Mobile(store, (uint)i).Slot));
            Assert.All(old, r => Assert.True(RecordStore.IsNull(r)));
            Assert.Equal(300, Serials(store.DirtyEquipment()).Length);
        }

        // ---- parents

        private static uint[] Children(ClassicUO.Ecs.Own.RecordSet set)
        {
            uint[] serials = set.Select(SerialOf).ToArray();
            Assert.Equal(set.Count, serials.Length);

            return serials;
        }

        [Fact]
        public void Children_Follow_Set_Remove_And_Delete_In_The_Librarys_Order()
        {
            var store = new RecordStore();
            Record[] r = Enumerable.Range(1, 12).Select(i => Item(store, (uint)i)).ToArray();
            Assert.Equal(0, store.WornBy(77).Count);
            Assert.Empty(store.WornBy(77));

            // the parent has no record, and more children than its first piece holds
            foreach (Record c in r)
            {
                RecordStore.Set(c, new EquippedOn { Parent = 77, Layer = 1 });
            }

            Assert.Equal(Enumerable.Range(1, 12).Select(i => (uint)i), Children(store.WornBy(77)));
            Assert.Empty(Children(store.ContainedBy(77)));

            // the last child moves into the hole
            RecordStore.Remove<EquippedOn>(r[1]);
            RecordStore.Delete(r[3]);
            Assert.Equal(new uint[] { 1, 12, 3, 11, 5, 6, 7, 8, 9, 10 }, Children(store.WornBy(77)));

            // another layer on the same parent keeps the place, another parent does not
            RecordStore.Set(r[0], new EquippedOn { Parent = 77, Layer = 9 });
            Assert.Equal(9, RecordStore.Get<EquippedOn>(r[0]).Layer);
            RecordStore.Set(r[2], new EquippedOn { Parent = 78 });
            Assert.Equal(new uint[] { 1, 12, 10, 11, 5, 6, 7, 8, 9 }, Children(store.WornBy(77)));
            Assert.Equal(new uint[] { 3 }, Children(store.WornBy(78)));

            // a power of two is left: the later ones move up
            RecordStore.Remove<EquippedOn>(r[11]);
            Assert.Equal(new uint[] { 1, 10, 11, 5, 6, 7, 8, 9 }, Children(store.WornBy(77)));
            RecordStore.Delete(r[9]);
            Assert.Equal(new uint[] { 1, 9, 11, 5, 6, 7, 8 }, Children(store.WornBy(77)));
            RecordStore.Set(r[2], new EquippedOn { Parent = 77 });
            Assert.Equal(new uint[] { 1, 9, 11, 5, 6, 7, 8, 3 }, Children(store.WornBy(77)));
            Assert.Equal(0, store.WornBy(78).Count);

            // parent 0 is a parent like any other
            RecordStore.Set(r[2], new ContainedIn { Parent = 0 });
            Assert.Equal(new uint[] { 3 }, Children(store.ContainedBy(0)));
        }

        [Fact]
        public void Deleting_The_Parent_Leaves_The_Children_Linked()
        {
            var store = new RecordStore();
            Record mobile = Mobile(store, 5), child = Item(store, 6);
            RecordStore.Set(child, new EquippedOn { Parent = 5 });
            RecordStore.Delete(mobile);
            Assert.Equal(new uint[] { 6 }, Children(store.WornBy(5)));
            Assert.Equal(5u, RecordStore.Get<EquippedOn>(child).Parent);
        }

        [Fact]
        public void Pieces_Of_The_Child_Array_Are_Used_Again()
        {
            var store = new RecordStore();
            Record[] r = Enumerable.Range(1, 200).Select(i => Item(store, (uint)i)).ToArray();

            for (uint round = 0; round < 300; round++)
            {
                for (int i = 0; i < r.Length; i++)
                {
                    RecordStore.Set(r[i], new ContainedIn { Parent = (uint)(i * (round + 3) % 17) + round });
                }

                Dictionary<uint, uint[]> expected = r.GroupBy(x => RecordStore.Get<ContainedIn>(x).Parent, SerialOf).ToDictionary(g => g.Key, g => g.Order().ToArray());
                Assert.All(expected, e => Assert.Equal(e.Value, Children(store.ContainedBy(e.Key)).Order()));
            }

            Assert.InRange(store.Contained.ChildCapacityForTests, 200, 4096);
        }

        // ---- queries

        [Fact]
        public void Each_Query_Finds_Its_Records()
        {
            var store = new RecordStore();
            Record ground = Item(store, 1, true), worn = Item(store, 2), contained = Item(store, 3), loose = Item(store, 4);
            RecordStore.Set(worn, new EquippedOn { Parent = 10, Layer = 3 });
            RecordStore.Set(contained, new ContainedIn { Parent = 1 });
            Record mobile = Mobile(store, 10), player = Mobile(store, 11, true);
            Record bare = store.Create(new Serial { Value = 12 });
            RecordStore.Tag<MobileTag>(bare);
            RecordStore.Tag<OnGround>(bare);
            RecordStore.Tag<ItemActive>(loose);
            Record entry = store.Create(new ActiveItemEntry { Handle = 1 }), effect = store.Create(new EffectState());

            var log = new VisitLog { Lines = new List<string>() };
            Assert.Equal(1, store.SweepGroundItems(ref log));
            Assert.Equal(new[] { "1 3,4,5" }, log.Lines);
            Assert.Equal(new[] { "2 3,4,5 10/3 False" }, Visits(l => store.SweepWornItems(ref l)));
            Assert.Equal(new[] { "3 3,4,5 1 False" }, Visits(l => store.SweepContainedItems(ref l)));
            log.Lines.Clear();
            Assert.Equal(2, store.SweepMobiles(ref log));
            Assert.Equal(new[] { "10 10,0,0 10", "11 11,0,0 11" }, log.Lines);
            Assert.Equal(new[] { "10 10", "11 11" }, Visits(l => store.SweepInputs(ref l)));
            log.Lines.Clear();
            Assert.Equal(2, store.MobileClocks(true, ref log));
            Assert.Equal(new[] { "10 10 10", "11 11 11" }, log.Lines);
            Assert.Equal(new[] { "10 10 -", "11 11 -" }, Visits(l => store.MobileClocks(false, ref l)));
            Assert.Equal(new[] { "1 1 2 3,4,5 0 0 False" }, Visits(l => store.GroundItemSprites(ref l)));
            Assert.Equal(new[] { "10 0 0 10,0,0 0 0 False", "11 0 0 11,0,0 0 0 True" }, Visits(l => store.MobileSprites(ref l)));
            Assert.Equal(new uint[] { 10, 11 }, Serials(store.DirtyEquipment()));
            Assert.Equal((1, 1, 1), (store.ActiveEntryCount, store.EffectCount, store.ItemActiveCount));

            RecordStore.Untag<EquipmentDirty>(mobile);
            RecordStore.Remove<AnimationTimer>(player);
            RecordStore.Remove<MobileClock>(mobile);
            RecordStore.Remove<Position>(ground);
            RecordStore.Untag<ItemActive>(loose);
            RecordStore.Delete(entry);
            RecordStore.Delete(effect);
            Assert.Equal(new uint[] { 11 }, Serials(store.DirtyEquipment()));
            Assert.Equal(new[] { "11 11 -" }, Visits(l => store.MobileClocks(true, ref l)));
            Assert.Empty(Visits(l => store.SweepGroundItems(ref l)));
            Assert.Equal((0, 0, 0), (store.ActiveEntryCount, store.EffectCount, store.ItemActiveCount));
        }

        // more items on the ground than the store's first 1,024 slots
        [Fact]
        public void The_Ground_Sweep_Finds_Every_Item_Of_A_Large_World()
        {
            var store = new RecordStore();
            var live = new List<Record>();
            var onGround = new Dictionary<uint, Record>();

            void Check()
            {
                var log = new VisitLog { Lines = new List<string>() };
                Assert.Equal(onGround.Count, store.SweepGroundItems(ref log));
                log.Lines.Sort(StringComparer.Ordinal);
                Assert.Equal(onGround.Keys.Select(s => $"{s} 3,4,5").Order(StringComparer.Ordinal), log.Lines);
                Assert.Equal(onGround.Count, Visits(l => store.GroundItemSprites(ref l)).Count);
            }

            void Ground(uint serial)
            {
                Record r = Item(store, serial, true);
                live.Add(r);
                onGround.Add(serial, r);
            }

            Check();

            for (uint i = 0; i < 3000; i++)
            {
                Ground(i);
            }

            Check();

            for (int i = 0; i < live.Count; i++)
            {
                if (i % 3 == 0)
                {
                    onGround.Remove(SerialOf(live[i]));
                    RecordStore.Delete(live[i]);
                }
                else if (i % 5 == 0)
                {
                    onGround.Remove(SerialOf(live[i]));
                    RecordStore.Untag<OnGround>(live[i]);
                }
            }

            Check();

            // the freed slots and new ones; and back on the ground
            for (uint i = 3000; i < 6000; i++)
            {
                Ground(i);
            }

            foreach (Record r in live.Where(r => !RecordStore.IsNull(r) && !RecordStore.Tagged<OnGround>(r)))
            {
                RecordStore.Tag<OnGround>(r);
                onGround.Add(SerialOf(r), r);
            }

            Check();
            store.Clear();
            onGround.Clear();
            Check();
            Ground(9000);
            Check();
        }

        [Fact]
        public void Active_Entries_Are_Written_By_Ref_And_Keep_Their_Order()
        {
            var store = new RecordStore();
            Record[] r = Enumerable.Range(0, 4).Select(i => store.Create(new ActiveItemEntry { Slot = i })).ToArray();
            RecordStore.Delete(r[1]);

            foreach (ref ActiveItemEntry e in store.ActiveEntryValues())
            {
                e.Handle = e.Slot + 10;
            }

            var seen = new List<int>();

            foreach (Record e in store.ActiveEntryRecords())
            {
                seen.Add(RecordStore.Get<ActiveItemEntry>(e).Handle);
            }

            Assert.Equal(new[] { 10, 13, 12 }, seen);
        }

        // The ruling for the own store: the library lets a create or a delete pass inside a loop and refuses an overwrite.
        [Fact]
        public void A_Structural_Change_Inside_A_Query_Loop_Throws_And_An_Overwrite_Does_Not()
        {
            var store = new RecordStore();
            Record m = Mobile(store, 1);
            Record entry = store.Create(new ActiveItemEntry());

            void Refused()
            {
                Assert.Throws<InvalidOperationException>(() => { store.Create(); });
                Assert.Throws<InvalidOperationException>(() => RecordStore.Delete(m));
                Assert.Throws<InvalidOperationException>(() => RecordStore.Set(m, new Vitals()));
                Assert.Throws<InvalidOperationException>(() => RecordStore.Remove<Steps>(m));
                Assert.Throws<InvalidOperationException>(() => RecordStore.Tag<PlayerTag>(m));
                Assert.Throws<InvalidOperationException>(() => RecordStore.Untag<MobileTag>(m));
                Assert.Throws<InvalidOperationException>(() => store.Clear());
                RecordStore.Set(m, new Hue { Value = 4 });
                RecordStore.Remove<Vitals>(m);
                RecordStore.Tag<MobileTag>(m);
                RecordStore.Untag<PlayerTag>(m);
            }

            int loops = 0;

            foreach (Record _ in store.DirtyEquipment())
            {
                Refused();
                loops++;
            }

            foreach (Record _ in store.ActiveEntryRecords())
            {
                Refused();
                loops++;

                break;
            }

            foreach (ref ActiveItemEntry _ in store.ActiveEntryValues())
            {
                Refused();
                loops++;
            }

            var visitor = new Changer { Change = Refused };
            store.SweepMobiles(ref visitor);
            var thrower = new Changer { Change = () => throw new InvalidTimeZoneException() };
            Assert.Throws<InvalidTimeZoneException>(() => store.SweepMobiles(ref thrower));

            Assert.Equal(3, loops);
            Assert.Equal((4, 0), (RecordStore.Get<Hue>(m).Value, RecordStore.Has<Vitals>(m) ? 1 : 0));

            // after the loops (also one left by break or an exception) everything is allowed again
            store.Create();
            RecordStore.Delete(entry);
            RecordStore.Delete(m);
        }

        private struct Changer : IRecordVisitor<Serial, Position, MobileClock>
        {
            public Action Change;

            public readonly void Visit(in Serial a, in Position b, in MobileClock c) => Change();
        }

#if CUO_RECORD_STRESS
        [Fact]
        public void The_Stress_Build_Spoils_Refs_And_Child_Sets_Kept_Over_A_Change()
        {
            var store = new RecordStore();
            Record r = Item(store, 1), m = Mobile(store, 2);
            RecordStore.Set(r, new ItemPrice { Value = 5 });
            RecordStore.Set(r, new EquippedOn { Parent = 2 });
            ClassicUO.Ecs.Own.RecordSet worn = store.WornBy(2);
            ref Hue hue = ref RecordStore.Get<Hue>(r);
            ref ItemPrice price = ref RecordStore.Get<ItemPrice>(r);
            ref MobileInputs inputs = ref RecordStore.Get<MobileInputs>(m);
            ref EquippedOn link = ref RecordStore.Get<EquippedOn>(r);

            Record other = store.Create();
            Assert.Equal((0xFFFF, uint.MaxValue, uint.MaxValue, uint.MaxValue), (hue.Value, price.Value, inputs.Pushes, link.Parent));
            Assert.Equal((2, 5u, 2u, 2u), (RecordStore.Get<Hue>(r).Value, RecordStore.Get<ItemPrice>(r).Value, RecordStore.Get<MobileInputs>(m).Pushes, RecordStore.Get<EquippedOn>(r).Parent));

            // another record's create leaves the children alone, another child does not
            Assert.Equal(new uint[] { 1 }, Children(worn));
            RecordStore.Set(other, new EquippedOn { Parent = 2 });
            Assert.Throws<InvalidOperationException>(() => worn.ToArray());

            // nor does a clear, also when the same parent gets as many children again
            worn = store.WornBy(2);
            store.Clear();
            Assert.Throws<InvalidOperationException>(() => worn.ToArray());

            for (uint serial = 1; serial <= 2; serial++)
            {
                RecordStore.Set(Item(store, serial), new EquippedOn { Parent = 2 });
            }

            Assert.Throws<InvalidOperationException>(() => worn.ToArray());
        }
#endif

        // ---- layout and allocations

        // Columns.Bytes and Unsafe.As in RecordStore.At rest on these
        [Fact]
        public void The_Slot_Is_48_Bytes_And_Its_Fields_Do_Not_Overlap()
        {
            Assert.Equal(48, System.Runtime.CompilerServices.Unsafe.SizeOf<ClassicUO.Ecs.Own.Slot>());
            Assert.Equal(64, System.Runtime.CompilerServices.Unsafe.SizeOf<ClassicUO.Ecs.Own.MobileRow>());
            Assert.Equal(32, System.Runtime.CompilerServices.Unsafe.SizeOf<ClassicUO.Ecs.Own.ClockRow>());

            var taken = new Dictionary<int, string>();

            foreach (System.Reflection.FieldInfo f in typeof(ClassicUO.Ecs.Own.Slot).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
                .Where(f => f.FieldType != typeof(ItemDrawRow)))
            {
                int offset = f.GetCustomAttributes(typeof(System.Runtime.InteropServices.FieldOffsetAttribute), false).Cast<System.Runtime.InteropServices.FieldOffsetAttribute>().Single().Value;
                int size = (int)typeof(System.Runtime.CompilerServices.Unsafe).GetMethod("SizeOf").MakeGenericMethod(f.FieldType).Invoke(null, null);

                for (int b = offset; b < offset + size; b++)
                {
                    Assert.True(taken.TryAdd(b, f.Name), $"byte {b}: {f.Name} and {taken[b]}");
                }
            }

            Assert.Equal(48, taken.Count);
        }

#if !CUO_RECORD_STRESS // that build makes new arrays at every change
        [Fact]
        public void Nothing_Is_Allocated_After_The_Warm_Up()
        {
            var store = new RecordStore();
            Record item = Item(store, 1, true), mobile = Mobile(store, 2);
            Record[] many = Enumerable.Range(0, 300).Select(i => Item(store, (uint)i + 10)).ToArray();
            uint sum = 0;
            uint parent = 1000;

            AllocationAssert.Zero(() =>
            {
                // reads
                ClassicUO.Ecs.Own.EcsRow row = RecordStore.Row(item);
                sum += row.Get<Hue>().Value + (uint)RecordStore.Get<Steps>(mobile).Count;
                sum += RecordStore.TryGet(item, out Vitals v) ? v.Hits : 1u;

                // writes and tags
                RecordStore.Set(item, new Hue { Value = 3 });
                RecordStore.Set(item, new ItemPrice { Value = 3 });
                RecordStore.Remove<ItemPrice>(item);
                RecordStore.Untag<OnGround>(item);
                RecordStore.Tag<OnGround>(item);
                RecordStore.Untag<EquipmentDirty>(mobile);
                RecordStore.Tag<EquipmentDirty>(mobile);

                // parents: each call new serials, one with many children
                parent++;

                for (int i = 0; i < many.Length; i++)
                {
                    RecordStore.Set(many[i], new ContainedIn { Parent = i < 100 ? parent : parent + (uint)i });
                }

                foreach (Record c in store.ContainedBy(parent))
                {
                    sum += (uint)c.Slot;
                }

                // records
                for (int i = 0; i < 20; i++)
                {
                    RecordStore.Delete(mobile);
                    mobile = Mobile(store, 2);
                    RecordStore.Delete(store.Create(new EffectState()));
                }

                // queries
                foreach (Record d in store.DirtyEquipment())
                {
                    sum += (uint)d.Slot;
                }

                foreach (ref ActiveItemEntry e in store.ActiveEntryValues())
                {
                    sum += e.Serial;
                }

                var counter = new Counter();
                store.SweepMobiles(ref counter);
                store.SweepGroundItems(ref counter);
                store.SweepContainedItems(ref counter);
                store.MobileClocks(true, ref counter);
                sum += counter.Count;
            }, operationsPerBatch: 1);

            Assert.NotEqual(0u, sum);
        }
#endif

        private struct Counter : IRecordVisitor<Serial, Position, MobileClock>, IRecordVisitor<Serial, Position>, IParentedItemVisitor<ContainedIn>, IMobileClockVisitor
        {
            public uint Count;

            public void Visit(in Serial a, in Position b, in MobileClock c) => Count++;

            public void Visit(in Serial a, in Position b) => Count++;

            public void Visit(in Serial a, in Position b, in ContainedIn c, bool onGround) => Count++;

            public void Visit(in Serial a, in MobileClock c, ref readonly AnimationTimer t) => Count++;
        }
    }
}
