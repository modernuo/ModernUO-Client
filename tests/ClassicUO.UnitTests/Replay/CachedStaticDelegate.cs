#if CUO_DEVTOOLS
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ClassicUO.UnitTests.Replay;

// Resolve only the reviewed stores in one named source method, without initializing its delegates.
// Keep an exact count: adding another cache to that method requires a new classification review.
internal static class CachedStaticDelegate
{
    internal static (FieldInfo Field, MethodInfo Target)[] Find(Type owner, string method, int expectedCount, params Type[] arguments)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        MethodBase source = method == ".ctor" ? owner.GetConstructors(flags & ~BindingFlags.Static).Single() : owner.GetMethods(flags).Single(m => m.Name == method);
        if (arguments.Length != 0) source = ((MethodInfo)source).MakeGenericMethod(arguments);
        return Find(source, expectedCount);
    }

    internal static (FieldInfo Field, MethodInfo Target)[] Find(MethodBase source, int expectedCount)
    {
        var owner = source.DeclaringType;
        Type[] arguments = source.IsGenericMethod ? source.GetGenericArguments() : Type.EmptyTypes;
        using var module = ModuleDefinition.ReadModule(owner.Assembly.Location);
        var definition = (MethodDefinition)module.LookupToken(source.MetadataToken);
        var stores = definition.Body.Instructions.Where(i => i.OpCode == OpCodes.Stsfld &&
            i.Previous?.OpCode == OpCodes.Dup && i.Previous.Previous?.OpCode == OpCodes.Newobj &&
            i.Previous.Previous.Previous?.OpCode == OpCodes.Ldftn).ToArray();
        if (stores.Length != expectedCount)
            throw new InvalidOperationException($"Review cached delegate fields in {owner.FullName}.{source.Name}: expected {expectedCount}, found {stores.Length}");
        return stores.Select(store =>
        {
            var field = source.Module.ResolveField(((FieldReference)store.Operand).MetadataToken.ToInt32(), owner.GetGenericArguments(), arguments);
            var target = (MethodInfo)source.Module.ResolveMethod(((MethodReference)store.Previous.Previous.Previous.Operand).MetadataToken.ToInt32(), owner.GetGenericArguments(), arguments);
            if (!typeof(Delegate).IsAssignableFrom(field.FieldType) || !field.DeclaringType.IsDefined(typeof(CompilerGeneratedAttribute), false))
                throw new InvalidOperationException("Not a compiler delegate cache: " + field);
            return (field, target);
        }).ToArray();
    }
}
#endif
