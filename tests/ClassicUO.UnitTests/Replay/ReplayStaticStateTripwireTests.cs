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

namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed class ReplayStaticStateTripwireTests
{
    [Fact]
    public void StaticStateTripwire() => ReplayCpuProbe.Run(typeof(ReplayStaticStateTripwireTests), nameof(Probe));

    // Exact field names only. No namespace/type wildcards: every exception needs its own safety argument.
    private static readonly Dictionary<string, string> Allowlist = BuildAllowlist();

    private static Dictionary<string, string> BuildAllowlist()
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(Type type, string why, params string[] fields)
        {
            foreach (string field in fields) entries.Add(type.Assembly.GetName().Name + ":" + type.FullName + "." + field, why);
        }
        const string pool = "Allocator telemetry/free storage only; no live rented buffer changes. Outstanding bytes/count and rent audit are checked separately.";
        Add(typeof(LargeBufferPool), pool, "AllocatedBytes", "Dropped", "HighWaterBytes", "Misses", "Rents", "Returns",
            "_classMisses", "_useAllocated", "_useDropped", "_useMisses", "_useOutHigh", "_useRents");
        Add(typeof(PoolAudit), "Weak rent history may grow; the number still rented and all misuse counters must be unchanged.", "_rents");
        Add(typeof(PoolStats), "Weak registry gains the explicitly listed per-thread pools; it owns no gameplay state or rented buffers.", "_stPools");
        Add(typeof(ClassicUO.Utility.ZlibInflater), "Thread-local decoder scratch: every TryDecompress starts with Reset, so no previous stream is observable.", "_decoder");
        const string function = "Compiler-generated cached stateless function; lazy delegate identity cannot affect live session values.";
        Add(typeof(ClassicUO.Utility.Cp1252).GetNestedType("<>c", BindingFlags.NonPublic), function, "<>9__13_0");
        Add(typeof(ClassicUO.Game.Managers.CommandManager).GetNestedType("<>c", BindingFlags.NonPublic), function, "<>9__3_4");
        Add(typeof(ClassicUO.Game.Scenes.GameScene).GetNestedType("<>c", BindingFlags.NonPublic), function, "<>9__431_0");
        Add(typeof(ClassicUO.Replay.ReplayOfflineHost).GetNestedType("<>c", BindingFlags.NonPublic), function, "<>9__71_2", "<>9__71_3");
        var client = typeof(ClassicUO.Client).Assembly;
        var types = new[]
        {
            typeof(byte), typeof(char), typeof(uint), typeof(Tuple<ushort, string>),
            client.GetType("ClassicUO.Game.Scenes.LegacyItemRuns+Run", true),
            client.GetType("ClassicUO.Replay.ReplayGump", true),
            client.GetType("ClassicUO.Replay.ReplayOfflineHost+PendingCallback", true),
            client.GetType("ClassicUO.Replay.ReplaySideEffects+AuditEntry", true),
            client.GetType("ClassicUO.Replay.ReplaySideEffects+ReplayPosition", true)
        };
        foreach (var type in types)
        {
            Add(typeof(STArrayPool<>).MakeGenericType(type), pool, "t_current");
            if (type != typeof(byte))
                Add(typeof(PoolStats).GetNestedType("<>c__3`1", BindingFlags.NonPublic).MakeGenericType(type), function, "<>9__3_0");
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

    public static void Probe()
    {
        Assert.True(ClassicUO.FrameStats.On);
        Assert.True(PoolAudit.Enabled);
        using var fixture = new ReplayOfflineHostTests();
        var fingerprint = new StaticStateFingerprint(new[] { "cuo", "ClassicUO.Renderer", "ClassicUO.Assets", "ClassicUO.Utility", "Uo.Render", "Uo.Buffers" }
            .Select(System.Reflection.Assembly.Load).ToArray());
        // Resolve/initialize the inventory before Begin; there is deliberately no replay warm-up here.
        fingerprint.Capture();
        ClassicUO.Input.Mouse.CancelDoubleClick = false;
        var before = fingerprint.Capture();
        foreach (string assembly in new[] { "cuo", "ClassicUO.Renderer", "ClassicUO.Assets", "ClassicUO.Utility", "Uo.Render", "Uo.Buffers" })
            Assert.Contains(before.Keys, key => key.StartsWith(assembly + ":", StringComparison.Ordinal));
        var pending = typeof(ClassicUO.Replay.ReplayOfflineHost).GetNestedType("PendingCallback", BindingFlags.NonPublic);
        Assert.Contains("Uo.Buffers:" + typeof(STArrayPool<>).MakeGenericType(pending).FullName + ".t_current", before.Keys);
        Assert.Contains("cuo:ClassicUO.Game.GameObjects.Entity._hitsPercText", before.Keys); // private readonly array
        int rents = OutstandingRents();
        long outstandingBytes = LargeBufferPool.OutstandingBytes;
        var uses = Enumerable.Range(0, LargeBufferPool.UseCount).Select(i => LargeBufferPool.StatsOf((LargeUse)i)).ToArray();
        object[] auditKeys = null;
        // PoolAudit uses weak keys. A missing Return must not disappear in a GC during the corpus or
        // the subsequent reflection walk. No collection may occur until every new key is held strongly.
        Assert.True(GC.TryStartNoGCRegion(64L << 20, disallowFullBlockingGC: true), "Cannot secure the bounded CPU rent-audit interval");
        try
        {
            fixture.DriveStaticStateCorpus();
            auditKeys = AuditKeys();
        }
        finally { GC.EndNoGCRegion(); }
        Assert.Equal(rents, OutstandingRents(auditKeys));
        var after = fingerprint.Capture();
        string root = Environment.GetEnvironmentVariable("CUO_REPLAY_PROBE_OUTPUT");
        File.WriteAllLines(Path.Combine(root, "before.tsv"), before.Select(p => p.Key + "\t" + p.Value));
        File.WriteAllLines(Path.Combine(root, "after.tsv"), after.Select(p => p.Key + "\t" + p.Value));
        var changes = after.Where(p => !before.TryGetValue(p.Key, out string old) || old != p.Value).Select(p => p.Key).ToArray();
        File.WriteAllLines(Path.Combine(root, "changes.txt"), changes);
        File.WriteAllLines(Path.Combine(root, "allowlist.tsv"), Allowlist.Select(p => p.Key + "\t" + p.Value));
        Console.WriteLine($"Static inventory: {before.Count} fields; changed: {changes.Length}");
        foreach (string name in changes) Console.WriteLine(name + (Allowlist.TryGetValue(name, out string why) ? " ALLOWED: " + why : " UNEXPECTED"));
        Assert.DoesNotContain(changes, name => !Allowlist.ContainsKey(name));
        Assert.All(Allowlist, p => { Assert.True(before.ContainsKey(p.Key), "Stale allowlist entry: " + p.Key); Assert.False(string.IsNullOrWhiteSpace(p.Value)); });
        Assert.Equal(rents, OutstandingRents(auditKeys));
        GC.KeepAlive(auditKeys);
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
