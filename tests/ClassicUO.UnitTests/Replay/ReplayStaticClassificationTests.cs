#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayOfflineHostTests
{
    [Fact]
    public void StaticModelPoliciesCoverCurrentOwners()
    {
        // Runs before any packet: future merges name the missing policy at admission.
        using var models = new ReplayStaticModels(new ReplayRngStream(1, "primary", "xoshiro256**", 1, 0, 1, 2, 3, 4));
    }

    [Theory]
    [InlineData(typeof(UnclassifiedOwner), "NewUnclassifiedStatic")]
    [InlineData(typeof(UnclassifiedCollectionOwner), "NewCollection")]
    [InlineData(typeof(UnclassifiedArrayOwner), "NewArray")]
    public void UnknownStaticRequiresAFieldNamedPolicy(Type owner, string name)
    {
        using var models = new ReplayStaticModels(new ReplayRngStream(1, "primary", "xoshiro256**", 1, 0, 1, 2, 3, 4));
        var capture = typeof(ReplayStaticModels).GetMethod("Capture", BindingFlags.Instance | BindingFlags.NonPublic);
        var error = Assert.Throws<TargetInvocationException>(() => capture.Invoke(models, new object[] { owner, Array.Empty<string>() }));
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Contains(owner.FullName + "." + name, error.InnerException.Message);
    }

    private static class UnclassifiedOwner
    {
        internal static object NewUnclassifiedStatic = null;
    }

    private static class UnclassifiedCollectionOwner
    {
        internal static List<int> NewCollection = new();
    }

    private static class UnclassifiedArrayOwner
    {
        internal static object[] NewArray = { new object() };
    }

    [Fact]
    public void GroupRegistryAndEnabledStaticDiagnosticsAreIsolated() => ReplayCpuProbe.Run(typeof(ReplayOfflineHostTests), nameof(ProbeMetadataRegistry), ("CUO_STATIC_METADATA_CHECK", "1"));

    public static void ProbeMetadataRegistry()
    {
        using var fixture = new ReplayOfflineHostTests();
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var registry = typeof(RenderGroupSession).GetField("Worlds", flags);
        var uses = typeof(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck).GetField("_uses", flags);
        var mismatches = typeof(ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck).GetField("_mismatches", flags);
        var previous = (ConditionalWeakTable<object, RenderGroupSession>)registry.GetValue(null);
        var liveKey = new object();
        var replayKey = new object();
        var pack = new object();
        var session = RenderGroupSession.For(liveKey, pack);
        foreach (bool fault in new[] { false, true })
        {
            uses.SetValue(null, 101L);
            mismatches.SetValue(null, 9L);
            try
            {
                using var models = new ReplayStaticModels(new ReplayRngStream(1, "primary", "xoshiro256**", 1, 0, 1, 2, 3, 4));
                Assert.NotSame(previous, registry.GetValue(null));
                Assert.NotSame(session, RenderGroupSession.For(liveKey, pack));
                RenderGroupSession.For(replayKey, pack);
                Assert.Equal(0L, uses.GetValue(null));
                Assert.Equal(0L, mismatches.GetValue(null));
                ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveScalar(false, 1, "isolation-test", 0, 0);
                Assert.True((long)uses.GetValue(null) > 0, "The enabled checker must still count inside replay");
                if (fault) throw new ApplicationException("replay fault");
            }
            catch (ApplicationException) when (fault) { }
            Assert.Same(previous, registry.GetValue(null));
            Assert.Same(session, RenderGroupSession.For(liveKey, pack));
            Assert.False(previous.TryGetValue(replayKey, out _));
            Assert.Equal(101L, uses.GetValue(null));
            Assert.Equal(9L, mismatches.GetValue(null));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MetadataEmitterIdentityIsResetAndRestoredWithItsTable(bool fault)
    {
        var identity = typeof(LightEmitters).GetField("_metadataIdentity", BindingFlags.Static | BindingFlags.NonPublic);
        var table = typeof(LightEmitters).GetField("_static", BindingFlags.Static | BindingFlags.NonPublic);
        var enabled = typeof(LightEmitters).GetField("_metadataEnabled", BindingFlags.Static | BindingFlags.NonPublic);
        object oldIdentity = identity.GetValue(null), oldTable = table.GetValue(null), oldEnabled = enabled.GetValue(null);
        var marker = new object();
        bool[] live = { true, false };
        try
        {
            identity.SetValue(null, marker);
            table.SetValue(null, live);
            enabled.SetValue(null, true);
            try
            {
                using var models = new ReplayStaticModels(new ReplayRngStream(1, "primary", "xoshiro256**", 1, 0, 1, 2, 3, 4));
                Assert.Null(identity.GetValue(null));
                Assert.False((bool)enabled.GetValue(null));
                Assert.NotSame(live, table.GetValue(null));
                ((bool[])table.GetValue(null))[0] = false;
                identity.SetValue(null, new object());
                if (fault) throw new ApplicationException("replay fault");
            }
            catch (ApplicationException) when (fault) { }
            Assert.Same(marker, identity.GetValue(null));
            Assert.Same(live, table.GetValue(null));
            Assert.True(live[0]);
            Assert.True((bool)enabled.GetValue(null));
        }
        finally
        {
            identity.SetValue(null, oldIdentity);
            table.SetValue(null, oldTable);
            enabled.SetValue(null, oldEnabled);
        }
    }
}
#endif
