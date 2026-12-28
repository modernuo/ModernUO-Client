#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Uo.Pack;
using Uo.Render;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Renderer;

public class ConstructionRollbackTests
{
    static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> types)
        => types.SelectMany(t => new[] { t }.Concat(Types(t.NestedTypes)));

    internal static MemoryStream WithRecordingNativeApi(int failures = 2)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(typeof(WorldRenderer).Assembly.Location);
        var module = assembly.MainModule;
        var replacements = typeof(ConstructionNativeApi).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .ToDictionary(m => m.Name);
        var forbidden = new TypeDefinition("", "UnrecordedNativeApi", Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed,
            module.TypeSystem.Object);
        module.Types.Add(forbidden);
        var unexpected = new Dictionary<string, MethodDefinition>();
        foreach (var method in Types(module.Types).SelectMany(t => t.Methods).Where(m => m.HasBody).ToArray())
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.Operand is not MethodReference call || call.DeclaringType.FullName is not ("SDL3.SDL" or "SDL3.SdlNative")) continue;
            if (replacements.TryGetValue(call.Name, out var replacement))
            {
                instruction.Operand = module.ImportReference(replacement);
                continue;
            }
            // Fail closed: a newly added native operation must never run against a recording handle in real SDL.
            if (!unexpected.TryGetValue(call.FullName, out var reject))
            {
                reject = new MethodDefinition(call.Name + unexpected.Count, Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static,
                    module.ImportReference(call.ReturnType));
                foreach (var parameter in call.Parameters)
                    reject.Parameters.Add(new ParameterDefinition(module.ImportReference(parameter.ParameterType)));
                var body = reject.Body.GetILProcessor();
                body.Emit(OpCodes.Ldstr, "Unrecorded native operation: " + call.FullName);
                body.Emit(OpCodes.Newobj, module.ImportReference(typeof(InvalidOperationException).GetConstructor(new[] { typeof(string) })));
                body.Emit(OpCodes.Throw);
                forbidden.Methods.Add(reject);
                unexpected.Add(call.FullName, reject);
            }
            instruction.Operand = reject;
        }
        var fault = module.GetType("Uo.Render.Diagnostics.DevicePageFault");
        var parse = fault.Methods.Single(m => m.Name == "ParseConstructionFailures");
        parse.Body = new Mono.Cecil.Cil.MethodBody(parse);
        var il = parse.Body.GetILProcessor();
        if (failures == 0) il.Emit(OpCodes.Ldnull);
        else
        {
            il.Emit(OpCodes.Ldstr, failures.ToString());
            il.Emit(OpCodes.Call, module.GetType("Uo.Render.Diagnostics.ConstructionFaultPlan").Methods.Single(m => m.Name == "Parse"));
        }
        il.Emit(OpCodes.Ret);
        var workers = fault.Methods.Single(m => m.Name == "Workers");
        workers.Body = new Mono.Cecil.Cil.MethodBody(workers);
        il = workers.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, module.ImportReference(replacements["Workers"]));
        il.Emit(OpCodes.Ret);
        var observation = module.GetType("Uo.Render.Diagnostics.PageProcessObservation");
        var capture = observation.Methods.Single(m => m.Name == "Capture");
        capture.Body = new Mono.Cecil.Cil.MethodBody(capture);
        il = capture.Body.GetILProcessor();
        il.Emit(OpCodes.Call, module.ImportReference(replacements["Handles"]));
        il.Emit(OpCodes.Call, module.ImportReference(replacements["Threads"]));
        il.Emit(OpCodes.Ldc_I8, 0L);
        il.Emit(OpCodes.Newobj, observation.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 3));
        il.Emit(OpCodes.Ret);
        var stream = new MemoryStream();
        assembly.Write(stream);
        stream.Position = 0;
        return stream;
    }

    static void Set(object value, string field, object data)
        => value.GetType().GetField(field).SetValue(value, data);

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 0)]
    [InlineData(true, 0, 1)]
    public void DevicePageFaultConstructionMeasuresWarmedRollbackAndRejectsOneResourcePerAttempt(bool indexedAnimation, int leakedHandles, int leakedThreads)
        => Exercise(indexedAnimation, leakedHandles, leakedThreads, diagnostic: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedConstructionReleasesEveryNativeResourceAndJoinsWorkers(bool indexedAnimation)
        => Exercise(indexedAnimation, 0, 0, diagnostic: false);

    // what a device of each driver says it accepts, and what the renderer hands it; Metal is only ever offered MSL
    [Theory]
    [InlineData(SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV, ".spv")]
    [InlineData(SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL, ".dxil")]
    [InlineData(SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_METALLIB, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL, ".msl")]
    public void EveryDevice_GetsItsShaderFormat(SDL_GPUShaderFormat accepted, SDL_GPUShaderFormat expected, string extension)
    {
        var shaders = Exercise(false, 0, 0, diagnostic: true, accepted).Shaders;
        Assert.NotEmpty(shaders);
        for (int i = 0; i < shaders.Count; i++)
        {
            Assert.Equal((expected, i % 2 == 0 ? "VSMain" : "PSMain"), (shaders[i].Format, shaders[i].EntryPoint));
            using var embedded = typeof(WorldRenderer).Assembly.GetManifestResourceStream((i % 2 == 0 ? "sprite_vs" : "sprite_ps") + extension);
            var code = new byte[embedded.Length];
            embedded.ReadExactly(code);
            Assert.Equal(code, shaders[i].Code);
        }
    }

    /// <summary>What the creation of a small world needs; no file of the pack but the palettes is there.</summary>
    internal static (object Pack, object Options) World(Assembly assembly, string palettes, bool indexedAnimation)
    {
        var pack = RuntimeHelpers.GetUninitializedObject(assembly.GetType("Uo.Render.PackSet"));
        Set(pack, "Hues", new uint[32]);
        Set(pack, "HueCount", 1);
        Set(pack, "PagePaths", new[] { "unused-art-page" });
        Set(pack, "Format", PixelFormat.Rgba8);
        Set(pack, "PageSize", 8);
        Set(pack, "PageMips", 1);
        Set(pack, "AnimIndexed", indexedAnimation);
        Set(pack, "AnimPagePaths", indexedAnimation ? new[] { "unused-anim-page" } : Array.Empty<string>());
        Set(pack, "AnimFormat", PixelFormat.Indexed8);
        Set(pack, "AnimPageSize", 8);
        Set(pack, "AnimPageMips", 1);
        Set(pack, "PalettePath", palettes);
        Set(pack, "PaletteCount", 1);
        Set(pack, "BlocksX", 1);
        Set(pack, "BlocksY", 1);
        Set(pack, "RegionBlocks", 8);
        var options = Activator.CreateInstance(assembly.GetType("Uo.Render.WorldOptions"));
        Set(options, "Workers", 2);
        Set(options, "InstanceCapacity", 64);
        Set(options, "MaxDynamic", 0);
        Set(options, "PageBudget", 1);
        Set(options, "Layers", 2);
        Set(options, "AnimLayers", 2);
        return (pack, options);
    }

    static ConstructionNativeApi.Ledger Exercise(bool indexedAnimation, int leakedHandles, int leakedThreads, bool diagnostic,
        SDL_GPUShaderFormat shaderFormats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV)
    {
        using var ledger = new ConstructionNativeApi.Ledger { LeakedHandles = leakedHandles, LeakedThreads = leakedThreads, ShaderFormats = shaderFormats };
        ConstructionNativeApi.Current = ledger;
        var context = new AssemblyLoadContext("construction-rollback", isCollectible: true);
        // Share dependencies (including the recording API), but isolate renderer statics from the rest of the suite.
        context.Resolving += (_, name) => AssemblyLoadContext.Default.LoadFromAssemblyName(name);
        string palettes = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(palettes, new byte[512]);
            using var stream = WithRecordingNativeApi();
            var assembly = context.LoadFromStream(stream);
            var (pack, options) = World(assembly, palettes, indexedAnimation);
            var create = assembly.GetType("Uo.Render.WorldRenderer").GetMethod(diagnostic ? "CreateExternal" : "CreateExternalCore",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var format = Enum.Parse(create.GetParameters()[1].ParameterType, "SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM");
            object[] args = { (IntPtr)9999, format, pack, options, null, null };
            if (diagnostic)
            {
                if (leakedHandles != 0 || leakedThreads != 0)
                {
                    var error = Assert.Throws<TargetInvocationException>(() => create.Invoke(null, args));
                    Assert.Contains("Constructor rollback leaked handles or threads", error.InnerException.Message);
                    Assert.Contains("684/32", error.InnerException.Message);
                    Assert.Empty(ledger.Live);
                    Assert.Single(ledger.Workers.Where(e => e.Status == "renderer-rollback-complete"));
                }
                else
                {
                    var world = (IDisposable)create.Invoke(null, args);
                    world.Dispose();
                    Assert.Empty(ledger.Live);
                    Assert.Equal(4, ledger.Workers.Count(e => e == ("workers-dispose-complete", 0)));
                    Assert.Equal(2, ledger.Workers.Count(e => e.Status == "renderer-rollback-complete"));
                    Assert.Equal(684, ledger.Handles);
                }
                return ledger;
            }
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                var error = Assert.Throws<TargetInvocationException>(() => create.Invoke(null, args));
                Assert.Contains("CUO_GPU_CONSTRUCTION_FAILS", error.InnerException.Message);
                Assert.Empty(ledger.Live);
                Assert.Equal(attempt * 2, ledger.Created["shader"]);
                Assert.Equal(attempt * 3, ledger.Created["sampler"]);
                Assert.Equal(attempt * 4, ledger.Created["buffer"]);
                Assert.Equal(attempt * 7, ledger.Created["pipeline"]);
                Assert.Equal(attempt * (indexedAnimation ? 4 : 3), ledger.Created["texture"]);
                Assert.Equal(attempt * (indexedAnimation ? 10 : 6), ledger.Created["transfer"]);
                Assert.Equal(attempt * 2, ledger.Created["command"]);
                Assert.Equal(attempt * 2, ledger.Created["copy"]);
                Assert.Equal(attempt, ledger.Created["fence"]);
                Assert.Equal(attempt * (indexedAnimation ? 4 : 3), ledger.Created["properties"]);
                Assert.Equal(attempt, ledger.Workers.Count(e => e == ("workers-created", 2)));
                Assert.Equal(attempt, ledger.Workers.Count(e => e == ("workers-dispose-complete", 0)));
            }
            var result = (IDisposable)create.Invoke(null, args);
            Assert.NotEmpty(ledger.Live);
            result.Dispose();
            result.Dispose(); // Native releases are one-shot.
            Assert.Empty(ledger.Live);
            Assert.Equal(3, ledger.Workers.Count(e => e == ("workers-dispose-complete", 0)));
            // The palette stream must be closed even when its containing renderer never reaches the caller.
            using var exclusive = new FileStream(palettes, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return ledger;
        }
        finally
        {
            File.Delete(palettes);
            ConstructionNativeApi.Current = null;
            context.Unload();
        }
    }
}
#endif
