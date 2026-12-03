using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

// A renderer with no device makes every SDL_GPU create return null, as it does after VK_ERROR_DEVICE_LOST. The
// explicit tie-order resources must then fail the frame through SubmitFailures (GpuWorldRenderer reports it to
// GpuDeviceLost) instead of throwing out of the frame (an unhandled exit 0xC0000409 on 2026-12-02).
public sealed class TieOrderDeviceLossTests
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    static Uo.Render.Renderer DeviceLessRenderer()
    {
        var renderer = (Uo.Render.Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer));
        void Set(string name, object value) => typeof(Uo.Render.Renderer).GetField(name, Any)!.SetValue(renderer, value);
        Set("_copies", new CopyRetirement(_ => true, _ => { }));
        foreach (var name in new[] { "_tableContent", "_dynamicContent", "_transContent", "_overrideContent" }) Set(name, new UploadContentCache());
        return renderer;
    }

    static object Get(object target, string name) => target.GetType().GetField(name, Any)!.GetValue(target)!;

    static Uo.Render.Renderer.FrameInput TieFrame() => new()
    {
        TieDraws = new TieDraw[2], TieOpaqueCount = 1, TieAlphaCount = 1,
    };

    [Fact]
    public void FailedWinnerTargetFailsTheFrameAsASubmitFailure()
    {
        var renderer = DeviceLessRenderer();
        var draw = typeof(Uo.Render.Renderer).GetMethod("DrawPreparedFrame", Any)!.MakeGenericMethod(typeof(OrdinarySubmission));
        object[] args = { IntPtr.Zero, IntPtr.Zero, 64u, 32u, SDL3.SDL.SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, TieFrame(), 0, 0u };

        Assert.False((bool)draw.Invoke(renderer, args)!);
        Assert.Equal(1, renderer.SubmitFailures);
        Assert.False(string.IsNullOrEmpty(renderer.LastSubmitError));
        Assert.Equal(IntPtr.Zero, (IntPtr)Get(renderer, "_tieWinner"));
        Assert.Equal(0u, (uint)Get(renderer, "_tieWidth"));
        Assert.Equal(0u, (uint)Get(renderer, "_tieHeight"));
    }

    [Fact]
    public void FailedIndirectionBufferLeavesNoPartialAllocation()
    {
        var renderer = DeviceLessRenderer();
        var upload = typeof(Uo.Render.Renderer).GetMethod("UploadTieDraws", Any)!;
        object[] args = { IntPtr.Zero, TieFrame() };

        Assert.False((bool)upload.Invoke(renderer, args)!);
        Assert.Equal(IntPtr.Zero, (IntPtr)Get(renderer, "_tieBuffer"));
        Assert.Equal(IntPtr.Zero, (IntPtr)Get(renderer, "_tieTransfer"));
        Assert.Equal(0u, (uint)Get(renderer, "_tieCapacity"));
    }
}
