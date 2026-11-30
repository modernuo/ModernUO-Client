#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Collections;
using System.Reflection;
using Uo.Buffers;
using ClassicUO.UnitTests.Network;
using Xunit;
using static ClassicUO.UnitTests.Replay.AllowedStaticChange.Kind;

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed partial class ReplayStaticStateTripwireTests
{
    [ReplayPoolAuditFact]
    public void StaticStateTripwire() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(Probe));

    [ReplayPoolAuditFact]
    public void StaticStateTripwireWithAuthoredGroupFacts() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeAuthoredGroupFacts));

    public static void ProbeAuthoredGroupFacts() => Probe(null, ReplayOfflineHostTests.ExerciseAuthoredGroupFacts);

    [ReplayPoolAuditFact]
    public void StaticStateTripwireWithWaveDiagnostics() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeAuthoredGroupFacts),
        ("CUO_RENDER_ANIMATION_PHASE_CHECK", "1"), ("CUO_RENDER_CAPABILITY_CHECK", "1"),
        ("CUO_RENDER_CLIP_CHECK", "1"), ("CUO_RENDER_CORPSE_CHECK", "1"),
        ("CUO_RENDER_EFFECT_ANCHOR_CHECK", "1"), ("CUO_RENDER_GROUP_CHECK", "1"),
        ("CUO_RENDER_GROUP_ORDER_CHECK", "1"), ("CUO_RENDER_ITEM_VARIANT_CHECK", "1"),
        ("CUO_RENDER_METADATA_CHECK", "1"), ("CUO_RENDER_PLACEMENT_CHECK", "1"),
        ("CUO_RENDER_POSE_CHECK", "1"), ("CUO_RENDER_ROOF_CHECK", "1"),
        ("CUO_RENDER_SHADOW_FACTS_CHECK", "1"), ("CUO_STATIC_METADATA_CHECK", "1"));

    [Fact]
    public void FingerprintDetectsBlowfishDeepMutation()
    {
        var owner = typeof(ClassicUO.Client).Assembly.GetTypes().Single(t => t.GetField("g_seed_table", BindingFlags.Public | BindingFlags.Static) != null);
        var graph = (byte[][][][])owner.GetField("g_seed_table", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        byte old = graph[0][0][0][0];
        try
        {
            string before = StaticStateFingerprint.Of(graph);
            graph[0][0][0][0] ^= 1;
            Assert.NotEqual(before, StaticStateFingerprint.Of(graph));
        }
        finally { graph[0][0][0][0] = old; }
    }

    [ReplayPoolAuditFact]
    public void TripwireRejectsPreviousRentalCorruption() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeRentalCorruption));

    [Fact]
    public void FingerprintDetectsAsyncLocalValue()
    {
        var ambient = new System.Threading.AsyncLocal<int> { Value = 1 };
        string before = StaticStateFingerprint.Of(ambient);
        ambient.Value = 2;
        Assert.NotEqual(before, StaticStateFingerprint.Of(ambient));
    }

    [Fact]
    public void InventoryFindsRuntimeConstructedPool() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeRuntimePool));

    public static void ProbeRuntimePool()
    {
        using var fixture = new ReplayOfflineHostTests();
        var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("RuntimeMarker"), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("Markers");
        var marker = module.DefineType("OnlyAtRuntime").CreateType();
        var poolType = typeof(STArrayPool<>).MakeGenericType(marker);
        object pool = poolType.GetProperty("ThreadLocal").GetValue(null);
        var inventory = new StaticStateFingerprint(typeof(STArrayPool<>).Assembly);
        var before = inventory.Capture();
        Assert.Contains("Uo.Buffers:" + poolType.FullName + ".t_current", before.Keys);
        var lateMarker = module.DefineType("LateRuntimeOwner").CreateType();
        var latePoolType = typeof(STArrayPool<>).MakeGenericType(lateMarker);
        object latePool = latePoolType.GetProperty("ThreadLocal").GetValue(null);
        var after = inventory.Capture();
        Assert.Contains("Uo.Buffers:" + latePoolType.FullName + ".t_current", after.Keys.Except(before.Keys));
        GC.KeepAlive(latePool);
        GC.KeepAlive(pool);
    }

    public static void ProbeRentalCorruption()
    {
        byte[] live = BufferPool.Rent<byte>(32);
        live[0] = 17;
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() => Probe(() => live[0] = 99));
            Assert.Equal("Previous rental content changed", error.Message);
        }
        finally { BufferPool.Return(live); }
    }

    // Exact fields only (compiler caches resolved from reviewed source stores). No namespace/type wildcards.
    private static readonly Dictionary<string, AllowedStaticChange> Allowlist = BuildAllowlist();

    private static Dictionary<string, AllowedStaticChange> BuildAllowlist()
    {
        var entries = new Dictionary<string, AllowedStaticChange>(StringComparer.Ordinal);
        void Add(Type type, AllowedStaticChange.Kind predicate, string why, params string[] fields)
        {
            foreach (string field in fields) entries.Add(type.Assembly.GetName().Name + ":" + type.FullName + "." + field, new AllowedStaticChange(type, field, predicate, why));
        }
        const string pool = "Allocator telemetry/free storage only. Every original outstanding rental retains identity/status/length/content; no new outstanding rentals; global/per-use accounting checked separately.";
        Add(typeof(LargeBufferPool), MonotonicCounter, "Cumulative allocator telemetry/high-water marks; never control rent/return decisions. See grep evidence.", "AllocatedBytes", "Dropped", "HighWaterBytes", "Misses", "Rents", "Returns",
            "_classMisses", "_useAllocated", "_useDropped", "_useMisses", "_useOutHigh", "_useRents");
        Add(typeof(PoolAudit), RentalHistory, "Weak rent history may grow; strongly held original outstanding rentals retain identity/status/length/content; new outstanding rentals and misuse counters fail.", "_rents");
        Add(typeof(Gen2Epoch), AllocatorEpoch, "Allocator trim signal: monotone and bounded by actual gen2 collection count; no gameplay payload.", "_value");
        Add(typeof(PoolStats), AppendOnlyRegistry, "Weak registry gains the explicitly listed per-thread pools; it owns no gameplay state or rented buffers.", "_stPools");
        Add(typeof(ClassicUO.Utility.ZlibInflater), ResetBeforeUse, "Thread-local decoder scratch: every TryDecompress starts with Reset, so no previous stream is observable.", "_decoder");
        const string function = "Compiler-generated cached stateless function; exact emitted target, singleton and initialized identity stay fixed.";
        void Caches(IEnumerable<(FieldInfo Field, MethodInfo Target)> caches)
        {
            foreach (var cache in caches)
                entries.Add(cache.Field.DeclaringType.Assembly.GetName().Name + ":" + cache.Field.DeclaringType.FullName + "." + cache.Field.Name,
                    new AllowedStaticChange(cache.Field, cache.Target, function));
        }
        void Cached(Type owner, string method, int count, params Type[] arguments) => Caches(CachedStaticDelegate.Find(owner, method, count, arguments));
        Cached(typeof(ClassicUO.Ecs.WorldMirror), "BuildContents", 1);
        var ecs = typeof(ClassicUO.Ecs.EcsRead).GetNestedType("Slot`1", BindingFlags.NonPublic);
        foreach (var component in new[]
        {
            typeof(ClassicUO.Ecs.AnimationTimer), typeof(ClassicUO.Ecs.ContainedIn), typeof(ClassicUO.Ecs.EffectState),
            typeof(ClassicUO.Ecs.EntityName), typeof(ClassicUO.Ecs.EquippedOn), typeof(ClassicUO.Ecs.Facing),
            typeof(ClassicUO.Ecs.Flags), typeof(ClassicUO.Ecs.Graphic), typeof(ClassicUO.Ecs.Hue),
            typeof(ClassicUO.Ecs.ItemData), typeof(ClassicUO.Ecs.MobileClock), typeof(ClassicUO.Ecs.MobileTraits),
            typeof(ClassicUO.Ecs.Position), typeof(ClassicUO.Ecs.Steps)
        }) Add(ecs.MakeGenericType(component), LazyInitOnly, "Only 0-to-schema StructIndex+1 initialization; every initialized index stays equal. ThreadStatic _found remains checked.", "Value");
        var replay = typeof(Uo.Replay.ReplayHeader).Assembly;
        Cached(replay.GetType("Uo.Replay.ReplayCanonicalJson", true), "Write", 1);
        Cached(replay.GetType("Uo.Replay.ReplayJsonContext", true), "Create_ReplayPacketDefinition", 3);
        Cached(replay.GetType("Uo.Replay.ReplayJsonContext", true), "ReplayPacketDefinitionPropInit", 12);
        Add(replay.GetType("Uo.Replay.ReplayJsonContext", true), AppendOnlyJsonMetadata,
            "Generated JSON serialization/type metadata cache and immutable options; stateless accessors/constructors retain no header/world/session instance.", "<Default>k__BackingField");
        Add(typeof(ClassicUO.Resources.ResGeneral), LazyInitOnly, "Only null-to-expected catalog initialization; existing manager identity and all loaded catalog semantics stay fixed.", "resourceMan");
        Add(typeof(ClassicUO.Resources.ResErrorMessages), LazyInitOnly, "Only null-to-expected error catalog initialization; existing manager identity and all loaded catalog semantics stay fixed.", "resourceMan");
        Cached(typeof(ClassicUO.Utility.Cp1252), "GetStringTable", 1);
        Cached(typeof(ClassicUO.Game.Managers.CommandManager), "Initialize", 1);
        Cached(typeof(ClassicUO.Game.Scenes.GameScene), "CreateSettleGate", 1);
        Cached(typeof(ClassicUO.Replay.ReplayOfflineHost), "End", 2);
        Cached(typeof(Uo.Pack.RenderPlacementSet), ".ctor", 6);
        Cached(typeof(ClassicUO.Game.Map.RenderGroupIndex), ".ctor", 3);
        Cached(typeof(ClassicUO.Game.Map.RenderGroupIndex), "LoadValidated", 1);
        Cached(typeof(ClassicUO.Game.Map.RenderGroupSession), "For", 1);
        Cached(typeof(Uo.Pack.RenderGroupTemplate), ".ctor", 1);
        Cached(typeof(ClassicUO.Game.Map.RenderGroupIndex), "Empty", 1);
        // Exactly the nested member-key selector in the reviewed constructor's group projection.
        var groupProjection = CachedStaticDelegate.Find(typeof(ClassicUO.Game.Map.RenderGroupIndex), ".ctor", 3)
            .Single(cache => cache.Target.ReturnType == typeof(Uo.Pack.RenderPlacementRecord[]) &&
                cache.Target.GetParameters().Select(p => p.ParameterType)
                    .SequenceEqual(new[] { typeof(IGrouping<uint, Uo.Pack.RenderPlacementRecord>) }));
        Caches(CachedStaticDelegate.Find(groupProjection.Target, 1));
        var client = typeof(ClassicUO.Client).Assembly;
        var types = new[]
        {
            typeof(byte), typeof(char), typeof(uint), typeof(Tuple<ushort, string>),
            client.GetType("ClassicUO.Game.Scenes.LegacyItemRuns+Run", true)
        };
        foreach (var type in types)
        {
            Add(typeof(STArrayPool<>).MakeGenericType(type), ThreadPoolStorage, pool, "t_current");
            if (type != typeof(byte))
                Cached(typeof(PoolStats), "Register", 1, type);
        }
        return entries;
    }

    private static object[] AuditKeys()
    {
        var rents = (IEnumerable)typeof(PoolAudit).GetField("_rents", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        return rents.Cast<object>().Select(pair => pair.GetType().GetProperty("Key").GetValue(pair)).ToArray();
    }

    private static int OutstandingRents() => OutstandingRents(AuditKeys());

    private static int OutstandingRents(object[] keys)
    {
        object rents = typeof(PoolAudit).GetField("_rents", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        var tryGetValue = rents.GetType().GetMethod("TryGetValue");
        int count = 0;
        foreach (object key in keys)
        {
            var args = new[] { key, null };
            Assert.True((bool)tryGetValue.Invoke(rents, args));
            object info = args[1];
            if ((bool)info.GetType().GetField("Rented").GetValue(info)) count++;
        }
        return count;
    }

    public static void Probe() => Probe(null);

    private static void Probe(Action afterCorpus, Action duringReplay = null)
    {
        Assert.True(ClassicUO.FrameStats.On);
        Assert.True(PoolAudit.Enabled);
        Assert.NotNull(typeof(BufferPool).GetMethod("RentAuditedShared", BindingFlags.Static | BindingFlags.NonPublic)); // Build the gate with -p:CuoReplayPoolAudit=true.
        using var runtime = new RuntimeSharedState();
        using var fixture = new ReplayOfflineHostTests();
        string[] assemblies = { "cuo", "ClassicUO.Renderer", "ClassicUO.Assets", "ClassicUO.Utility", "Uo.Render", "Uo.Buffers", "ClassicUO.Ecs", "ClassicUO.IO", "Uo.Pack", "Uo.Replay" };
        var fingerprint = new StaticStateFingerprint(assemblies
            .Select(System.Reflection.Assembly.Load).ToArray());
        // Resolve/initialize the inventory before Begin; there is deliberately no replay warm-up here.
        fingerprint.Capture();
        ClassicUO.Input.Mouse.CancelDoubleClick = false;
        var allowedChecks = Allowlist.ToDictionary(p => p.Key, p => p.Value.Capture());
        var before = fingerprint.Capture();
        foreach (string assembly in assemblies)
            Assert.Contains(before.Keys, key => key.StartsWith(assembly + ":", StringComparison.Ordinal));
        var run = typeof(ClassicUO.Client).Assembly.GetType("ClassicUO.Game.Scenes.LegacyItemRuns+Run", true);
        Assert.Contains("Uo.Buffers:" + typeof(STArrayPool<>).MakeGenericType(run).FullName + ".t_current", before.Keys);
        Assert.Contains("cuo:ClassicUO.Game.GameObjects.Entity._hitsPercText", before.Keys); // private readonly array
        int rents = OutstandingRents();
        var rentals = new ReplayRentalSnapshot();
        runtime.Capture();
        long outstandingBytes = LargeBufferPool.OutstandingBytes;
        var uses = Enumerable.Range(0, LargeBufferPool.UseCount).Select(i => LargeBufferPool.StatsOf((LargeUse)i)).ToArray();
        object[] auditKeys = null;
        // PoolAudit uses weak keys. A missing Return must not disappear in a GC during the corpus or
        // the subsequent reflection walk. No collection may occur until every new key is held strongly.
        Assert.True(GC.TryStartNoGCRegion(64L << 20, disallowFullBlockingGC: true), "Cannot secure the bounded CPU rent-audit interval");
        try
        {
            fixture.DriveStaticStateCorpus(duringReplay);
            afterCorpus?.Invoke();
            auditKeys = AuditKeys();
        }
        finally { GC.EndNoGCRegion(); }
        rentals.Verify();
        Assert.Equal(rents, OutstandingRents(auditKeys));
        runtime.Verify();
        var after = fingerprint.Capture();
        RequireClassifiedChanges(after.Keys.Except(before.Keys), "New replay static fields"); // Even allowlisted runtime owners must exist before Begin.
        string root = Environment.GetEnvironmentVariable("CUO_REPLAY_PROBE_OUTPUT");
        File.WriteAllLines(Path.Combine(root, "before.tsv"), before.Select(p => p.Key + "\t" + p.Value));
        File.WriteAllLines(Path.Combine(root, "after.tsv"), after.Select(p => p.Key + "\t" + p.Value));
        var changes = after.Where(p => !before.TryGetValue(p.Key, out string old) || old != p.Value).Select(p => p.Key).ToArray();
        File.WriteAllLines(Path.Combine(root, "changes.txt"), changes);
        File.WriteAllLines(Path.Combine(root, "allowlist.tsv"), Allowlist.Select(p => p.Key + "\t" + p.Value));
        Console.WriteLine($"Static inventory: {before.Count} fields; changed: {changes.Length}");
        foreach (string name in changes) Console.WriteLine(name + (Allowlist.TryGetValue(name, out var why) ? " ALLOWED: " + why : " UNEXPECTED"));
        RequireClassifiedChanges(changes.Where(name => !Allowlist.ContainsKey(name)), "Unclassified replay static changes");
        Assert.All(Allowlist, p => { Assert.True(before.ContainsKey(p.Key), "Stale allowlist entry: " + p.Key); Assert.False(string.IsNullOrWhiteSpace(p.Value.ToString())); });
        foreach (var check in allowedChecks)
        {
            try { check.Value(); }
            catch (Exception ex) { throw new InvalidOperationException("Allowlist predicate failed: " + check.Key + " " + Allowlist[check.Key], ex); }
        }
        GC.KeepAlive(allowedChecks);
        Assert.Equal(rents, OutstandingRents(auditKeys));
        GC.KeepAlive(auditKeys);
        rentals.Verify();
        runtime.Verify();
        Assert.Equal(outstandingBytes, LargeBufferPool.OutstandingBytes);
        foreach (int i in Enumerable.Range(0, LargeBufferPool.UseCount))
        {
            var afterUse = LargeBufferPool.StatsOf((LargeUse)i);
            Assert.Equal(uses[i].OutCount, afterUse.OutCount);
            Assert.Equal(uses[i].OutBytes, afterUse.OutBytes);
        }
        Assert.Equal(0, Uo.Buffers.PoolAudit.DoubleReturns);
        Assert.Equal(0, Uo.Buffers.PoolAudit.ForeignReturns);
        Assert.Equal(0, Uo.Buffers.PoolAudit.WrongThread);
    }

    private static void RequireClassifiedChanges(IEnumerable<string> fields, string message)
    {
        string[] names = fields.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (names.Length != 0)
            throw new InvalidOperationException(message + ":\n" + string.Join("\n", names) + "\nClassify each field with its isolation policy; do not broaden a predicate.");
    }

    [ReplayPoolAuditFact]
    public void TripwireNamesUnclassifiedStatic() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(ProbeUnclassifiedStatic));

    public static void ProbeUnclassifiedStatic()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Probe(() => ClassicUO.Game.Scenes.LightEmitters.InvalidateRows()));
        Assert.Contains("Unclassified replay static changes:", error.Message);
        Assert.Contains("cuo:ClassicUO.Game.Scenes.LightEmitters.<Epoch>k__BackingField", error.Message);
    }

    [Fact]
    public void FingerprintDetectsReadonlyCollectionsAndShallowReferenceMutation()
    {
        Assert.NotEqual(StaticStateFingerprint.Of(0.0f), StaticStateFingerprint.Of(-0.0f));
        var array = new[] { 1, 2 };
        string before = StaticStateFingerprint.Of(array);
        array[1] = 3;
        Assert.NotEqual(before, StaticStateFingerprint.Of(array));
        var values = new List<int> { 1, 2 };
        before = StaticStateFingerprint.Of(values);
        values[1] = 3; // unchanged count must still trip
        Assert.NotEqual(before, StaticStateFingerprint.Of(values));
        var holder = new Holder();
        before = StaticStateFingerprint.Of(holder);
        holder.Values.Add(1);
        Assert.NotEqual(before, StaticStateFingerprint.Of(holder));
        Assert.NotEqual(StaticStateFingerprint.Of(new Holder()), StaticStateFingerprint.Of(new Holder()));
    }

    private sealed class Holder
    {
        internal readonly List<int> Values = new();
    }
}
#endif
