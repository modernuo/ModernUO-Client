#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class WindowArtHoldFrameTests
{
    [Theory]
    [InlineData(false, false, false, 1, false, false, false, true)]
    [InlineData(false, false, false, 1, false, true, false, true)]
    [InlineData(true, true, false, 0, false, false, false, true)]
    [InlineData(true, true, false, 0, false, true, false, true)]
    [InlineData(false, false, false, 1, false, false, false, true, true)]
    [InlineData(false, false, false, 1, false, true, false, true, true)]
    [InlineData(true, true, false, 0, false, false, false, true, true)]
    [InlineData(true, true, false, 0, false, true, false, true, true)]
    [InlineData(false, false, false, 1, true, false, true, true)]
    [InlineData(false, false, false, 1, true, true, true, true)]
    [InlineData(true, true, false, 0, false, false, false)]
    [InlineData(false, true, false, 0, false, false, false)]
    [InlineData(true, false, false, 1, false, false, false)]
    [InlineData(false, false, false, 1, false, false, false)]
    [InlineData(true, false, true, 0, false, false, false)]
    [InlineData(true, true, false, 0, true, true, false)]
    [InlineData(false, true, false, 0, true, true, false)]
    [InlineData(true, false, false, 1, true, true, false)]
    [InlineData(false, false, false, 1, true, false, false)]
    [InlineData(true, false, true, 0, true, true, false)]
    [InlineData(true, false, false, 1, true, true, true)]
    [InlineData(true, false, false, 1, true, false, true)]
    public void UploadHoldDecisionPrecedesWindowAcquisitionAndPresentation(bool heldBefore, bool heldAfter, bool streamOnly,
        int completedFrames, bool land, bool selectedEntry, bool refuseDraw, bool repeat = false, bool disableAfterFirst = false)
    {
        // Exercise the production frame orchestration. Device/streaming boundaries use managed
        // stand-ins; acquisition + submit models SDL's automatic swapchain presentation contract.
        using var module = ModuleDefinition.ReadModule(typeof(Uo.Render.Renderer).Assembly.Location, new ReaderParameters { ReadSymbols = true });
        var renderer = module.Types.Single(t => t.Name == "Renderer");
        FieldDefinition Counter(string name, TypeReference type)
        {
            var field = new FieldDefinition(name, Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, type);
            renderer.Fields.Add(field); return field;
        }
        var acquisitions = Counter("TestAcquisitions", module.TypeSystem.Int32);
        var presentations = Counter("TestPresentations", module.TypeSystem.Int32);
        var draws = Counter("TestDraws", module.TypeSystem.Int32);
        var landPasses = Counter("TestLandPasses", module.TypeSystem.Int32);
        var preparations = Counter("TestLandDrawPreparations", module.TypeSystem.Int32);
        var uploads = Counter("TestUploads", module.TypeSystem.Int32);
        var after = Counter("TestHeldAfterUpload", module.TypeSystem.Boolean);
        void Increment(ILProcessor il, FieldDefinition field)
        {
            il.Emit(OpCodes.Ldsfld, field); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stsfld, field);
        }
        ILProcessor Reset(MethodDefinition method)
        {
            method.Body = new Mono.Cecil.Cil.MethodBody(method) { InitLocals = true };
            return method.Body.GetILProcessor();
        }
        void DefaultReturn(MethodDefinition method)
        {
            var il = Reset(method);
            if (method.ReturnType.FullName != "System.Void")
            {
                var local = new VariableDefinition(method.ReturnType); method.Body.Variables.Add(local);
                il.Emit(OpCodes.Ldloca, local); il.Emit(OpCodes.Initobj, method.ReturnType); il.Emit(OpCodes.Ldloc, local);
            }
            il.Emit(OpCodes.Ret);
        }
        foreach (var method in renderer.Methods.Where(m => m.Name is "CopyGrownInstances" or "EnsureDepth" or "PrepareUpload" or "Pipelines" or "LandPipelines" or "EnsureLandShaders")) DefaultReturn(method);
        var landDraw = renderer.Methods.Single(m => m.Name == "DrawLandPasses");
        var landIl = Reset(landDraw); Increment(landIl, landPasses); landIl.Emit(OpCodes.Ret);
        var resources = renderer.Methods.Single(m => m.Name == "EnsureLandDrawResources");
        var resourcesIl = Reset(resources); Increment(resourcesIl, preparations);
        if (refuseDraw)
        {
            resourcesIl.Emit(OpCodes.Ldstr, "land draw allocation refused");
            resourcesIl.Emit(OpCodes.Newobj, module.ImportReference(typeof(InvalidOperationException).GetConstructor(new[] { typeof(string) })!));
            resourcesIl.Emit(OpCodes.Throw);
        }
        else resourcesIl.Emit(OpCodes.Ret);
        var draw = renderer.Methods.Single(m => m.Name == "DrawObjects");
        var drawIl = Reset(draw); Increment(drawIl, draws); drawIl.Emit(OpCodes.Ret);
        var submit = renderer.Methods.Single(m => m.Name == "SubmitFrame");
        var submitIl = Reset(submit);
        // Each test invokes one frame; an acquired swapchain texture is presented on submission.
        submitIl.Emit(OpCodes.Ldsfld, acquisitions); submitIl.Emit(OpCodes.Stsfld, presentations);
        submitIl.Emit(OpCodes.Ldc_I4_1); submitIl.Emit(OpCodes.Ret);
        var pages = module.Types.Single(t => t.Name == "PageResidency");
        var upload = pages.Methods.Single(m => m.Name == "Upload");
        var uploadIl = Reset(upload); Increment(uploadIl, uploads);
        uploadIl.Emit(OpCodes.Ldarg_0); uploadIl.Emit(OpCodes.Ldsfld, after);
        uploadIl.Emit(OpCodes.Stfld, pages.Fields.Single(f => f.Name == "<ArtHeld>k__BackingField")); uploadIl.Emit(OpCodes.Ret);
        DefaultReturn(module.Types.Single(t => t.Name == "CopyRetirement").Methods.Single(m => m.Name == "Poll"));
        // Redirect SDL calls at the native boundary, retaining every branch in the frame methods.
        foreach (var method in renderer.Methods.Where(m => m.HasBody).ToArray())
            foreach (var instruction in method.Body.Instructions.ToArray())
                if (instruction.Operand is MethodReference native && native.Name.StartsWith("SDL_"))
                {
                    var stub = new MethodDefinition("Test" + native.Name + renderer.Methods.Count,
                        Mono.Cecil.MethodAttributes.Private | Mono.Cecil.MethodAttributes.Static, native.ReturnType);
                    foreach (var p in native.Parameters) stub.Parameters.Add(new ParameterDefinition(p.ParameterType));
                    renderer.Methods.Add(stub);
                    DefaultReturn(stub);
                    if (native.Name is "SDL_AcquireGPUCommandBuffer" or "SDL_BeginGPUCopyPass")
                    {
                        var il = Reset(stub); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Ret);
                    }
                    if (native.Name == "SDL_WaitAndAcquireGPUSwapchainTexture")
                    {
                        var il = Reset(stub); Increment(il, acquisitions);
                        il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldc_I4, 42); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Stind_I);
                        il.Emit(OpCodes.Ldarg_3); il.Emit(OpCodes.Ldc_I4, 32); il.Emit(OpCodes.Stind_I4);
                        il.Emit(OpCodes.Ldarg, stub.Parameters[4]); il.Emit(OpCodes.Ldc_I4, 32); il.Emit(OpCodes.Stind_I4);
                        var boolean = new MethodReference("op_Implicit", native.ReturnType, native.ReturnType) { HasThis = false };
                        boolean.Parameters.Add(new ParameterDefinition(module.TypeSystem.Boolean));
                        il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Call, boolean); il.Emit(OpCodes.Ret);
                    }
                    instruction.OpCode = OpCodes.Call; instruction.Operand = stub;
                }
        LandWorkSpy.Instrument(module, renderer);
        using var bytes = new MemoryStream();
        using var symbols = new MemoryStream();
        module.Write(bytes, new WriterParameters { WriteSymbols = true, SymbolStream = symbols, SymbolWriterProvider = new PortablePdbWriterProvider() }); bytes.Position = 0; symbols.Position = 0;
        var context = new AssemblyLoadContext("window-art-hold", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(bytes, symbols);
            var type = assembly.GetType("Uo.Render.Renderer")!;
            var instance = RuntimeHelpers.GetUninitializedObject(type);
            object New(string name) => RuntimeHelpers.GetUninitializedObject(assembly.GetType("Uo.Render." + name)!);
            void Set(object obj, string name, object? value) => obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(obj, value);
            foreach (var name in new[] { "_tableContent", "_dynamicContent", "_transContent", "_overrideContent" })
                Set(instance, name, Activator.CreateInstance(assembly.GetType("Uo.Render.UploadContentCache")!, new object[] { 0 }));
            Set(instance, "_transUpload", Array.CreateInstance(assembly.GetType("Uo.Render.ChunkDraw")!, 0));
            Set(instance, "_copies", New("CopyRetirement"));
            Set(instance, "_supportsLandSurface", true);
            Set(instance, "_landAnchorCapacity", 1u);
            Set(instance, "_depth", (IntPtr)1); // EnsureDepth is left out here
            Set(instance, "ColorFormat", Enum.Parse(type.GetField("ColorFormat")!.FieldType, "SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM"));
            var page = New("PageResidency"); Set(page, "<ArtHeld>k__BackingField", heldBefore);
            var slots = page.GetType().GetField("_slots", BindingFlags.Instance | BindingFlags.NonPublic)!;
            slots.SetValue(page, RuntimeHelpers.GetUninitializedObject(slots.FieldType));
            var frame = Activator.CreateInstance(type.GetNestedType("FrameInput")!)!;
            Set(frame, "Pages", page); Set(frame, "Chunks", New("ChunkStore"));
            Set(frame, "Table", Array.CreateInstance(assembly.GetType("Uo.Render.ChunkDraw")!, 0));
            Set(frame, "StreamOnly", streamOnly);
            Set(frame, "LandClip", land);
            type.GetField("TestHeldAfterUpload")!.SetValue(null, heldAfter);
            var render = type.GetMethods().Single(m => m.Name == "RenderFrame" && m.IsGenericMethod == selectedEntry);
            if (disableAfterFirst)
            {
                Set(frame, "LandClip", true);
                var enabled = selectedEntry ? render.MakeGenericMethod(assembly.GetType("Uo.Render.LandSubmission")!) : render;
                Assert.Equal(true, enabled.Invoke(instance, new[] { frame }));
                Set(frame, "LandClip", false);
                var disabled = selectedEntry ? render.MakeGenericMethod(assembly.GetType("Uo.Render.OrdinarySubmission")!) : render;
                Assert.Equal(true, disabled.Invoke(instance, new[] { frame }));
                foreach (var counter in type.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.Name.StartsWith("Test") && f.FieldType == typeof(int)))
                    counter.SetValue(null, 0);
            }
            if (selectedEntry) render = render.MakeGenericMethod(assembly.GetType(land ? "Uo.Render.LandSubmission" : "Uo.Render.OrdinarySubmission")!);
            int frames = repeat ? 1024 : 1;
            int firstWrites = 0;
            for (int i = 0; i < frames; i++)
            {
                Assert.Equal(true, render.Invoke(instance, new[] { frame }));
                if (i == 0) firstWrites = (int)type.GetField("TestLandWrites")!.GetValue(null)!;
            }
            Assert.Equal(frames, type.GetField("TestUploads")!.GetValue(null));
            Assert.Equal(completedFrames * frames, type.GetField("TestAcquisitions")!.GetValue(null));
            Assert.Equal(completedFrames * frames, type.GetField("TestDraws")!.GetValue(null));
            Assert.Equal(completedFrames * frames, type.GetField("TestPresentations")!.GetValue(null));
            Assert.Equal(land ? completedFrames * (refuseDraw ? 1 : frames) : 0, type.GetField("TestLandDrawPreparations")!.GetValue(null));
            Assert.Equal(land && !refuseDraw ? completedFrames * frames : 0, type.GetField("TestLandPasses")!.GetValue(null));
            if (!land)
            {
                Assert.Equal(0, type.GetField("TestLandWrites")!.GetValue(null));
                Assert.Equal(0, type.GetField("TestLandPreparations")!.GetValue(null));
                Assert.Equal(0, type.GetField("TestLandReadsAfterSelection")!.GetValue(null));
            }
            if (land && completedFrames != 0)
            {
                Assert.Equal(refuseDraw, type.GetProperty("LandClipFailureReason")!.GetValue(instance) != null);
                if (refuseDraw) Assert.Equal(firstWrites, type.GetField("TestLandWrites")!.GetValue(null));
            }
        }
        finally { context.Unload(); }
    }
}
