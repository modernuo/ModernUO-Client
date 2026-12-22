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

        public static object EmptyView => Array.Empty<object>();

        public static bool IsEmptyView(object obj) => false;
    }
}
