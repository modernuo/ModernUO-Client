#if CUO_DEVTOOLS
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;
using ClassicUO.Resources;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayStaticStateTripwireTests
{
    [Fact]
    public void ColdDelegatePredicateRejectsMulticast()
    {
        var cache = Assert.Single(CachedStaticDelegate.Find(typeof(ClassicUO.Game.Managers.CommandManager), "Initialize", 1));
        var field = cache.Field;
        var rule = new AllowedStaticChange(field, cache.Target, "test");
        object previous = field.GetValue(null);
        try
        {
            field.SetValue(null, null);
            var check = rule.Capture();
            new ClassicUO.Game.Managers.CommandManager(null).Initialize();
            var legitimate = (Delegate)field.GetValue(null);
            Assert.NotNull(legitimate);
            check();
            field.SetValue(null, Delegate.Combine(legitimate, legitimate));
            Assert.ThrowsAny<Exception>(check);
        }
        finally { field.SetValue(null, previous); }
    }

    [ReplayPoolAuditFact]
    public void TripwireRejectsReplacingInitializedCatalog() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeCatalogReplacement));

    public static void ProbeCatalogReplacement()
    {
        var field = typeof(ResGeneral).GetField("resourceMan", BindingFlags.Static | BindingFlags.NonPublic);
        var original = ResGeneral.ResourceManager;
        string before = ResGeneral.AConferenceModeratorKickedYou;
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() => Probe(() =>
            {
                field.SetValue(null, new CorruptCatalog());
                Assert.Equal("REVIEW-CORRUPTED-LIVE-TEXT", ResGeneral.AConferenceModeratorKickedYou);
            }));
            Assert.Contains("Allowlist predicate failed: cuo:ClassicUO.Resources.ResGeneral.resourceMan", error.Message);
        }
        finally { field.SetValue(null, original); }
        Assert.Equal(before, ResGeneral.AConferenceModeratorKickedYou);
    }

    private sealed class CorruptCatalog : ResourceManager
    {
        public override string GetString(string name, CultureInfo culture) => "REVIEW-CORRUPTED-LIVE-TEXT";
    }

    [ReplayPoolAuditFact]
    public void TripwireRejectsOutstandingRentalInFreeStorage() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeFreeStorageAlias));

    public static void ProbeFreeStorageAlias()
    {
        byte[] live = Uo.Buffers.BufferPool.Rent<byte>(32);
        var pool = Uo.Buffers.STArrayPool<byte>.ThreadLocal;
        var cache = (Array)pool.GetType().GetField("_cache", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pool);
        object saved = null;
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() => Probe(() =>
            {
                saved = cache.GetValue(1);
                object slot = cache.GetValue(1);
                slot.GetType().GetField("Array").SetValue(slot, live);
                cache.SetValue(slot, 1);
            }));
            Assert.Contains("Allowlist predicate failed: Uo.Buffers:Uo.Buffers.STArrayPool", error.Message);
            Assert.Contains("Outstanding rental in free storage", error.InnerException.Message);
        }
        finally
        {
            if (saved != null) cache.SetValue(saved, 1);
            Uo.Buffers.BufferPool.Return(live);
        }
    }

    [Fact]
    public void PredicatesRejectCounterRegression() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbePredicateTransitions));

    public static void ProbePredicateTransitions()
    {
        var counter = new AllowedStaticChange(typeof(Uo.Buffers.LargeBufferPool), "Rents", AllowedStaticChange.Kind.MonotonicCounter, "test");
        long previousRents = Uo.Buffers.LargeBufferPool.Rents;
        try
        {
            Uo.Buffers.LargeBufferPool.Rents = 10;
            var check = counter.Capture();
            Uo.Buffers.LargeBufferPool.Rents = 11;
            check();
            Uo.Buffers.LargeBufferPool.Rents = 9;
            Assert.ThrowsAny<Exception>(check);
        }
        finally { Uo.Buffers.LargeBufferPool.Rents = previousRents; }
    }

    [Fact]
    public void MetadataPredicateRejectsRemovingExistingSchema() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeMetadataRemoval));

    public static void ProbeMetadataRemoval()
    {
        var owner = typeof(Uo.Replay.ReplayHeader).Assembly.GetType("Uo.Replay.ReplayJsonContext", true);
        var rule = new AllowedStaticChange(owner, "<Default>k__BackingField", AllowedStaticChange.Kind.AppendOnlyJsonMetadata, "test");
        var context = rule.Field.GetValue(null);
        owner.GetProperty("ReplayHeader").GetValue(context);
        var field = owner.GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(System.Text.Json.Serialization.Metadata.JsonTypeInfo<>)
                && f.FieldType.GetGenericArguments()[0] == typeof(Uo.Replay.ReplayHeader));
        object previous = field.GetValue(context);
        var check = rule.Capture();
        check();
        try
        {
            field.SetValue(context, null);
            Assert.ThrowsAny<Exception>(check);
        }
        finally { field.SetValue(context, previous); }
        check();
    }

    [Fact]
    public void MetadataPredicateRejectsForgedColdSchema() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeForgedMetadata));

    public static void ProbeForgedMetadata()
    {
        var owner = typeof(Uo.Replay.ReplayHeader).Assembly.GetType("Uo.Replay.ReplayJsonContext", true);
        var rule = new AllowedStaticChange(owner, "<Default>k__BackingField", AllowedStaticChange.Kind.AppendOnlyJsonMetadata, "test");
        var context = (System.Text.Json.Serialization.JsonSerializerContext)rule.Field.GetValue(null);
        var field = owner.GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(System.Text.Json.Serialization.Metadata.JsonTypeInfo<>)
                && f.FieldType.GetGenericArguments()[0] == typeof(Uo.Replay.ReplayHeader));
        object previous = field.GetValue(context);
        try
        {
            field.SetValue(context, null);
            var check = rule.Capture();
            owner.GetProperty("ReplayHeader").GetValue(context);
            check(); // trusted cold initialization remains admissible
            var forged = System.Text.Json.Serialization.Metadata.JsonTypeInfo.CreateJsonTypeInfo<Uo.Replay.ReplayHeader>(context.Options);
            string liveSession = "retained live session payload";
            forged.CreateObject = () => throw new InvalidOperationException(liveSession);
            forged.OriginatingResolver = context;
            field.SetValue(context, forged);
            Assert.ThrowsAny<Exception>(check);
        }
        finally { field.SetValue(context, previous); }
    }
}
#endif
