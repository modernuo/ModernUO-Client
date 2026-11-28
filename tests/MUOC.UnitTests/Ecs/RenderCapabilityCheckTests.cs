#if MUOC_DEVTOOLS
using System.Reflection;
using MUOC.Game;
using Uo.Pack;
using Xunit;

namespace MUOC.UnitTests.Ecs;

[Collection("SpanBuffersCollection")]
public class RenderCapabilityCheckTests
{
    [Fact]
    public void CheckerObservesUseAndDetectsMutatedVisualClassification()
    {
        var type = typeof(AnimationRules).Assembly.GetType("MUOC.Rendering.Diagnostics.RenderCapabilityCheck");
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var observe = type.GetMethod("Observe", flags);
        var conditional = observe.GetCustomAttribute<System.Diagnostics.ConditionalAttribute>();
        Assert.Equal("MUOC_DEVTOOLS", conditional.ConditionString);
        bool on = (bool)type.GetField("On", flags).GetValue(null);
        long checks = (long)type.GetField("_checks", flags).GetValue(null);
        long mismatches = (long)type.GetField("_mismatches", flags).GetValue(null);
        observe.Invoke(null, new object[] { false, (ushort)400, default(PoseVisualFacts), 0, 1 });
        observe.Invoke(null, new object[] { false, (ushort)400, default(PoseVisualFacts), 0, 0 });
        Assert.Equal(checks + (on ? 2 : 0), (long)type.GetField("_checks", flags).GetValue(null));
        Assert.Equal(mismatches + (on ? 1 : 0), (long)type.GetField("_mismatches", flags).GetValue(null));
    }
}
#endif
