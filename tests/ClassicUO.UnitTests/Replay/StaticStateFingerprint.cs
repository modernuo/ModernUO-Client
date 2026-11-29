#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;

namespace ClassicUO.UnitTests.Replay;

// Test only: never use this reflection walk on the game/frame path. No properties are evaluated.
internal sealed class StaticStateFingerprint
{
    private const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private readonly HashSet<Assembly> _assemblies;
    private readonly HashSet<Type> _types = new();
    private readonly HashSet<MethodBase> _methods = new();
    private readonly Queue<MethodBase> _pending = new();
    private static readonly Dictionary<ushort, OpCode> Opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => unchecked((ushort)o.Value));
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (FieldInfo Field, string Name)[]> Members = new();

    private static (FieldInfo Field, string Name)[] Fields(Type type) => Members.GetOrAdd(type, t =>
    {
        var fields = new List<(FieldInfo, string)>();
        for (var owner = t; owner != null; owner = owner.BaseType)
        foreach (var field in owner.GetFields(InstanceFields).OrderBy(f => f.Name, StringComparer.Ordinal))
            fields.Add((field, owner.FullName + "." + field.Name));
        return fields.ToArray();
    });

    internal StaticStateFingerprint(params Assembly[] assemblies)
    {
        _assemblies = assemblies.ToHashSet();
        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes()) AddType(type); // includes private nested types
            // TypeSpec and MethodSpec include closed generic owners hidden behind generic helpers.
            var module = assembly.ManifestModule;
            using var stream = File.OpenRead(assembly.Location);
            using var pe = new PEReader(stream);
            var metadata = pe.GetMetadataReader();
            for (int row = 1; row <= metadata.GetTableRowCount(TableIndex.TypeSpec); row++)
            {
                try { AddType(module.ResolveType(0x1B000000 | row)); }
                catch (ArgumentException) { } // open generic context; substituted by ScanBody below
            }
            for (int row = 1; row <= metadata.GetTableRowCount(TableIndex.MethodSpec); row++)
            {
                try { AddMethod(module.ResolveMethod(0x2B000000 | row)); }
                catch (ArgumentException) { } // open generic context; substituted by ScanBody below
            }
        }
        while (_pending.TryDequeue(out var method)) ScanBody(method);
    }

    private void AddType(Type type)
    {
        if (type == null) return;
        if (type.HasElementType) { AddType(type.GetElementType()); return; }
        // __Canon is CoreCLR's shared-code placeholder, not a constructed managed static owner.
        if (Canonical(type)) return;
        if (type.IsGenericType) foreach (var arg in type.GetGenericArguments()) AddType(arg);
        if (type.ContainsGenericParameters || !_assemblies.Contains(type.Assembly) || !_types.Add(type)) return;
        foreach (var field in type.GetFields(StaticFields | InstanceFields)) AddType(field.FieldType);
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)) AddMethod(method);
        foreach (var method in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)) AddMethod(method);
        if (type.TypeInitializer != null) AddMethod(type.TypeInitializer);
    }

    private static bool Canonical(Type type) => type.FullName == "System.__Canon" ||
        type.IsGenericType && type.GetGenericArguments().Any(Canonical);

    private void AddMethod(MethodBase method)
    {
        if (method == null) return;
        AddType(method.DeclaringType);
        if (method is MethodInfo info) AddType(info.ReturnType);
        foreach (var parameter in method.GetParameters()) AddType(parameter.ParameterType);
        if (method.IsGenericMethod) foreach (var arg in method.GetGenericArguments()) AddType(arg);
        if (!method.ContainsGenericParameters && _assemblies.Contains(method.Module.Assembly) && _methods.Add(method)) _pending.Enqueue(method);
    }

    private void ScanBody(MethodBase method)
    {
        var body = method.GetMethodBody();
        if (body == null) return;
        foreach (var local in body.LocalVariables) AddType(local.LocalType);
        byte[] il = body.GetILAsByteArray();
        Type[] typeArgs = method.DeclaringType?.GetGenericArguments(), methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (int at = 0; at < il.Length;)
        {
            ushort code = il[at++];
            if (code == 0xFE) code = (ushort)(0xFE00 | il[at++]);
            var opcode = Opcodes[code];
            switch (opcode.OperandType)
            {
                case OperandType.InlineType:
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineTok:
                    var member = method.Module.ResolveMember(BitConverter.ToInt32(il, at), typeArgs, methodArgs);
                    if (member is Type type) AddType(type);
                    else if (member is MethodBase called) AddMethod(called);
                    else if (member is FieldInfo field) { AddType(field.DeclaringType); AddType(field.FieldType); }
                    at += 4; break;
                case OperandType.InlineSwitch: at += 4 + 4 * BitConverter.ToInt32(il, at); break;
                case OperandType.InlineI8:
                case OperandType.InlineR: at += 8; break;
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.ShortInlineR: at += 4; break;
                case OperandType.InlineVar: at += 2; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: at++; break;
                case OperandType.InlineNone: break;
                default: throw new InvalidOperationException(opcode.ToString());
            }
        }
    }

    private readonly int _thread = Environment.CurrentManagedThreadId;

    internal SortedDictionary<string, string> Capture()
    {
        if (_thread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Static inventory must stay on its mutation thread");
        foreach (var type in RuntimeLoadedTypes.Capture()) AddType(type);
        while (_pending.TryDequeue(out var method)) ScanBody(method);
        var snapshot = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in _types.OrderBy(t => t.FullName, StringComparer.Ordinal).ToArray())
        foreach (var field in type.GetFields(StaticFields).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            // Literal constants have a value too; readonly references receive the same deep check as writable ones.
            string name = type.Assembly.GetName().Name + ":" + type.FullName + "." + field.Name;
            try { snapshot.Add(name, Of(field.GetValue(null), field.IsLiteral)); }
            catch (Exception ex) { throw new InvalidOperationException("Cannot fingerprint " + name, ex); }
        }
        return snapshot;
    }

    internal static unsafe string Of(object value, bool literal = false, int nodeBudget = 20_000_000)
    {
        ulong hash = 14695981039346656037;
        void Mix(string text)
        {
            foreach (char c in text) { hash ^= c; hash *= 1099511628211; }
            hash ^= 0xFF; hash *= 1099511628211;
        }
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(object Value, string Field)>();
        pending.Push((value, "root"));
        int nodes = 0;
        while (pending.TryPop(out var entry))
        {
            if (++nodes > nodeBudget)
                throw new InvalidOperationException($"Fingerprint node budget {nodeBudget} exceeded at {entry.Field}");
            Mix(entry.Field);
            object obj = entry.Value;
            if (obj == null) { Mix("null"); continue; }
            var type = obj.GetType();
            Mix(type.FullName);
            if (obj is Pointer) { Mix(((nuint)Pointer.Unbox(obj)).ToString("X16", CultureInfo.InvariantCulture)); continue; }
            if (obj is string s)
            {
                // Only literal metadata strings have no stable object storage.
                if (!literal) Mix(RuntimeHelpers.GetHashCode(s).ToString(CultureInfo.InvariantCulture));
                Mix(s); continue;
            }
            if (obj is float f) { Mix(BitConverter.SingleToUInt32Bits(f).ToString("X8", CultureInfo.InvariantCulture)); continue; }
            if (obj is double d) { Mix(BitConverter.DoubleToUInt64Bits(d).ToString("X16", CultureInfo.InvariantCulture)); continue; }
            if (type.IsPrimitive || type.IsEnum || obj is decimal || obj is IntPtr || obj is UIntPtr)
            { Mix(Convert.ToString(obj, CultureInfo.InvariantCulture)); continue; }
            if (!type.IsValueType)
                Mix(RuntimeHelpers.GetHashCode(obj).ToString(CultureInfo.InvariantCulture));
            if (!visited.Add(obj)) { Mix("visited"); continue; }
            // AsyncLocal stores its value in ExecutionContext rather than an instance field.
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(System.Threading.AsyncLocal<>))
                pending.Push((type.GetProperty("Value").GetValue(obj), "AsyncLocal.Value"));
            // Friflo stores default EntityScripts views in unused backing slots. They have no
            // elements, but their enumerator dereferences null; every backing field is still walked.
            IEnumerable elements = obj is Friflo.Engine.ECS.EntityScripts scripts && scripts.Equals(default(Friflo.Engine.ECS.EntityScripts))
                ? Array.Empty<object>() : obj as IEnumerable;
            if (elements != null)
            {
                int count = 0;
                foreach (object element in elements)
                {
                    if (nodes + pending.Count >= nodeBudget)
                        throw new InvalidOperationException($"Fingerprint node budget {nodeBudget} exceeded enumerating {type.FullName}");
                    pending.Push((element, "element:" + count++));
                }
                Mix("count=" + count);
            }
            foreach (var field in Fields(type))
                pending.Push((field.Field.GetValue(obj), field.Name));
        }
        return hash.ToString("X16", CultureInfo.InvariantCulture);
    }
}
#endif
