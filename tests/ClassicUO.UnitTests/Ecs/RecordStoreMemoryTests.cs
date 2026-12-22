// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using ClassicUO.Ecs;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // What the store of this build (behind the seam) holds for 25,000 items and 500 mobiles. Not a test: it does nothing unless
    // CUO_RECORD_MEMORY=<output file> is set. Run it alone, once per CuoRecordStore value.
    [Trait("Category", "Manual")]
    public class RecordStoreMemoryTests
    {
        [Fact]
        public void Measure()
        {
            string output = Environment.GetEnvironmentVariable("CUO_RECORD_MEMORY");

            if (string.IsNullOrEmpty(output))
            {
                return;
            }

            // what the first store of a process builds once is not the store's
            object first = Fill(10, 10);
            long before = GC.GetTotalMemory(true);
            object store = Fill(25_000, 500);
            long after = GC.GetTotalMemory(true);
            GC.KeepAlive(first);
            GC.KeepAlive(store);
            File.WriteAllText(output, $"{store.GetType().FullName}: {after - before} bytes for 25,000 items and 500 mobiles\n");
        }

        // half the items on the ground, the others worn or in one of 500 containers
        private static object Fill(int items, int mobiles)
        {
            var store = Records.CreateStore();
            var equipment = new EquipmentSlots();

            for (int i = 0; i < mobiles; i++)
            {
                Record m = Records.CreateMobile(store, new Serial { Value = (uint)i }, default, default, default, default, default, default, default, in equipment, default, false);
                Records.Set(m, new AnimationTimer(), new Steps(), new MobileClock());
                Records.Set(m, new Vitals());
                Records.RemoveTag<EquipmentDirty>(m);
            }

            for (int i = 0; i < items; i++)
            {
                Record item = Records.CreateItem(store, new Serial { Value = (uint)i }, default, default, default, default, default, default, default);

                if (i % 2 == 0)
                {
                    Records.AddTag<OnGround>(item);
                }
                else if (i % 4 == 1)
                {
                    Records.Set(item, new EquippedOn { Parent = (uint)(i % 500) });
                }
                else
                {
                    Records.Set(item, new ContainedIn { Parent = (uint)(i % 500) });
                }
            }

            return store;
        }
    }
}
