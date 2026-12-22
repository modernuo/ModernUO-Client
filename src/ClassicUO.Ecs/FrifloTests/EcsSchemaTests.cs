// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Ecs;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    public class EcsSchemaTests
    {
        // P1 (every client once crashed at login with "IComponent type not found: MobileNotoriety"): NativeAOT's
        // schema has only what EcsSchema registers, so every component and tag type of ClassicUO.Ecs must be registered. A
        // test process may build Friflo's reflection schema first and so never sees the gap; this compares the lists.
        [Fact]
        public void Every_Component_And_Tag_Type_Is_Registered_In_The_Schema()
        {
            Type[] kinds = typeof(WorldMirror).Assembly.GetTypes()
                .Where(t => t.IsValueType && (typeof(IRecordData).IsAssignableFrom(t) || typeof(IRecordTag).IsAssignableFrom(t)))
                .ToArray();

            kinds.Should().Contain(new[] { typeof(EntityName), typeof(Vitals), typeof(MobileNotoriety), typeof(ItemPrice), typeof(ItemData) });
            EcsSchema.RegisteredTypes.Should().BeEquivalentTo(kinds);
        }
    }
}
