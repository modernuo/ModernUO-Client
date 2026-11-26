using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace ClassicUO.UnitTests.Renderer;

// Instrument the executed assembly, so identical-value stores and work hidden behind helpers count too.
internal static class LandWorkSpy
{
    internal static void Instrument(ModuleDefinition module, TypeDefinition owner)
    {
        var writes = new FieldDefinition("TestLandWrites", FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Int32);
        var calls = new FieldDefinition("TestLandPreparations", FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Int32);
        var reads = new FieldDefinition("TestLandReadsAfterSelection", FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Int32);
        var selected = new FieldDefinition("TestInContinuation", FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Boolean);
        owner.Fields.Add(writes);
        owner.Fields.Add(calls);
        owner.Fields.Add(reads);
        owner.Fields.Add(selected);
        foreach (var type in AllTypes(module.Types))
        foreach (var method in type.Methods.Where(m => m.HasBody))
        {
            method.Body.SimplifyMacros();
            var il = method.Body.GetILProcessor();
            foreach (var instruction in method.Body.Instructions.ToArray())
                if (instruction.OpCode == OpCodes.Stfld && instruction.Operand is FieldReference field &&
                    field.Name.Contains("land", System.StringComparison.OrdinalIgnoreCase))
                    Increment(il, instruction.Next, writes);
                else if (instruction.OpCode == OpCodes.Ldfld && instruction.Operand is FieldReference read &&
                         read.Name.Contains("land", System.StringComparison.OrdinalIgnoreCase))
                {
                    var next = instruction.Next;
                    il.InsertBefore(next, il.Create(OpCodes.Ldsfld, selected));
                    il.InsertBefore(next, il.Create(OpCodes.Brfalse, next));
                    Increment(il, next, reads);
                }
            if (method.Name is "PrepareLandFrame" or "PrepareLandClip" or "PrepareWindowLandFrame" or
                "PrepareLandDraw" or "UpdateLandClipRequest" or "ReleaseLandAnchors" or "ReleaseLandImages" or "LandPipelines")
                Increment(il, method.Body.Instructions[0], calls);
            if (type.Name == "Renderer" && method.Name is "RenderFrame" or "RenderPreparedFrame" ||
                type.Name == "GpuWorldRenderer" && method.Name is "SetLandFrame" or "BeginFrame" or "Render")
            {
                var first = method.Body.Instructions[0];
                bool continuation = method.Name is "RenderPreparedFrame" or "BeginFrame" or "Render";
                il.InsertBefore(first, il.Create(continuation ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
                il.InsertBefore(first, il.Create(OpCodes.Stsfld, selected));
            }
        }
    }

    private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
        => types.SelectMany(t => AllTypes(t.NestedTypes).Prepend(t));

    private static void Increment(ILProcessor il, Instruction before, FieldDefinition counter)
    {
        il.InsertBefore(before, il.Create(OpCodes.Ldsfld, counter));
        il.InsertBefore(before, il.Create(OpCodes.Ldc_I4_1));
        il.InsertBefore(before, il.Create(OpCodes.Add));
        il.InsertBefore(before, il.Create(OpCodes.Stsfld, counter));
    }
}
