#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Loader;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Renderer;

/// <summary>The world renderer on a device whose host wants to know of a loss, with <see cref="ConstructionNativeApi"/> in SDL's
/// place. Each thing that SDL does not make is a loss at once when the text names it, and nothing is called after it.</summary>
public sealed class WorldLossTests : IDisposable
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const string Named = "vkAllocateMemory VK_ERROR_DEVICE_LOST";
    static readonly string[] Work = { "map", "command", "submit", "wait" };

    readonly AssemblyLoadContext _context = new("world-loss", isCollectible: true);
    readonly string _palettes = Path.GetTempFileName();
    readonly Assembly _render;
    readonly List<string> _losses = new();
    readonly List<IDisposable> _worlds = new();
    ConstructionNativeApi.Ledger _ledger;

    public WorldLossTests()
    {
        _context.Resolving += (_, name) => AssemblyLoadContext.Default.LoadFromAssemblyName(name);
        File.WriteAllBytes(_palettes, new byte[512]);
        using var stream = ConstructionRollbackTests.WithRecordingNativeApi(0);
        _render = _context.LoadFromStream(stream);
        Start();
    }

    public void Dispose()
    {
        End();
        _ledger.Dispose();
        ConstructionNativeApi.Current = null;
        File.Delete(_palettes);
        _context.Unload();
    }

    // every world that was made ends, with the failures off: else its workers stay
    void End()
    {
        (_ledger.FailAt, _ledger.FailNext) = (0, null);
        _worlds.ForEach(world => world.Dispose());
        _worlds.Clear();
    }

    void Start()
    {
        if (_ledger != null) End();
        _ledger?.Dispose();
        ConstructionNativeApi.Current = _ledger = new ConstructionNativeApi.Ledger();
        _losses.Clear();
    }

    object Create(bool tells = true)
    {
        var (pack, options) = ConstructionRollbackTests.World(_render, _palettes, true);
        var create = Type("WorldRenderer").GetMethod("CreateExternal", Any);
        var format = Enum.Parse(create.GetParameters()[1].ParameterType, "SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM");
        var world = Invoke(create, null, (IntPtr)9999, format, pack, options, tells ? new Action<string>(_losses.Add) : null,
            tells ? new Func<bool>(() => _ledger.Error.Contains("DEVICE_LOST")) : null);
        _worlds.Add((IDisposable)world);
        return world;
    }

    Type Type(string name) => _render.GetType("Uo.Render." + name);
    static object Invoke(MethodBase method, object on, params object[] with) => method.Invoke(on, BindingFlags.DoNotWrapExceptions, null, with, null);
    static object Call(object on, string method, params object[] with) => Invoke(on.GetType().GetMethod(method, Any), on, with);
    static object Get(object on, string member) => on.GetType().GetField(member, Any)?.GetValue(on) ?? on.GetType().GetProperty(member, Any)?.GetValue(on);
    static void Set(object on, string field, object value) => on.GetType().GetField(field, Any).SetValue(on, value);

    [Theory]
    [InlineData(3, 2)] // every layer in view
    [InlineData(5, 2)]
    [InlineData(5, 1)] // a layer is still free before the uploads
    public void VisiblePagesTrySmallestFitAfterTheStepIsRefused(int visible, int resident)
    {
        object world = Create(false), pages = Get(world, "Pages");
        Set(pages, "MaxLayers", 8);
        Set(pages, "_layerStep", 4);
        Set(pages, "ResidentCount", resident);
        Set(pages, "_logicalOf", new[] { 0, resident == 2 ? 1 : -1, -1, -1, -1, -1, -1, -1 });
        Set(pages, "_layerUsed", new long[] { 1, 1, 0, 0, 0, 0, 0, 0 });
        var demand = Activator.CreateInstance(Type("ArtDemand"), [8]);
        for (int p = 0; p < visible; p++) Call(demand, "Touch", p);
        Set(pages, "<Demand>k__BackingField", demand);
        _ledger.FailNext = "texture";
        _ledger.Text = "out of memory";
        var copy = _ledger.Create("copy");
        try { Call(pages, "Upload", copy, 1L, false); }
        finally { _ledger.Release(copy, "copy"); }
        Assert.Equal(visible, Get(pages, "Layers"));
        Assert.Equal(false, Get(pages, "GrowFailed"));
        Assert.Equal(1, Get(Get(pages, "Growth"), "Count"));
        Assert.Equal(0, Get(pages, "Evictions"));
    }

    // one loss, told once, by an exception that the client takes for one, and nothing after it: not at the end either
    void IsLoss(Exception thrown, object world = null)
    {
        Assert.Equal("GpuFenceException", thrown?.GetType().Name);
        Assert.Single(_losses);
        (world as IDisposable)?.Dispose();
        Assert.Empty(_ledger.AfterLoss);
        Assert.Single(_losses);
    }

    [Fact]
    public void WhateverFailsWhileTheWorldIsMade_IsTheLastCall()
    {
        var seen = new List<string>();

        for (int call = 1;; call++)
        {
            Start();
            (_ledger.FailAt, _ledger.Text) = (call, Named);
            var thrown = Xunit.Record.Exception(() => { (Create() as IDisposable).Dispose(); });
            if (_ledger.Failed is not { } failed) break;
            if (failed == "idle") continue; // the end of a whole world: SdlGpuLostTests
            seen.Add(failed);
            IsLoss(thrown);
        }

        Assert.Equal(new[] { "buffer", "command", "map", "pipeline", "sampler", "shader", "submit", "texture", "transfer", "wait" }, seen.Distinct().Order());
        Assert.Equal((2, 2, 2, 1), (seen.Count(s => s == "map"), seen.Count(s => s == "command"), seen.Count(s => s == "submit"), seen.Count(s => s == "wait"))); // hues and palettes
    }

    // work that is refused is a loss without a name too; a thing that is not made is none
    [Fact]
    public void WithoutANamedLoss_OnlyWorkIsOne()
    {
        int works = 0;

        for (int call = 1;; call++)
        {
            Start();
            _ledger.FailAt = call;
            var thrown = Xunit.Record.Exception(() => { Create(); });
            if (_ledger.Failed is not { } failed) break;

            if (Work.Contains(failed))
            {
                works++;
                IsLoss(thrown);
            }
            else
            {
                Assert.Empty(_losses);

                if (thrown == null) // a world was made
                {
                    End();
                }

                Assert.Empty(_ledger.Live); // nothing of it is left, whether it was made or not
            }
        }

        Assert.Equal(7, works);
    }

    // nothing null is bound later, on the host's device and on another one
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASamplerOrHueTextureThatIsNotMade_FailsTheWorld(bool tells)
    {
        int samplers = 0;

        for (int call = 1;; call++)
        {
            Start();
            _ledger.FailAt = call;
            var thrown = Xunit.Record.Exception(() => { Create(tells); });
            if (_ledger.Failed is not { } failed) break;
            if (failed != "sampler") continue;
            samplers++;
            Assert.Equal("sampler: refused", thrown?.Message);
            Assert.Empty(_ledger.Live);
        }

        Assert.Equal(3, samplers);
        Start();
        _ledger.FailNext = "texture"; // the first one of a world
        Assert.Equal("hue texture: refused", Xunit.Record.Exception(() => { Create(tells); })?.Message);
        Assert.Empty(_ledger.Live);
    }

    [Fact]
    public void WithoutItsTexture_NoCotProbeIsMade()
    {
        object renderer = Get(Create(), "Renderer");
        _ledger.FailNext = "texture";

        // the arguments are a span, which reflection does not pass
        var submit = renderer.GetType().GetMethod("SubmitCotProbe");
        var types = submit.GetParameters().Select(p => p.ParameterType).ToArray();
        var inputs = Array.CreateInstance(types[0].GetGenericArguments()[0], 1);
        var call = Expression.Lambda<Func<bool>>(Expression.Call(Expression.Constant(renderer), submit,
            Expression.Convert(Expression.Constant(inputs), types[0]), Expression.Default(types[1]), Expression.Constant(1L))).Compile();

        Assert.False(call());
        Assert.False(call()); // and it is not tried again
        Assert.Equal("texture", _ledger.Failed);
        Assert.Empty(_losses);
        End();
        Assert.Empty(_ledger.Live);
    }

    [Theory]
    [InlineData("shader")]
    [InlineData("buffer")]
    [InlineData("pipeline")]
    public void OnAnotherDevice_ANamedLossChangesNothing(string what)
    {
        (_ledger.FailNext, _ledger.Text) = (what, Named);
        Assert.NotEqual("GpuFenceException", Xunit.Record.Exception(() => { Create(tells: false); }).GetType().Name);
        Assert.Empty(_ledger.Live);
    }

    [Theory]
    [InlineData("Pages")]
    [InlineData("AnimPages")]
    public void APageThatCannotBeMapped_IsALoss(string which)
    {
        object world = Create(), pages = Get(world, which);
        Call(pages, "Touch", 0, 1L);
        _ledger.FailNext = "map";
        IsLoss(Xunit.Record.Exception(() => Call(pages, "StartLoads", 1L)), world);
    }

    // The loss was found by the host, and the world has not met it. The loads were writing into mapped memory from files of the pack.
    [Fact]
    public void ALossFoundByTheHost_EndsTheWorkers_LetsGoOfThePack_AndCallsNothing()
    {
        string page = Path.GetTempFileName();

        try
        {
            File.WriteAllBytes(page, new byte[1 << 20]);
            object world = Create(), pages = Get(world, "Pages");
            Get(world, "Pages").GetType().GetFields(Any).Where(f => f.FieldType == typeof(string[])).ToList()
                .ForEach(f => f.SetValue(pages, new[] { page }));
            Call(pages, "Touch", 0, 1L);
            Call(pages, "StartLoads", 1L);
            _ledger.Lost = true;
            Call(Get(world, "Renderer"), "HostLostDevice");
            ((IDisposable)world).Dispose();
            Assert.Empty(_ledger.AfterLoss);
            Assert.Empty(_losses); // the host knows
            Assert.Equal(("workers-dispose-complete", 0), _ledger.Workers[^1]);
            using var alone = new FileStream(page, FileMode.Open, FileAccess.ReadWrite, FileShare.None); // nobody has it open
        }
        finally
        {
            File.Delete(page);
        }
    }

    // what a play makes: the world changes its size, or it grows
    [Theory]
    [InlineData("depth", true)]
    [InlineData("depth", false)]
    [InlineData("instances", true)]
    [InlineData("instances", false)]
    [InlineData("pages", true)]
    [InlineData("pages", false)]
    [InlineData("frame table", true)]
    [InlineData("frame table", false)]
    public void AThingThatIsNotMadeDuringPlay_IsALoss_IfItIsNamed(string what, bool named)
    {
        object world = Create(), renderer = Get(world, "Renderer"), pages = Get(world, "Pages");
        Set(renderer, "SharesFrame", true);
        _ledger.FailNext = what is "depth" or "pages" ? "texture" : "buffer";
        _ledger.Text = named ? Named : "out of memory";
        object result = null;
        var thrown = Xunit.Record.Exception(() => result = what switch
        {
            "depth" => Draw(renderer), // a pass without its depth would reach the stand-in, which has none
            "instances" => Call(renderer, "GrowInstances", 128),
            "pages" => Call(pages, "Grow", (IntPtr)1, 3),
            _ => Call(renderer, "EnsureTranslucentCapacity", (int)Get(renderer, "MaxTranslucent") + 1)
        });

        if (named)
        {
            IsLoss(thrown, world);
            return;
        }

        Assert.Empty(_losses);

        switch (what)
        {
            case "frame table": Assert.Equal(typeof(Exception), thrown.GetType()); break;
            case "pages": Assert.Equal(true, Get(pages, "GrowFailed")); break;
            default: Assert.Equal((null, (object)false, 0), (thrown, result, (int)Get(renderer, "SubmitFailures"))); break;
        }

        ((IDisposable)world).Dispose();
        Assert.Empty(_ledger.Live);
    }

    object Draw(object renderer)
    {
        var draw = renderer.GetType().GetMethod("DrawPreparedFrame", Any).MakeGenericMethod(Type("OrdinarySubmission"));
        return Invoke(draw, renderer, (IntPtr)1, (IntPtr)1, 64u, 32u, SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, Frame(), 0, 0u);
    }

    object Frame() => Activator.CreateInstance(Type("Renderer").GetNestedType("FrameInput"));

    [Theory]
    [InlineData("land anchors")]
    [InlineData("tie order")]
    public void AFrameMapThatIsRefused_IsALoss(string what)
    {
        object world = Create(), renderer = Get(world, "Renderer"), frame = Frame();
        _ledger.FailNext = "map";

        if (what == "tie order")
        {
            Set(frame, "TieDraws", Array.CreateInstance(Type("TieDraw"), 2));
            Set(frame, "TieOpaqueCount", 2);
            IsLoss(Xunit.Record.Exception(() => Call(renderer, "UploadTieDraws", (IntPtr)1, frame)), world);
            return;
        }

        Set(frame, "LandClip", true);
        Set(frame, "DynamicCount", 1);
        Set(frame, "LandAnchors", new float[1]);
        Set(frame, "TargetFormat", SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM);
        IsLoss(Xunit.Record.Exception(() => Call(renderer, "PrepareLandClip", frame)), world);
    }
}
#endif
