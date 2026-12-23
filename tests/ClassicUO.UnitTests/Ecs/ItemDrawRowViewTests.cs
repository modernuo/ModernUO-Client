// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Ecs;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    using RecordStore = ClassicUO.Ecs.Own.RecordStore;

    // ItemDrawRow is a view of the record's slot, not a copy.
    public class ItemDrawRowViewTests
    {
        private static Record Create(RecordStore store) => store.CreateItem
        (
            new Serial { Value = 1 }, new Graphic { Value = 2 }, new Hue { Value = 3 }, new Position { X = 4, Y = 5, Z = -6 }, new Facing { Value = 7 },
            new ClassicUO.Ecs.Flags { Value = 8 }, new ItemData { Stamp = ulong.MaxValue, Amount = 9, Layer = 10 }
        );

        [Fact]
        public void The_Row_Shows_The_Records_Values_And_Tags()
        {
            var store = new RecordStore();
            Record r = Create(store);
            ref ItemDrawRow row = ref RecordStore.Get<ItemDrawRow>(r);
            Assert.Equal((2, 3, 4, 5, -6, 8, 9, 10, 0), (row.Graphic, row.Hue, row.X, row.Y, row.Z, row.Flags, row.Amount, row.Layer, row.Bits));

            // a tag change is a structural change: the ref is taken again
            RecordStore.Tag<OnGround>(r);
            row = ref RecordStore.Get<ItemDrawRow>(r);
            Assert.Equal(ItemDrawRow.ON_GROUND, row.Bits);
            RecordStore.Tag<MultiTag>(r);
            RecordStore.Tag<ItemActive>(r);
            row = ref RecordStore.Get<ItemDrawRow>(r);
            Assert.Equal(ItemDrawRow.ON_GROUND | ItemDrawRow.MULTI, row.Bits);
            RecordStore.Untag<OnGround>(r);
            row = ref RecordStore.Get<ItemDrawRow>(r);
            Assert.Equal(ItemDrawRow.MULTI, row.Bits);

            row.Graphic = 20;
            row.Amount = 90;
            Assert.Equal((20, 90), (RecordStore.Get<Graphic>(r).Value, RecordStore.Get<ItemData>(r).Amount));
            RecordStore.Get<Position>(r) = new Position { X = 40, Y = 50, Z = 60 };
            Assert.Equal((40, 50, 60, 8), (row.X, row.Y, row.Z, row.Flags));
        }

        [Fact]
        public void A_Written_Row_Leaves_The_Other_Values_And_The_Tags()
        {
            var store = new RecordStore();
            Record r = Create(store);
            RecordStore.Tag<OnGround>(r);
            RecordStore.Set(r, new ItemDrawRow { Graphic = 11, Hue = 12, X = 13, Y = 14, Z = 15, Flags = 16, Amount = 17, Layer = 18 });

            Assert.True(RecordStore.Tagged<OnGround>(r) && RecordStore.Tagged<ItemTag>(r));
            Assert.Equal((1u, 7, ulong.MaxValue), (RecordStore.Get<Serial>(r).Value, RecordStore.Get<Facing>(r).Value, RecordStore.Get<ItemData>(r).Stamp));
            Assert.Equal((11, 12, 13, 14, 15, 16, 17, 18), (RecordStore.Get<Graphic>(r).Value, RecordStore.Get<Hue>(r).Value,
                RecordStore.Get<Position>(r).X, RecordStore.Get<Position>(r).Y, RecordStore.Get<Position>(r).Z,
                RecordStore.Get<ClassicUO.Ecs.Flags>(r).Value, RecordStore.Get<ItemData>(r).Amount, RecordStore.Get<ItemData>(r).Layer));
        }
    }
}
