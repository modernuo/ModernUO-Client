using ClassicUO.Graphics.Fna;
using System;
using System.Text;
using ClassicUO.Renderer;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

// FnaErrorHook's classification of FNA3D error-callback messages (FNA3D_Driver_D3D11.c D3D11_INTERNAL_LogError,
// FNA3D_Driver_SDL.c SDLGPU_INTERNAL_FlushUploadCommandsAndAcquireFence). Only DeviceLostSurvivable returns to FNA3D;
// everything else goes to FNA's callback, which logs and throws as before.
public class FnaErrorHookTests
{
    private const string Removed = "The GPU device instance has been suspended. Use GetDeviceRemovedReason to determine the appropriate action.";

    public static TheoryData<string> SurvivableMessages()
    {
        var data = new TheoryData<string>();
        string[] maps =
        [
            "Could not map backbuffer vertex buffer for writing",
            "Could not map Texture2D for reading",
            "Could not map TextureCube for reading",
            "Could not map vertex buffer for writing",
            "Could not map vertex buffer for reading",
            "Could not map index buffer for writing",
            "Could not map index buffer for reading"
        ];
        string[] codes = ["887A0005", "887A0006", "887A0007", "887A0020"];

        foreach (string map in maps)
        {
            foreach (string code in codes)
            {
                data.Add($"{map}! Error Code: {Removed} (0x{code})"); // FormatMessage found a text
                data.Add($"{map}! Error Code: 0x{code}"); // no system text
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SurvivableMessages))]
    public void D3D11MapFailureOnARemovedDevice_IsSurvivable(string message)
        => FnaErrorHook.Classify(message).Should().Be(FnaErrorKind.DeviceLostSurvivable);

    [Theory]
    [InlineData("SDL_SubmitGPUCommandBufferAndAcquireFence failed: vkQueueSubmit VK_ERROR_DEVICE_LOST")]
    [InlineData("SDL_SubmitGPUCommandBufferAndAcquireFence failed: Failed to enqueue fence signal!! Error Code: " + Removed + " (0x887A0005)")]
    [InlineData("SDL_SubmitGPUCommandBufferAndAcquireFence failed: Failed to enqueue fence signal!! Error Code: The GPU will not respond to more commands. (0x887A0006)")]
    public void SdlGpuFenceSubmitOnALostDevice_IsFatal(string message)
        => FnaErrorHook.Classify(message).Should().Be(FnaErrorKind.DeviceLostFatal);

    [Theory]
    // creation failures (null handles follow): FNA's callback throws, or the client saves and exits on a lost device
    [InlineData("Failed to create texture!")]
    [InlineData("Failed to recreate color buffer texture!")]
    [InlineData("Failed to create depth stencil buffer!")]
    [InlineData("Failed to create graphics pipeline!")]
    [InlineData("Failed to create sampler!")]
    [InlineData("Failed to set up swapchain!")]
    [InlineData("Failed to create SDLGPU device: VK_ERROR_DEVICE_LOST")]
    [InlineData("Texture2D creation failed! Error Code: " + Removed + " (0x887A0005)")]
    [InlineData("Texture2D render target creation failed! Error Code: 0x887A0006")]
    [InlineData("Vertex buffer creation failed! Error Code: " + Removed + " (0x887A0005)")]
    [InlineData("Index buffer creation failed! Error Code: 0x887A0007")]
    [InlineData("Backbuffer color buffer creation failed! Error Code: " + Removed + " (0x887A0005)")]
    [InlineData("Could not create D3D11Device! Error Code: 0x887A0005")]
    [InlineData("Texture2D staging buffer creation failed! Error Code: 0x887A0005")]
    // a swapchain resize goes on to recreate the backbuffer; a query returns an unset result
    [InlineData("Could not resize swapchain! Error Code: " + Removed + " (0x887A0005)")]
    [InlineData("QueryPixelCount failed! Error Code: 0x887A0005")]
    // a Map that failed for another reason, or with another DXGI code
    [InlineData("Could not map vertex buffer for writing! Error Code: Not enough memory resources are available to complete this operation. (0x8007000E)")]
    [InlineData("Could not map vertex buffer for writing! Error Code: The application made a call that is invalid. (0x887A0001)")]
    [InlineData("Could not map vertex buffer for writing! Error Code: 0x00000000")]
    [InlineData("Could not map vertex buffer for writing")]
    // an SDL_GPU submit that failed for another reason
    [InlineData("SDL_SubmitGPUCommandBufferAndAcquireFence failed: ")]
    [InlineData("SDL_SubmitGPUCommandBufferAndAcquireFence failed: vkQueueSubmit VK_ERROR_OUT_OF_DEVICE_MEMORY")]
    // other FNA3D errors
    [InlineData("MOJOSHADER_compileEffect Error: syntax error")]
    [InlineData("Occlusion queries are not supported by SDL_GPU!")]
    [InlineData("Unrecognized SurfaceFormat!")]
    [InlineData("No supported FNA3D driver found!")]
    [InlineData("vkQueueSubmit VK_ERROR_DEVICE_LOST")]
    [InlineData("")]
    public void EveryOtherMessage_KeepsFnasCallback(string message)
        => FnaErrorHook.Classify(message).Should().Be(FnaErrorKind.Other);

    [Fact]
    public void MatchingIsCaseSensitiveAndAnchoredToTheStart()
    {
        FnaErrorHook.Classify("could not map vertex buffer for writing! Error Code: 0x887A0005").Should().Be(FnaErrorKind.Other);
        FnaErrorHook.Classify("Texture2D creation failed: Could not map vertex buffer for writing! Error Code: 0x887A0005").Should().Be(FnaErrorKind.Other);
        FnaErrorHook.Classify("Could not map vertex buffer for writing! Error Code: 0x887a0005").Should().Be(FnaErrorKind.Other);
    }

    [Fact]
    public void FnasCallbacksAreFound()
    {
        FnaErrorHook.Error.Should().NotBe(IntPtr.Zero);
        FnaErrorHook.Info.Should().NotBe(IntPtr.Zero);
        FnaErrorHook.Warn.Should().NotBe(IntPtr.Zero);
    }

    internal static unsafe void InvokeNative(string message)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(message + "\0");

        fixed (byte* p = utf8)
        {
            ((delegate* unmanaged[Cdecl]<IntPtr, void>)FnaErrorHook.Error)((IntPtr)p);
        }
    }
}
