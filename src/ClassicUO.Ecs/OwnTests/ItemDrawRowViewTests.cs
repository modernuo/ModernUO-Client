// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Ecs;
using ClassicUO.Ecs.Own;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // Only in the own build: ItemDrawRow is a view of the record's slot, not a copy.
    public class ItemDrawRowViewTests
    {
        private static ClassicUO.Ecs.Own.Record Create(ClassicUO.Ecs.Own.RecordStore store) => store.CreateItem
        (
            new Serial { Value = 1 }, new Graphic { Value = 2 }, new Hue { Value = 3 }, new Position { X = 4, Y = 5, Z = -6 }, new Facing { Value = 7 },
            new ClassicUO.Ecs.Flags { Value = 8 }, new ItemData { Stamp = ulong.MaxValue, Amount = 9, Layer = 10 }, default
        );

        [Fact]
        public void The_Row_Shows_The_Records_Values_And_Tags()
        {
            var store = new ClassicUO.Ecs.Own.RecordStore();
            ClassicUO.Ecs.Own.Record r = Create(store);
            ref ItemDrawRow row = ref ClassicUO.Ecs.Own.RecordStore.Get<ItemDrawRow>(r);
            Assert.Equal((2, 3, 4, 5, -6, 8, 9, 10, 0), (row.Graphic, row.Hue, row.X, row.Y, row.Z, row.Flags, row.Amount, row.Layer, row.Bits));

            // a tag change is a structural change: the ref is taken again
            ClassicUO.Ecs.Own.RecordStore.Tag<OnGround>(r);
            row = ref ClassicUO.Ecs.Own.RecordStore.Get<ItemDrawRow>(r);
            Assert.Equal(ItemDrawRow.ON_GROUND, row.Bits);
            ClassicUO.Ecs.Own.RecordStore.Tag<MultiTag>(r);
            ClassicUO.Ecs.Own.RecordStore.Tag<ItemActive>(r);
            row = ref ClassicUO.Ecs.Own.RecordStore.Get<ItemDrawRow>(r);
            Assert.Equal(ItemDrawRow.ON_GROUND | ItemDrawRow.MULTI, row.Bits);
            ClassicUO.Ecs.Own.RecordStore.Untag<OnGround>(r);
            row = ref ClassicUO.Ecs.Own.RecordStore.Get<ItemDrawRow>(r);
            Assert.Equal(ItemDrawRow.MULTI, row.Bits);

            row.Graphic = 20;
            row.Amount = 90;
            Assert.Equal((20, 90), (ClassicUO.Ecs.Own.RecordStore.Get<Graphic>(r).Value, ClassicUO.Ecs.Own.RecordStore.Get<ItemData>(r).Amount));
            ClassicUO.Ecs.Own.RecordStore.Get<Position>(r) = new Position { X = 40, Y = 50, Z = 60 };
            Assert.Equal((40, 50, 60, 8), (row.X, row.Y, row.Z, row.Flags));
        }

        [Fact]
        public void A_Written_Row_Leaves_The_Other_Values_And_The_Tags()
        {
            var store = new ClassicUO.Ecs.Own.RecordStore();
            ClassicUO.Ecs.Own.Record r = Create(store);
            ClassicUO.Ecs.Own.RecordStore.Tag<OnGround>(r);
            ClassicUO.Ecs.Own.RecordStore.Set(r, new ItemDrawRow { Graphic = 11, Hue = 12, X = 13, Y = 14, Z = 15, Flags = 16, Amount = 17, Layer = 18 });

            Assert.True(ClassicUO.Ecs.Own.RecordStore.Tagged<OnGround>(r) && ClassicUO.Ecs.Own.RecordStore.Tagged<ItemTag>(r));
            Assert.Equal((1u, 7, ulong.MaxValue), (ClassicUO.Ecs.Own.RecordStore.Get<Serial>(r).Value, ClassicUO.Ecs.Own.RecordStore.Get<Facing>(r).Value, ClassicUO.Ecs.Own.RecordStore.Get<ItemData>(r).Stamp));
            Assert.Equal((11, 12, 13, 14, 15, 16, 17, 18), (ClassicUO.Ecs.Own.RecordStore.Get<Graphic>(r).Value, ClassicUO.Ecs.Own.RecordStore.Get<Hue>(r).Value,
                ClassicUO.Ecs.Own.RecordStore.Get<Position>(r).X, ClassicUO.Ecs.Own.RecordStore.Get<Position>(r).Y, ClassicUO.Ecs.Own.RecordStore.Get<Position>(r).Z,
                ClassicUO.Ecs.Own.RecordStore.Get<ClassicUO.Ecs.Flags>(r).Value, ClassicUO.Ecs.Own.RecordStore.Get<ItemData>(r).Amount, ClassicUO.Ecs.Own.RecordStore.Get<ItemData>(r).Layer));
        }
    }
}
