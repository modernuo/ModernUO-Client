#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using ClassicUO.Renderer;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.UnitTests.Graphics;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class LandDrawCorruptionTests
{
    [Theory]
    [InlineData("batch", "DrawLandQuad", "DrawIndexedPrimitives", 6)]
    [InlineData("gpu", "DrawFramePrimitives", "SDL_DrawGPUPrimitives", 4)]
    public void NativeDrawAndLiveObservationUseTheSameArgumentLoads(string project, string owner, string nativeName, int arguments)
    {
        using var module = ModuleDefinition.ReadModule(project == "batch" ? typeof(UltimaBatcher2D).Assembly.Location : typeof(Uo.Render.Renderer).Assembly.Location);
        var method = module.Types.Single(t => t.Name == (project == "batch" ? "UltimaBatcher2D" : "Renderer")).Methods.Single(m => m.Name == owner);
        var native = Assert.Single(method.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == nativeName));
        var observation = Assert.Single(method.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "Draw"));
        string[] Loads(Instruction call)
        {
            var loads = new string[arguments];
            for (int i = arguments - 1; i >= 0; i--)
            {
                call = call.Previous;
                Assert.Contains(call.OpCode.Code, new[] { Code.Ldarg_0, Code.Ldarg_1, Code.Ldarg_2, Code.Ldarg_3, Code.Ldarg_S, Code.Ldarg });
                loads[i] = call.ToString().Split(':', 2)[1];
            }
            return loads;
        }
        Assert.Equal(Loads(observation), Loads(native));
        // The native call itself is essential even when its preceding observation remains.
        native.OpCode = OpCodes.Nop; native.Operand = null;
        Assert.DoesNotContain(method.Body.Instructions, i => i.Operand is MethodReference m && m.Name == nativeName);
    }

    [Fact]
    public void ProductionBackendRefusalIsCheckedBeforeTheNativeTargetConstructor()
    {
        using var module = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
        var method = module.Types.Single(t => t.Name == "GameScene").Methods.Single(m => m.Name == "PrepareLandClip");
        var instructions = method.Body.Instructions;
        var resolver = Assert.Single(instructions.Where(i => i.Operand is MethodReference m && m.Name == "LegacyBackendReason"));
        var constructor = Assert.Single(instructions.Where(i => i.OpCode == OpCodes.Newobj && i.Operand is MethodReference m && m.DeclaringType.Name == "RenderTarget2D"));
        Assert.True(resolver.Offset < constructor.Offset);
        int Local(Instruction i) => i.OpCode.Code switch
        {
            Code.Ldloc_0 or Code.Stloc_0 => 0, Code.Ldloc_1 or Code.Stloc_1 => 1,
            Code.Ldloc_2 or Code.Stloc_2 => 2, Code.Ldloc_3 or Code.Stloc_3 => 3,
            Code.Ldloc or Code.Stloc or Code.Ldloc_S or Code.Stloc_S => ((VariableDefinition)i.Operand).Index,
            _ => -1
        };
        int refusalReason = Local(resolver.Next);
        Assert.True(refusalReason >= 0);
        Assert.Contains(instructions, i => i.Offset > resolver.Offset && i.Offset < constructor.Offset &&
            i.OpCode.FlowControl == FlowControl.Cond_Branch && Local(i.Previous) == refusalReason &&
            i.Operand is Instruction target && target.Offset > constructor.Offset);
    }

    [Theory]
    [InlineData("range-offset")]
    [InlineData("draw-base")]
    public void LiveCheckerRejectsExecutedWrongQuadOffsets(string corruption)
    {
        var control = Execute(null);
        Assert.Equal(2, control.Draws);
        Assert.Equal(72, control.LastBaseVertex);
        Assert.Equal(0, control.Mismatches);
        var corrupt = Execute(corruption);
        Assert.Equal(2, corrupt.Draws);
        Assert.NotEqual(control.LastBaseVertex, corrupt.LastBaseVertex);
        Assert.True(corrupt.Mismatches > 0, $"executed {corruption} escaped the live checker");
    }

    [Fact]
    public void DeletedNativeDrawWithIntactObservationFailsTheExecutionGate()
    {
        void Validate((int Draws, int LastBaseVertex, long Mismatches) result)
        {
            Assert.Equal(2, result.Draws);
            Assert.Equal(0, result.Mismatches);
        }
        Validate(Execute(null));
        var corrupt = Execute("missing-native");
        Assert.Equal(0, corrupt.Mismatches); // Observation alone cannot prove native issuance.
        Assert.NotNull(Record.Exception(() => Validate(corrupt)));
    }

    private static (int Draws, int LastBaseVertex, long Mismatches) Execute(string corruption)
    {
        // Execute the real range walk, InternalDrawLand and live reference in a private assembly.
        // Only device access is replaced: no graphics device or client is created by this test.
        using var module = ModuleDefinition.ReadModule(typeof(UltimaBatcher2D).Assembly.Location);
        var batch = module.Types.Single(t => t.Name == nameof(UltimaBatcher2D));
        var checker = batch.NestedTypes.Single(t => t.Name == "LandBatchCheck");
        var queue = batch.NestedTypes.Single(t => t.Name == "LandQueueCheck");
        var range = batch.Methods.Single(m => m.Name == "DrawRangeLand");
        var draw = batch.Methods.Single(m => m.Name == "InternalDrawLand");
        var nativeCount = new FieldDefinition("TestNativeDraws", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, module.TypeSystem.Int32);
        var nativeBase = new FieldDefinition("TestNativeBase", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, module.TypeSystem.Int32);
        batch.Fields.Add(nativeCount); batch.Fields.Add(nativeBase);

        void Return(MethodDefinition method, int? value = null)
        {
            method.Body = new Mono.Cecil.Cil.MethodBody(method);
            var il = method.Body.GetILProcessor();
            if (value.HasValue) il.Emit(OpCodes.Ldc_I4, value.Value);
            il.Emit(OpCodes.Ret);
        }
        Return(batch.Methods.Single(m => m.Name == "ApplyStates"));
        Return(batch.Methods.Single(m => m.Name == "UsePage"));
        Return(batch.Methods.Single(m => m.Name == "UpdateVertexBuffer"), 17);
        Return(checker.Methods.Single(m => m.Name == "Bound"));
        foreach (var method in queue.Methods.Where(m => m.Name is "Upload" or "Bound")) Return(method);
        // Force the live checker on in this isolated copy, without changing process environment
        // or the readonly flag used by any concurrent tests in the normal assembly.
        var init = checker.Methods.Single(m => m.IsConstructor && m.IsStatic);
        var onStore = init.Body.Instructions.Single(i => i.OpCode == OpCodes.Stsfld && ((FieldReference)i.Operand).Name == "On");
        var initIl = init.Body.GetILProcessor();
        var onField = (FieldReference)onStore.Operand;
        // Branches can target the store itself; keep that target and consume its old value.
        onStore.OpCode = OpCodes.Pop; onStore.Operand = null;
        var enabled = Instruction.Create(OpCodes.Ldc_I4_1);
        initIl.InsertAfter(onStore, enabled);
        initIl.InsertAfter(enabled, Instruction.Create(OpCodes.Stsfld, onField));

        if (corruption == "range-offset")
        {
            int changed = 0;
            foreach (var call in range.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "InternalDrawLand"))
            {
                // baseOff + offset -> baseOff: pop the offset instead of adding it.
                var add = call.Previous;
                while (add.OpCode != OpCodes.Add) add = add.Previous;
                add.OpCode = OpCodes.Pop;
                changed++;
            }
            Assert.Equal(2, changed);
        }
        if (corruption == "draw-base")
        {
            int changed = 0;
            var il = draw.Body.GetILProcessor();
            foreach (var load in draw.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldarg_2).ToArray())
            {
                var one = Instruction.Create(OpCodes.Ldc_I4_1);
                il.InsertAfter(load, one);
                il.InsertAfter(one, Instruction.Create(OpCodes.Add));
                changed++;
            }
            Assert.True(changed > 0);
        }

        // Substitute device calls with signature-identical managed stubs. The native draw stub
        // records the arguments that would reach FNA, independently of checker observations.
        int stubId = 0;
        foreach (var owner in batch.Methods.Where(m => m.Name is "InternalDrawLand" or "DrawLandQuad").ToArray())
        foreach (var call in owner.Body.Instructions.ToArray())
        {
            if (call.Operand is not MethodReference target || target.DeclaringType.Namespace != "Microsoft.Xna.Framework.Graphics") continue;
            if (target.Name is not ("get_Textures" or "set_Item" or "DrawIndexedPrimitives")) continue;
            if (corruption == "missing-native" && target.Name == "DrawIndexedPrimitives")
            {
                // Delete the native call while leaving its observation and argument evaluation intact.
                var deletionIl = owner.Body.GetILProcessor();
                int stack = target.Parameters.Count + (target.HasThis ? 1 : 0);
                for (int i = 1; i < stack; i++) deletionIl.InsertBefore(call, Instruction.Create(OpCodes.Pop));
                call.OpCode = OpCodes.Pop; call.Operand = null;
                continue;
            }
            var stub = new MethodDefinition("TestDeviceStub" + stubId++, Mono.Cecil.MethodAttributes.Private | Mono.Cecil.MethodAttributes.Static, target.ReturnType);
            if (target.HasThis) stub.Parameters.Add(new ParameterDefinition(target.DeclaringType));
            foreach (var parameter in target.Parameters) stub.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
            batch.Methods.Add(stub);
            var il = stub.Body.GetILProcessor();
            if (target.Name == "DrawIndexedPrimitives")
            {
                il.Emit(OpCodes.Ldsfld, nativeCount); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stsfld, nativeCount);
                il.Emit(OpCodes.Ldarg, stub.Parameters[2]); il.Emit(OpCodes.Stsfld, nativeBase);
            }
            else if (target.ReturnType.MetadataType != MetadataType.Void) il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret);
            call.OpCode = OpCodes.Call; call.Operand = stub;
        }

        using var bytes = new MemoryStream(); module.Write(bytes); bytes.Position = 0;
        var context = new AssemblyLoadContext("land-corruption", isCollectible: true);
        context.Resolving += (_, name) => AssemblyLoadContext.Default.LoadFromAssemblyName(name);
        try
        {
            var assembly = context.LoadFromStream(bytes);
            var type = assembly.GetType(batch.FullName)!;
            var check = type.GetNestedType("LandBatchCheck", BindingFlags.NonPublic)!;
            var batcher = RuntimeHelpers.GetUninitializedObject(type);
            // The fake native layer accepts a null device, but the batcher property must exist.
            using var gfx = new FnaGfxDevice(new FakeFnaDevice(), false); // the draw asks for FNA's texture (phase 1 bridge)
            GfxTexture a = gfx.CreateTexture(64, 64, GfxFormat.Rgba8);
            GfxTexture b = gfx.CreateTexture(64, 64, GfxFormat.Rgba8);
            var vertex = type.GetNestedType("PositionNormalTextureColor4")!;
            type.GetMethod("DrawRangeLand", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(batcher,
                new object[] { Array.CreateInstance(vertex, 4), new[] { a, a, a, b }, 2, 2 });
            Assert.True((bool)check.GetField("On", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!);
            object reference = check.GetField("Reference", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            Assert.NotNull(reference);
            Assert.Equal(2, reference.GetType().GetField("_next", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reference));
            return ((int)type.GetField(nativeCount.Name)!.GetValue(null)!, (int)type.GetField(nativeBase.Name)!.GetValue(null)!,
                (long)check.GetField("_mismatches", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!);
        }
        finally { context.Unload(); }
    }
}
#endif
