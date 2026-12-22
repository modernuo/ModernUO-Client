#if CUO_DEVTOOLS
using System;
using System.Reflection;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

// The replay's static state tripwire over EcsRead's per-type statics, which the own store does not have.
public sealed partial class ReplayStaticStateTripwireTests
{
    [ReplayPoolAuditFact]
    public void TripwireRejectsChangingInitializedSchemaSlot() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeSchemaCorruption));

    public static void ProbeSchemaCorruption()
    {
        var store = Records.CreateStore();
        var entity = Records.Create(store, new ClassicUO.Ecs.Position());
        Records.Get<ClassicUO.Ecs.Position>(entity);
        var slot = typeof(ClassicUO.Ecs.EcsRead).GetNestedType("Slot`1", BindingFlags.NonPublic)
            .MakeGenericType(typeof(ClassicUO.Ecs.Position)).GetField("Value");
        int previous = (int)slot.GetValue(null);
        Console.WriteLine($"Initialized schema injection: {previous} -> {int.MaxValue}");
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() => Probe(() => slot.SetValue(null, int.MaxValue)));
            Assert.Contains("Allowlist predicate failed: ClassicUO.Ecs:ClassicUO.Ecs.EcsRead+Slot", error.Message);
            Assert.Throws<IndexOutOfRangeException>(() => { Records.Get<ClassicUO.Ecs.Position>(entity); });
        }
        finally { slot.SetValue(null, previous); }
        Records.Get<ClassicUO.Ecs.Position>(entity);
    }

    [Fact]
    public void PredicatesRejectInvalidColdSlot() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeSlotTransitions));

    public static void ProbeSlotTransitions()
    {
        var owner = typeof(ClassicUO.Ecs.EcsRead).GetNestedType("Slot`1", BindingFlags.NonPublic).MakeGenericType(typeof(ClassicUO.Ecs.Position));
        var rule = new AllowedStaticChange(owner, "Value", AllowedStaticChange.Kind.LazyInitOnly, "test");
        object previousSlot = rule.Field.GetValue(null);
        try
        {
            rule.Field.SetValue(null, 0);
            var check = rule.Capture();
            check();
            rule.Field.SetValue(null, int.MaxValue);
            Assert.ThrowsAny<Exception>(check);
            int expected = Ecs.RecordLibrary.SlotOf(typeof(ClassicUO.Ecs.Position));
            rule.Field.SetValue(null, expected);
            check();
            var initializedCheck = rule.Capture();
            initializedCheck();
            rule.Field.SetValue(null, 0);
            Assert.ThrowsAny<Exception>(initializedCheck);
        }
        finally { rule.Field.SetValue(null, previousSlot); }
    }
}
#endif
