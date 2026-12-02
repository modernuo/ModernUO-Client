using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using ClassicUO.Game.Scenes;
using ClassicUO.Configuration;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public sealed class LandReadyPublicationTests
{
    private delegate void DrawFrame(UltimaBatcher2D batcher, ref Matrix matrix, RenderTargets targets, bool requested);

    [Fact]
    public void LandReadyIsDefaultOffAndCanBeLoadedFromSettings()
    {
        Assert.False(new Settings().LandReady);
        Assert.True(JsonSerializer.Deserialize<Settings>("{\"land_ready\":true}")!.LandReady);
    }

    // A missing demanded chunk must be discovered before binding/clearing the preserved world target.
    // Instrument only the fill (its result is the recorded pending count), leaving the real frame boundary intact.
    [Theory]
    [InlineData(true, 27, true)]
    [InlineData(true, 1, true)]
    [InlineData(false, 27, false)]
    [InlineData(true, 0, false)]
    public void LegacyPendingFrameReturnsBeforeAccessingItsTarget(bool enabled, int pending, bool shouldHold)
    {
        using var context = new PublicationContext();
        var client = context.Client;
        var sceneType = client.GetType(typeof(GameScene).FullName)!;
        var settingsType = client.GetType("ClassicUO.Configuration.Settings")!;
        var settings = JsonSerializer.Deserialize("{\"land_ready\":" + (enabled ? "true" : "false") + "}", settingsType);
        settingsType.GetField("GlobalSettings")!.SetValue(null, settings);
        var scene = RuntimeHelpers.GetUninitializedObject(sceneType);
        var world = RuntimeHelpers.GetUninitializedObject(client.GetType("ClassicUO.Game.World")!);
        var map = RuntimeHelpers.GetUninitializedObject(client.GetType("ClassicUO.Game.Map.Map")!);
        Set(map, "DrawPending", pending);
        Set(world, "<Map>k__BackingField", map);
        Set(scene, "_world", world);
        var draw = sceneType.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(m => m.Name == "DrawWorld" && m.IsGenericMethodDefinition)
            .MakeGenericMethod(typeof(Uo.Render.OrdinarySubmission));
        var error = Record.Exception(() => draw.Invoke(scene, new object[] { null, Matrix.Identity, null, false }));
        if (shouldHold)
        {
            Assert.Null(error);
            var invoke = draw.CreateDelegate<DrawFrame>(scene);
            Matrix matrix = Matrix.Identity;
            invoke(null, ref matrix, null, false);
            AllocationAssert.Zero(() => invoke(null, ref matrix, null, false));
            Assert.True((bool)sceneType.GetField("_landReadyHeld", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene)!);
        }
        else
        {
            var invocation = Assert.IsType<TargetInvocationException>(error);
            Assert.IsType<NullReferenceException>(invocation.InnerException); // the normal path needs a graphics target
        }
    }

    private static void Set(object instance, string name, object value) => instance.GetType()
        .GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(instance, value);

    private sealed class PublicationContext : AssemblyLoadContext, IDisposable
    {
        public Assembly Client { get; }
        public PublicationContext() : base(isCollectible: true)
        {
            using var client = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
            var scene = client.Types.Single(t => t.Name == "GameScene");
            foreach (var method in scene.Methods.Where(m => m.IsConstructor && m.IsStatic || m.Name == "FillGameObjectList"))
            {
                method.Body = new Mono.Cecil.Cil.MethodBody(method);
                method.Body.GetILProcessor().Emit(OpCodes.Ret);
            }
            var valid = scene.Methods.Single(m => m.Name == "LegacyItemRunsValid");
            valid.Body = new Mono.Cecil.Cil.MethodBody(valid);
            valid.Body.GetILProcessor().Emit(OpCodes.Ldc_I4_1);
            valid.Body.GetILProcessor().Emit(OpCodes.Ret);
            using var stream = new MemoryStream(); client.Write(stream); stream.Position = 0;
            Client = LoadFromStream(stream);
        }
        protected override Assembly Load(AssemblyName name) => null;
        public void Dispose() => Unload();
    }
}
