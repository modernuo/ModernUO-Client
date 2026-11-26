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
        var host = RuntimeHelpers.GetUninitializedObject(hostType);
        var scene = RuntimeHelpers.GetUninitializedObject(sceneType);
        Set(renderer, "Mode", Enum.ToObject(rendererType.GetField("Mode")!.FieldType, 2));
        Set(renderer, "ColorFormat", Enum.Parse(rendererType.GetField("ColorFormat")!.FieldType, "SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM"));
        Set(renderer, "_supportsLandSurface", true);
        Set(world, "Renderer", renderer);
        Set(host, "_world", world);
        var prepareHost = sceneType.GetMethod("PrepareLandClip", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var targetsType = prepareHost.GetParameters()[0].ParameterType;
        var targets = Activator.CreateInstance(targetsType)!;
        var target = RuntimeHelpers.GetUninitializedObject(typeof(Microsoft.Xna.Framework.Graphics.RenderTarget2D));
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
                prepareHost.Invoke(scene, new[] { targets, null, true, true, true, failure });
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
        public FrameTestContext(ModuleDefinition gpu) : base(isCollectible: true)
        {
            using var stream = new MemoryStream(); gpu.Write(stream); stream.Position = 0;
            Gpu = LoadFromStream(stream);
            using var client = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
            var init = client.Types.Single(t => t.Name == "GameScene").Methods.Single(m => m.IsConstructor && m.IsStatic);
            init.Body = new Mono.Cecil.Cil.MethodBody(init);
            init.Body.GetILProcessor().Emit(OpCodes.Ret);
            using var clientStream = new MemoryStream(); client.Write(clientStream); clientStream.Position = 0;
            Client = LoadFromStream(clientStream);
        }
        protected override Assembly? Load(AssemblyName name) => name.Name == "Uo.Render" ? Gpu : null;
        public void Dispose() => Unload();
    }
}
