// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.UnitTests.Ecs
{
    // The own store's half of what FrifloTests/RecordLibrary.cs tells the tests about the library: there is no schema, no
    // static per component type and no view that cannot be enumerated.
    internal static class RecordLibrary
    {
        public static void CreateSchemas() { }

        public static int SlotOf(Type component) => throw new NotSupportedException();

        public static IEnumerable<Type> ReadSlots() => Array.Empty<Type>();

        /// <summary>This build's store is the reference: it may write the files both builds are checked against.</summary>
        public static bool IsReference => false;

        /// <summary>The next record created gets the id and the generation of <paramref name="stale"/>, whose record was the last one
        /// deleted. The store itself never gives a generation again (it retires the slot), so the generation is set back: what
        /// the callers do with a handle that is valid for another record stays covered.</summary>
        public static void WrapTo(ClassicUO.Ecs.Own.RecordStore store, ClassicUO.Ecs.Own.Record stale)
        {
            ClassicUO.Ecs.Own.Record t = store.Create();

            if (t.Slot != stale.Slot || stale.Generation < 3)
            {
                throw new InvalidOperationException($"the stale handle's id was not reused, or it is the id's first record: {stale}, now {t}");
            }

            // the delete adds one, the next create another
            ClassicUO.Ecs.Own.RecordStore.Delete(ClassicUO.Ecs.Own.RecordStore.SetGenerationForTests(t, stale.Generation - 2));
        }

        public static object EmptyView => Array.Empty<object>();

        public static bool IsEmptyView(object obj) => false;
    }
}
