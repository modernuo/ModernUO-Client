#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Text.Json.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

// These predicates constrain transitions, rather than exempting a field from the gate.
internal sealed class AllowedStaticChange
{
    internal enum Kind
    {
        LazyInitOnly, MonotonicCounter, AllocatorEpoch, RentalHistory,
        AppendOnlyRegistry, ThreadPoolStorage, ResetBeforeUse, AppendOnlyJsonMetadata
    }

    internal readonly FieldInfo Field;
    internal readonly Kind Predicate;
    private readonly string _reason;
    private readonly MethodInfo _cachedTarget;

    internal AllowedStaticChange(Type owner, string name, Kind predicate, string reason)
    {
        Field = owner.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing allowed field: " + owner + "." + name);
        Predicate = predicate;
        _reason = reason;
    }

    internal AllowedStaticChange(FieldInfo field, MethodInfo cachedTarget, string reason)
        : this(field.DeclaringType, field.Name, Kind.LazyInitOnly, reason)
    {
        _cachedTarget = cachedTarget;
    }

    public override string ToString() => Predicate + ": " + _reason;

    private static object Get(object owner, string name) => owner.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(owner);

    private static long[] Counters(object value) => value is Array array
        ? array.Cast<object>().Select(Convert.ToInt64).ToArray() : new[] { Convert.ToInt64(value) };

    private static void Monotonic(long[] before, object after)
    {
        long[] values = Counters(after);
        Assert.Equal(before.Length, values.Length);
        for (int i = 0; i < before.Length; i++) Assert.True(values[i] >= before[i], "Counter decreased");
    }

    private static Dictionary<object, object> History(object value) => ((IEnumerable)value).Cast<object>()
        .ToDictionary(p => p.GetType().GetProperty("Key").GetValue(p),
            p => p.GetType().GetProperty("Value").GetValue(p), ReferenceEqualityComparer.Instance);

    // Return an immutable assertion closure: no saved mutable counter arrays or history values.
    internal Action Capture()
    {
        object before = Field.GetValue(null);
        switch (Predicate)
        {
            case Kind.AppendOnlyJsonMetadata:
            {
                var context = (JsonSerializerContext)before;
                var options = context.Options;
                options.MakeReadOnly();
                string configuration = PublicJsonSurface(options);
                var fields = context.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .Where(f => typeof(JsonTypeInfo).IsAssignableFrom(f.FieldType)).ToArray();
                Assert.NotEmpty(fields);
                var trusted = (JsonSerializerContext)Activator.CreateInstance(context.GetType(), new object[] { new JsonSerializerOptions(options) });
                var schemas = fields.Select(f =>
                {
                    var info = trusted.GetTypeInfo(f.FieldType.GetGenericArguments().Single());
                    info.MakeReadOnly();
                    return PublicJsonSurface(info, semantic: true);
                }).ToArray();
                var values = fields.Select(f => (Info: (JsonTypeInfo)f.GetValue(context), Schema: "")).ToArray();
                for (int i = 0; i < values.Length; i++)
                    if (values[i].Info != null) values[i] = (values[i].Info, JsonSchema(values[i].Info));
                return () =>
                {
                    Assert.Same(context, Field.GetValue(null));
                    Assert.Same(options, context.Options);
                    Assert.Equal(configuration, PublicJsonSurface(options));
                    for (int i = 0; i < fields.Length; i++)
                    {
                        var info = (JsonTypeInfo)fields[i].GetValue(context);
                        if (values[i].Info != null)
                        {
                            Assert.Same(values[i].Info, info);
                            Assert.Equal(values[i].Schema, JsonSchema(info));
                        }
                        if (info != null)
                        {
                            Assert.Equal(fields[i].FieldType.GetGenericArguments().Single(), info.Type);
                            Assert.Same(options, info.Options);
                            Assert.Same(context, info.OriginatingResolver);
                            JsonSchema(info);
                            string actualSchema = PublicJsonSurface(info, semantic: true);
                            var expectedLines = schemas[i].Split('\n');
                            var actualLines = actualSchema.Split('\n');
                            int mismatch = Enumerable.Range(0, Math.Min(expectedLines.Length, actualLines.Length))
                                .FirstOrDefault(i => expectedLines[i] != actualLines[i], -1);
                            Assert.True(schemas[i] == actualSchema, "Generated schema mismatch: " + fields[i].Name +
                                (mismatch < 0 ? " (line count)" : "\nExpected: " + expectedLines[mismatch] + "\nActual: " + actualLines[mismatch]));
                        }
                    }
                };
            }
            case Kind.LazyInitOnly:
            {
                // Validate an existing catalog before retaining its root by identity.
                // This is catalog validation, not a replay warm-up.
                ValidateInitialization(before);
                string hash = before is ResourceManager ? null : StaticStateFingerprint.Of(before);
                bool? ignoreCase = (before as ResourceManager)?.IgnoreCase;
                return () =>
                {
                    object after = Field.GetValue(null);
                    bool cold = before == null || before is int index && index == 0;
                    if (!cold)
                    {
                        if (!Field.FieldType.IsValueType) Assert.Same(before, after);
                        // The resourceMan root uses identity equality. ResourceManager may populate
                        // runtime culture/lookup caches; catalog contents are validated below instead.
                        if (after is ResourceManager manager) Assert.Equal(ignoreCase, manager.IgnoreCase);
                        else Assert.Equal(hash, StaticStateFingerprint.Of(after));
                    }
                    ValidateInitialization(after);
                };
            }
            case Kind.MonotonicCounter:
            case Kind.AllocatorEpoch:
            {
                long[] values = Counters(before);
                return () =>
                {
                    object after = Field.GetValue(null);
                    if (before is Array) Assert.Same(before, after);
                    Monotonic(values, after);
                    if (Predicate == Kind.AllocatorEpoch)
                        Assert.InRange(Convert.ToInt64(after), 0, GC.CollectionCount(2));
                };
            }
            case Kind.RentalHistory:
            {
                var entries = History(before).ToDictionary(p => p.Key,
                    p => (Status: p.Value, Generation: (long)Get(p.Value, "Generation"),
                        Rented: (bool)Get(p.Value, "Rented"), Stack: (string)Get(p.Value, "Stack")), ReferenceEqualityComparer.Instance);
                return () =>
                {
                    Assert.Same(before, Field.GetValue(null));
                    var after = History(before);
                    foreach (var p in entries)
                    {
                        Assert.True(after.TryGetValue(p.Key, out object status), "Audit history removed an existing key");
                        Assert.Same(p.Value.Status, status);
                        long generation = (long)Get(status, "Generation");
                        Assert.True(generation >= p.Value.Generation);
                        if (generation == p.Value.Generation)
                        {
                            Assert.Equal(p.Value.Rented, (bool)Get(status, "Rented"));
                            Assert.Equal(p.Value.Stack, (string)Get(status, "Stack"));
                        }
                        if (p.Value.Rented) Assert.Equal(p.Value.Generation, generation);
                    }
                    foreach (var p in after)
                        if (!entries.TryGetValue(p.Key, out var old) || !old.Rented)
                            Assert.False((bool)Get(p.Value, "Rented"), "New outstanding audit rental");
                };
            }
            case Kind.AppendOnlyRegistry:
            {
                var entries = ((IEnumerable)before).Cast<WeakReference<object>>()
                    .Where(w => w.TryGetTarget(out _)).Select(w => (Weak: w, Target: Target(w))).ToArray();
                return () =>
                {
                    Assert.Same(before, Field.GetValue(null));
                    var after = ((IEnumerable)before).Cast<WeakReference<object>>()
                        .Where(w => w.TryGetTarget(out _)).ToArray();
                    int at = 0;
                    foreach (var p in entries)
                    {
                        Assert.True(at < after.Length);
                        Assert.Same(p.Weak, after[at]);
                        Assert.Same(p.Target, Target(after[at++]));
                    }
                    foreach (var weak in after.Skip(at))
                    {
                        object target = Target(weak);
                        Assert.NotNull(target);
                        Assert.Equal(typeof(Uo.Buffers.STArrayPool<>), target.GetType().GetGenericTypeDefinition());
                        Assert.Equal(Environment.CurrentManagedThreadId, (int)Get(target, "OwnerThreadId"));
                    }
                };
            }
            case Kind.ThreadPoolStorage:
            {
                long[] counters = before == null ? new long[4] : PoolCounters(before);
                int epoch = before == null ? 0 : (int)Get(before, "_gen2Seen");
                object cache = before == null ? null : Get(before, "_cache");
                object buckets = before == null ? null : Get(before, "_buckets");
                return () =>
                {
                    object after = Field.GetValue(null);
                    if (before != null) Assert.Same(before, after);
                    if (after == null) return;
                    Assert.Equal(Field.FieldType, after.GetType());
                    Assert.Equal(Environment.CurrentManagedThreadId, (int)Get(after, "OwnerThreadId"));
                    Monotonic(counters, PoolCounters(after));
                    Assert.InRange((int)Get(after, "_gen2Seen"), epoch, Uo.Buffers.Gen2Epoch.Value);
                    if (before != null)
                    {
                        Assert.Same(cache, Get(after, "_cache"));
                        Assert.Same(buckets, Get(after, "_buckets"));
                    }
                    ValidatePoolStorage(after);
                };
            }
            case Kind.ResetBeforeUse:
                return () =>
                {
                    object after = Field.GetValue(null);
                    if (before != null) Assert.Same(before, after);
                    if (after != null) Assert.Equal(Field.FieldType, after.GetType());
                    if (after is System.IO.Compression.ZLibDecoder decoder) decoder.Reset();
                };
            default: throw new InvalidOperationException(Predicate.ToString());
        }
    }

    private static object Target(WeakReference<object> weak) => weak.TryGetTarget(out var target) ? target : null;

    private static long[] PoolCounters(object pool) => new[] { "Rents", "Misses", "AllocatedBytes", "Trims" }
        .Select(n => (long)Get(pool, n)).ToArray();

    private static void ValidatePoolStorage(object pool)
    {
        var cache = (Array)Get(pool, "_cache");
        var buckets = (Array)Get(pool, "_buckets");
        Assert.Equal(27, cache.Length);
        Assert.Equal(cache.Length, buckets.Length);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var history = History(typeof(Uo.Buffers.PoolAudit).GetField("_rents", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
        void Buffer(object value, int bucket)
        {
            if (value == null) return;
            var array = Assert.IsAssignableFrom<Array>(value);
            Assert.Equal(16L << bucket, array.LongLength);
            Assert.True(seen.Add(array), "Duplicate free buffer identity");
            Assert.True(history.TryGetValue(array, out object status), "Untracked buffer in free storage");
            Assert.False((bool)Get(status, "Rented"), "Outstanding rental in free storage");
        }
        for (int i = 0; i < cache.Length; i++)
        {
            Buffer(Get(cache.GetValue(i), "Array"), i);
            Assert.True((long)Get(cache.GetValue(i), "Ticks") >= 0);
            object bucket = buckets.GetValue(i);
            if (bucket == null) continue;
            var arrays = (Array)Get(bucket, "_arrays");
            int count = (int)Get(bucket, "_count");
            Assert.Equal(32, arrays.Length);
            Assert.InRange(count, 0, arrays.Length);
            Assert.True((long)Get(bucket, "_ticks") >= 0);
            for (int j = 0; j < arrays.Length; j++)
            {
                if (j < count) Assert.NotNull(arrays.GetValue(j));
                else Assert.Null(arrays.GetValue(j));
                Buffer(arrays.GetValue(j), i);
            }
        }
    }

    private static string JsonSchema(JsonTypeInfo info)
    {
        // Public schema becomes immutable; serializer-private configuration/lookup caches may still initialize.
        info.MakeReadOnly();
        return PublicJsonSurface(info);
    }

    private static string PublicJsonSurface(object value, bool semantic = false)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        int nodes = 0;
        string Describe(object item)
        {
            if (++nodes > 100_000) throw new InvalidOperationException("JSON schema budget exceeded");
            if (item == null) return "null";
            if (item is JsonPropertyInfo || item is JsonParameterInfo) return Surface(item);
            if (item is Type type) return type.AssemblyQualifiedName;
            if (semantic)
            {
                if (item is string text) return "string:" + text.Length + ":" + text;
                if (item is JsonSerializerContext || item is JsonSerializerOptions || item is JsonTypeInfo)
                    return item.GetType().FullName;
                if (item is MemberInfo member) return member.Module.ModuleVersionId + ":" + member.MetadataToken;
                if (item is ParameterInfo parameterInfo)
                    return item.GetType().FullName + ":" + Describe(parameterInfo.Member) + ":" + parameterInfo.Position;
                if (item is Delegate function)
                {
                    if (!visited.Add(item)) return "visited delegate";
                    return string.Join(";", function.GetInvocationList().Select(d => Describe(d.Method) + " target=" + Target(d.Target)));
                }
                if (item is JsonConverter converter) return converter.GetType().FullName;
            }
            if (item is IEnumerable sequence && item is not string)
                return "[" + string.Join(";", sequence.Cast<object>().Select(Describe)) + "]";
            if (item is string || item.GetType().IsValueType) return StaticStateFingerprint.Of(item);
            // Resolvers, converters, options, policies and delegates retain identity. Their runtime lookup
            // caches are not schema. The generated default options cannot accept new converters once frozen.
            return item.GetType().FullName + "@" + RuntimeHelpers.GetHashCode(item);
        }
        string Target(object target)
        {
            if (target == null || target is JsonSerializerContext) return Describe(target);
            if (!visited.Add(target)) return "visited target";
            // Follow adapter/closure payloads too: matching a wrapper method alone would permit
            // a captured session object or a different nested callback behind that same wrapper.
            return target.GetType().FullName + "{" + string.Join(";", target.GetType()
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Name + "=" + Describe(f.GetValue(target)))) + "}";
        }
        string Surface(object schema)
        {
            if (!visited.Add(schema)) return "visited schema:" + schema.GetType().FullName;
            return string.Join("\n", schema.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                .OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name + "=" + Describe(p.GetValue(schema))));
        }
        return Surface(value);
    }

    private void ValidateInitialization(object after)
    {
        if (after == null) return;
        if (after is int index)
        {
            if (index == 0) return;
            Type component = Field.DeclaringType.GetGenericArguments().Single();
            var schema = EntityStore.GetEntitySchema();
            object type = schema.GetType().GetMethods().Single(m => m.Name == "GetComponentType" && m.IsGenericMethod && m.GetParameters().Length == 0)
                .MakeGenericMethod(component).Invoke(schema, null);
            int expected = (int)Get(type, "StructIndex") + 1;
            Assert.Equal(expected, index); // all 14 admitted components use plain heaps
        }
        else if (after is ResourceManager manager)
        {
            Assert.Equal(typeof(ResourceManager), after.GetType());
            Assert.Equal(Field.DeclaringType.FullName, manager.BaseName);
            Assert.False(manager.IgnoreCase);
            Assert.Same(Field.DeclaringType.Assembly, typeof(ResourceManager).GetField("MainAssembly", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager));
            var sets = (IDictionary)typeof(ResourceManager).GetField("_resourceSets", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager);
            var cultures = sets.Keys.Cast<string>().Concat(new[] { "", System.Globalization.CultureInfo.CurrentUICulture.Name,
                ((System.Globalization.CultureInfo)Field.DeclaringType.GetProperty("Culture").GetValue(null))?.Name ?? "" }).Distinct().ToArray();
            var catalog = new ResourceManager(manager.BaseName, Field.DeclaringType.Assembly);
            try
            {
                foreach (string name in cultures)
                {
                    var culture = System.Globalization.CultureInfo.GetCultureInfo(name);
                    var expected = catalog.GetResourceSet(culture, true, true);
                    var actual = manager.GetResourceSet(culture, true, true);
                    var entries = expected.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => e.Value);
                    Assert.Equal(entries.Count, actual.Cast<DictionaryEntry>().Count());
                    foreach (DictionaryEntry entry in actual)
                    {
                        Assert.True(entries.TryGetValue((string)entry.Key, out object value));
                        Assert.Equal(value, entry.Value);
                        if (value is string text) Assert.Equal(text, manager.GetString((string)entry.Key, culture));
                    }
                }
            }
            finally { catalog.ReleaseAllResources(); }
        }
        else if (after is Delegate function)
        {
            Assert.Single(function.GetInvocationList());
            Assert.Equal(Field.FieldType, function.GetType());
            Assert.Single(function.GetInvocationList());
            Assert.NotNull(_cachedTarget);
            Assert.Equal(_cachedTarget, function.Method);
            Assert.Equal(Field.DeclaringType.Assembly, function.Method.DeclaringType.Assembly);
            if (function.Target != null)
            {
                Assert.Empty(function.Target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
                Assert.Same(Field.DeclaringType.GetField("<>9", BindingFlags.Static | BindingFlags.Public).GetValue(null), function.Target);
            }
        }
        else
        {
            Assert.Equal(Field.DeclaringType, after.GetType());
            Assert.IsAssignableFrom<JsonSerializerContext>(after);
        }
    }
}
#endif
