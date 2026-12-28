#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(ClassicUO.UnitTests.Game.Scenes.DepthModelSwitchCollection))]
public class GpuLandRefusalFrameTests
{
    private static ClassicUO.Graphics.GfxTarget Target() =>
        new ClassicUO.Graphics.Fna.FnaGfxDevice(new Graphics.FakeFnaDevice(), false).CreateTarget(4, 4, ClassicUO.Graphics.GfxFormat.Rgba8, ClassicUO.Graphics.GfxDepthBuffer.DepthStencil, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisabledSceneBoundariesSkipPreparationIncludingAfterReturningFromLegacy(bool priorGpuFrame)
    {
        using var gpu = ModuleDefinition.ReadModule(typeof(Uo.Render.Renderer).Assembly.Location);
        LandWorkSpy.Instrument(gpu, gpu.Types.Single(t => t.Name == "WorldRenderer"));
        using var context = new FrameTestContext(gpu, client =>
        {
            var scene = client.Types.Single(t => t.Name == "GameScene");
            foreach (var method in scene.Methods.Where(m => m.HasGenericParameters && m.Name is "DrawWorld" or "DrawWorldGpu"))
            {
                method.Body = new Mono.Cecil.Cil.MethodBody(method);
                method.Body.GetILProcessor().Emit(OpCodes.Ret);
            }
            LandWorkSpy.Instrument(client, scene);
        });
        var sceneType = context.Client.GetType(typeof(GameScene).FullName!)!;
        var hostType = context.Client.GetType(typeof(GpuWorldRenderer).FullName!)!;
        var worldType = context.Gpu.GetType("Uo.Render.WorldRenderer")!;
        var rendererType = context.Gpu.GetType("Uo.Render.Renderer")!;
        var instance = RuntimeHelpers.GetUninitializedObject(sceneType);
        var host = Activator.CreateInstance(hostType, BindingFlags.NonPublic | BindingFlags.Instance, null, new object?[] { new ClassicUO.Graphics.Fna.FnaHost(new ClassicUO.UnitTests.Graphics.FakeFnaHostDevice(), false, false), null }, null)!;
        var world = RuntimeHelpers.GetUninitializedObject(worldType);
        Set(host, "_world", world);
        Set(world, "Renderer", RuntimeHelpers.GetUninitializedObject(rendererType));
        // The real frame boundary now resolves tie metadata through the world's chunk store.
        var pack = RuntimeHelpers.GetUninitializedObject(context.Gpu.GetType("Uo.Render.PackSet")!);
        Set(world, "Chunks", Activator.CreateInstance(context.Gpu.GetType("Uo.Render.ChunkStore")!, new object?[] { pack, null, 256 }));
        Set(world, "LandClip", priorGpuFrame);
        Set(host, "<LandFrameConfigured>k__BackingField", priorGpuFrame);
        context.Client.GetType("ClassicUO.Game.Scenes.LandSurfaceClip")!.GetField("OverrideForTests", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, false);
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var legacy = sceneType.GetMethods(flags).Single(m => m.Name == "DrawWorld" && !m.IsGenericMethod);
        var native = sceneType.GetMethods(flags).Single(m => m.Name == "DrawWorldGpu" && !m.IsGenericMethod);
        var batcher = RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        var targets = Activator.CreateInstance(native.GetParameters()[2].ParameterType)!;
        Set(targets, "_worldRenderTarget", Target());
        var args = new[] { batcher, Microsoft.Xna.Framework.Matrix.Identity, targets, host, false };
        native.Invoke(instance, args); // A returning GPU world may need one transition even if the scene is already off.
        Assert.Equal(false, Get(world, "LandClip"));
        Assert.Equal(false, Get(host, "<LandFrameConfigured>k__BackingField"));
        foreach (var type in new[] { sceneType, worldType })
        foreach (string counter in new[] { "TestLandWrites", "TestLandPreparations" }) type.GetField(counter)!.SetValue(null, 0);
        var legacyArgs = args.Take(3).ToArray();
        for (int i = 0; i < 1024; i++)
        {
            native.Invoke(instance, args);
            legacy.Invoke(instance, legacyArgs);
        }
        foreach (var type in new[] { sceneType, worldType })
        {
            Assert.Equal(0, type.GetField("TestLandWrites")!.GetValue(null));
            Assert.Equal(0, type.GetField("TestLandPreparations")!.GetValue(null));
            Assert.Equal(0, type.GetField("TestLandReadsAfterSelection")!.GetValue(null));
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public void OrdinaryHostFramesDoNoLandWorkAfterTransition(bool previouslyActive, bool refused, bool streaming)
    {
        using var gpu = ModuleDefinition.ReadModule(typeof(Uo.Render.Renderer).Assembly.Location);
        var worldDefinition = gpu.Types.Single(t => t.Name == "WorldRenderer");
        foreach (var method in worldDefinition.Methods.Where(m => m.Name is "Prepare" or "get_GrowthEvents" ||
                     m.HasGenericParameters && m.Name is "Render" or "Stream"))
        {
            method.Body = new Mono.Cecil.Cil.MethodBody(method);
            var il = method.Body.GetILProcessor();
            if (method.ReturnType.FullName != "System.Void") il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
        }
        LandWorkSpy.Instrument(gpu, worldDefinition);
        using var context = new FrameTestContext(gpu, client =>
        {
            var hostDefinition = client.Types.Single(t => t.Name == "GpuWorldRenderer");
            var interop = new MethodDefinition("TestTexture", Mono.Cecil.MethodAttributes.Private | Mono.Cecil.MethodAttributes.Static, client.TypeSystem.IntPtr);
            interop.Parameters.Add(new ParameterDefinition(client.ImportReference(typeof(ClassicUO.Graphics.GfxHost))));
            interop.Parameters.Add(new ParameterDefinition(client.ImportReference(typeof(ClassicUO.Graphics.GfxTexture))));
            hostDefinition.Methods.Add(interop);
            var il = interop.Body.GetILProcessor();
            il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Ret);
            foreach (var instruction in hostDefinition.Methods.Single(m => m.Name == "Render").Body.Instructions)
                if (instruction.Operand is MethodReference method && method.Name == "SdlGpuTextureOf") (instruction.OpCode, instruction.Operand) = (OpCodes.Call, interop);
            LandWorkSpy.Instrument(client, hostDefinition);
        });
        var hostType = context.Client.GetType(typeof(GpuWorldRenderer).FullName!)!;
        var worldType = context.Gpu.GetType("Uo.Render.WorldRenderer")!;
        var rendererType = context.Gpu.GetType("Uo.Render.Renderer")!;
        var host = Activator.CreateInstance(hostType, BindingFlags.NonPublic | BindingFlags.Instance, null, new object?[] { new ClassicUO.Graphics.Fna.FnaHost(new ClassicUO.UnitTests.Graphics.FakeFnaHostDevice(), false, false), null }, null)!;
        var world = RuntimeHelpers.GetUninitializedObject(worldType);
        Set(host, "_world", world);
        Set(world, "Renderer", RuntimeHelpers.GetUninitializedObject(rendererType));
        Set(world, "_dynamic", Array.CreateInstance(context.Gpu.GetType("Uo.Render.SpriteInstance")!, 0));
        if (previouslyActive)
        {
            Set(world, "LandClip", true);
            Set(world, "LandSurfaceTarget", (IntPtr)42);
        }
        if (refused) Set(host, "LandClipHostReason", "persistent refusal");
        var render = hostType.GetMethod("Render")!.MakeGenericMethod(context.Gpu.GetType("Uo.Render.OrdinarySubmission")!);
        var target = Target();
        var arguments = new[] { (object)target, Activator.CreateInstance(context.Gpu.GetType("Uo.Render.WorldCamera")!)!, refused, streaming };
        var boundary = hostType.GetMethod("SetLandFrame", BindingFlags.NonPublic | BindingFlags.Instance)!;
        if (previouslyActive || refused) boundary.Invoke(host, new object?[] { refused, null, refused ? "persistent refusal" : null });
        render.Invoke(host, arguments); // One disable/refusal transition may clean up and change the payload.
        Assert.Equal(refused, Get(world, "LandClip"));
        Assert.Equal(IntPtr.Zero, Get(world, "LandSurfaceTarget"));
        Assert.Equal(refused ? "persistent refusal" : null, Get(world, "LandClipHostReason"));
        foreach (var type in new[] { hostType, worldType })
        foreach (string counter in new[] { "TestLandWrites", "TestLandPreparations" })
            type.GetField(counter)!.SetValue(null, 0);
        for (int i = 0; i < 1024; i++)
        {
            if (refused) boundary.Invoke(host, new object?[] { true, null, "persistent refusal" });
            render.Invoke(host, arguments);
        }
        foreach (var type in new[] { hostType, worldType })
        {
            Assert.Equal(0, type.GetField("TestLandWrites")!.GetValue(null));
            Assert.Equal(0, type.GetField("TestLandPreparations")!.GetValue(null));
            Assert.Equal(0, type.GetField("TestLandReadsAfterSelection")!.GetValue(null));
        }
    }

    [Fact]
    public void EnabledHostRefusalDoesNotRetryNativeAllocationAcrossFrames()
    {
        // Run the real host reset and native preparation together. Only shader allocation is replaced:
        // it counts attempts and fails without touching a device.
        using var gpuModule = ModuleDefinition.ReadModule(typeof(Uo.Render.Renderer).Assembly.Location);
        var rendererDefinition = gpuModule.Types.Single(t => t.Name == "Renderer");
        var attempts = new FieldDefinition("TestAllocationAttempts", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, gpuModule.TypeSystem.Int32);
        rendererDefinition.Fields.Add(attempts);
        var allocate = rendererDefinition.Methods.Single(m => m.Name == "EnsureLandShaders");
        allocate.Body = new Mono.Cecil.Cil.MethodBody(allocate);
        var il = allocate.Body.GetILProcessor();
        il.Emit(OpCodes.Ldsfld, attempts); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stsfld, attempts);
        il.Emit(OpCodes.Ldstr, "persistent shader allocation refusal");
        il.Emit(OpCodes.Newobj, gpuModule.ImportReference(typeof(InvalidOperationException).GetConstructor(new[] { typeof(string) })!));
        il.Emit(OpCodes.Throw);
        using var context = new FrameTestContext(gpuModule);
        var rendererType = context.Gpu.GetType("Uo.Render.Renderer")!;
        var worldType = context.Gpu.GetType("Uo.Render.WorldRenderer")!;
        var hostType = context.Client.GetType(typeof(GpuWorldRenderer).FullName!)!;
        var sceneType = context.Client.GetType(typeof(GameScene).FullName!)!;
        var renderer = RuntimeHelpers.GetUninitializedObject(rendererType);
        var world = RuntimeHelpers.GetUninitializedObject(worldType);
        var host = Activator.CreateInstance(hostType, BindingFlags.NonPublic | BindingFlags.Instance, null, new object?[] { new ClassicUO.Graphics.Fna.FnaHost(new ClassicUO.UnitTests.Graphics.FakeFnaHostDevice(), false, false), null }, null)!;
        var scene = RuntimeHelpers.GetUninitializedObject(sceneType);
        Set(renderer, "Mode", Enum.ToObject(rendererType.GetField("Mode")!.FieldType, 2));
        Set(renderer, "ColorFormat", Enum.Parse(rendererType.GetField("ColorFormat")!.FieldType, "SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM"));
        Set(renderer, "_supportsLandSurface", true);
        Set(world, "Renderer", renderer);
        Set(host, "_world", world);
        var prepareHost = sceneType.GetMethod("PrepareLandClip", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var targetsType = prepareHost.GetParameters()[0].ParameterType;
        var targets = Activator.CreateInstance(targetsType)!;
        var target = Target();
        var batcher = RuntimeHelpers.GetUninitializedObject(prepareHost.GetParameters()[1].ParameterType);
        Set(batcher, "<Gfx>k__BackingField", new Graphics.RecordingGfxDevice { Record = false });
        Set(targets, "_worldRenderTarget", target);
        // A prepared first frame avoids an FNA device allocation; later refusal runs normal host preparation.
        Set(scene, "_landWorld", target); Set(scene, "_landClipPrepared", true);
        Set(scene, "_landPreparedGpu", true); Set(scene, "_landPreparedSupported", true);
        Set(scene, "_gpuLandClipActive", true);
        var prepareNative = rendererType.GetMethod("PrepareLandFrame", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var frameType = rendererType.GetNestedType("FrameInput")!;
        var frame = Activator.CreateInstance(frameType)!;
        Set(frame, "TargetFormat", Enum.Parse(frameType.GetField("TargetFormat")!.FieldType, "SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM"));
        var update = rendererType.GetMethod("UpdateLandClipRequest")!;
        var format = Get(frame, "TargetFormat");
        update.Invoke(renderer, new[] { (object)true, 800u, 600u, format!, false, 0 });
        var reset = hostType.GetMethod("ResetWorldLandFrame", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var previousDepth = DepthModel.OverrideForTests;
        try
        {
            DepthModel.OverrideForTests = false;
            string? failure = null;
            for (int i = 0; i < 32; i++)
            {
                update.Invoke(renderer, new[] { (object)true, 800u, 600u, format!, false, 0 });
                failure = (string?)rendererType.GetProperty("LandClipFailureReason")!.GetValue(renderer);
                prepareHost.Invoke(scene, new[] { targets, batcher, true, true, true, failure });
                if ((bool)Get(scene, "_gpuLandClipActive")!)
                {
                    Set(world, "LandClip", true); Set(world, "LandClipHostReason", null);
                }
                else
                {
                    Set(host, "LandClipHostReason", failure);
                    reset.Invoke(host, new object[] { true });
                }
                Set(frame, "LandClip", Get(world, "LandClip"));
                Set(frame, "LandClipHostReason", Get(world, "LandClipHostReason"));
                prepareNative.Invoke(renderer, new[] { frame, 800u, 600u, format, false });
                failure = (string?)rendererType.GetProperty("LandClipFailureReason")!.GetValue(renderer);
                Assert.NotNull(failure);
                Assert.False((bool)rendererType.GetProperty("LandClipActive")!.GetValue(renderer)!);
            }
            Assert.Equal(1, rendererType.GetField("TestAllocationAttempts")!.GetValue(null));
            Assert.False((bool)Get(scene, "_gpuLandClipActive")!);

            // A resize and a real disable/re-enable each permit one fresh attempt.
            update.Invoke(renderer, new[] { (object)true, 801u, 600u, format!, false, 0 });
            Set(frame, "LandClipHostReason", null);
            prepareNative.Invoke(renderer, new[] { frame, 801u, 600u, format, false });
            Assert.Equal(2, rendererType.GetField("TestAllocationAttempts")!.GetValue(null));
            Set(frame, "LandClip", false);
            prepareNative.Invoke(renderer, new[] { frame, 801u, 600u, format, false });
            Set(frame, "LandClip", true);
            prepareNative.Invoke(renderer, new[] { frame, 801u, 600u, format, false });
            Assert.Equal(3, rendererType.GetField("TestAllocationAttempts")!.GetValue(null));
        }
        finally { DepthModel.OverrideForTests = previousDepth; }
    }

    private static object? Get(object target, string name) => target.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target);
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);

    private sealed class FrameTestContext : AssemblyLoadContext, IDisposable
    {
        public Assembly Gpu { get; }
        public Assembly Client { get; }
        public FrameTestContext(ModuleDefinition gpu, Action<ModuleDefinition>? configureClient = null) : base(isCollectible: true)
        {
            using var stream = new MemoryStream(); gpu.Write(stream); stream.Position = 0;
            Gpu = LoadFromStream(stream);
            using var client = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
            var init = client.Types.Single(t => t.Name == "GameScene").Methods.Single(m => m.IsConstructor && m.IsStatic);
            init.Body = new Mono.Cecil.Cil.MethodBody(init);
            init.Body.GetILProcessor().Emit(OpCodes.Ret);
            configureClient?.Invoke(client);
            using var clientStream = new MemoryStream(); client.Write(clientStream); clientStream.Position = 0;
            Client = LoadFromStream(clientStream);
        }
        protected override Assembly? Load(AssemblyName name) => name.Name == "Uo.Render" ? Gpu : null;
        public void Dispose() => Unload();
    }
}
