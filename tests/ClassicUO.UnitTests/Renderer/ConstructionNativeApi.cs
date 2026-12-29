#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static SDL3.SDL;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

// Only the native boundary is replaced in an isolated copy of Uo.Render. Constructors, upload helpers,
// rollback, and the real worker threads execute unchanged. No SDL device or client is started.
public static class ConstructionNativeApi
{
    public sealed class Ledger : IDisposable
    {
        public readonly Dictionary<IntPtr, string> Live = new();
        public readonly Dictionary<string, int> Created = new();
        public readonly List<(string Status, int Live)> Workers = new();
        public int Handles = 681, Threads = 32, LeakedHandles, LeakedThreads;
        public bool Initialized;
        public SDL_GPUShaderFormat ShaderFormats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV;
        public readonly List<(SDL_GPUShaderFormat Format, string EntryPoint, byte[] Code)> Shaders = new();
        readonly Dictionary<IntPtr, IntPtr> _memory = new();
        readonly HashSet<IntPtr> _mapped = new();
        int _next;

        // A refusal: of the call with this number, or of the next one of this kind. From then on every use is written down.
        public int FailAt;
        public string FailNext, Text = "refused", Error = "", Failed;
        public bool Lost;
        public readonly List<string> AfterLoss = new();
        IntPtr _error;

        public bool Refuses(string call)
        {
            Used(call);
            if (FailNext != call && (FailAt == 0 || --FailAt != 0)) return false;
            FailNext = null;
            Failed = call;
            Error = Text;
            Lost = true;
            return true;
        }

        void Used(string what)
        {
            if (Lost && what != "properties") AfterLoss.Add(what);
        }

        public IntPtr ErrorBytes()
        {
            Marshal.FreeCoTaskMem(_error);
            return _error = Marshal.StringToCoTaskMemUTF8(Error);
        }

        public IntPtr Create(string kind, uint bytes = 0)
        {
            if (kind is not ("properties" or "copy" or "fence") && Refuses(kind)) return IntPtr.Zero;
            var handle = (IntPtr)(++_next);
            Live.Add(handle, kind);
            Created[kind] = Created.GetValueOrDefault(kind) + 1;
            if (bytes > 0) _memory.Add(handle, Marshal.AllocHGlobal(checked((int)bytes)));
            return handle;
        }

        public void Require(IntPtr handle, string kind)
        {
            Used(kind);
            Assert.Equal(kind, Live[handle]);
        }
        public void Release(IntPtr handle, string kind)
        {
            Require(handle, kind);
            Assert.DoesNotContain(handle, _mapped);
            Live.Remove(handle);
            if (_memory.Remove(handle, out var ptr)) Marshal.FreeHGlobal(ptr);
        }

        public IntPtr Map(IntPtr handle)
        {
            Require(handle, "transfer");
            if (Refuses("map")) return IntPtr.Zero;
            Assert.True(_mapped.Add(handle));
            return _memory[handle];
        }

        public void Unmap(IntPtr handle) => Assert.True(_mapped.Remove(handle));

        public void Dispose()
        {
            foreach (var ptr in _memory.Values) Marshal.FreeHGlobal(ptr);
            _memory.Clear();
            Marshal.FreeCoTaskMem(_error);
        }
    }

    [ThreadStatic] public static Ledger Current;
    public static int Handles() => Current.Handles;
    public static int Threads() => Current.Threads;
    public static void Workers(string status, int live)
    {
        Current.Workers.Add((status, live));
        if (status == "renderer-rollback-complete")
        {
            Current.Handles += Current.LeakedHandles;
            Current.Threads += Current.LeakedThreads;
        }
    }
    public static SDL_GPUShaderFormat SDL_GetGPUShaderFormats(IntPtr device)
    {
        if (!Current.Initialized) { Current.Initialized = true; Current.Handles += 3; }
        return Current.ShaderFormats;
    }
    public static unsafe IntPtr SDL_CreateGPUShader(IntPtr device, in SDL_GPUShaderCreateInfo info)
    {
        Current.Shaders.Add((info.format, Marshal.PtrToStringUTF8((IntPtr)info.entrypoint), new ReadOnlySpan<byte>(info.code, (int)info.code_size).ToArray()));
        return Current.Create("shader");
    }
    public static IntPtr SDL_CreateGPUSampler(IntPtr device, in SDL_GPUSamplerCreateInfo info) => Current.Create("sampler");
    public static IntPtr SDL_CreateGPUBuffer(IntPtr device, in SDL_GPUBufferCreateInfo info) => Current.Create("buffer");
    public static IntPtr SDL_CreateGPUTransferBuffer(IntPtr device, in SDL_GPUTransferBufferCreateInfo info) => Current.Create("transfer", info.size);
    public static IntPtr SDL_CreateGPUTexture(IntPtr device, in SDL_GPUTextureCreateInfo info)
    {
        Current.Require((IntPtr)info.props, "properties");
        return Current.Create("texture");
    }
    public static void SDL_CopyGPUTextureToTexture(IntPtr copy, in SDL_GPUTextureLocation source,
        in SDL_GPUTextureLocation target, uint width, uint height, uint depth, SDLBool cycle)
    {
        Current.Require(copy, "copy");
        Current.Require(source.texture, "texture");
        Current.Require(target.texture, "texture");
    }
    public static IntPtr SDL_CreateGPUGraphicsPipeline(IntPtr device, in SDL_GPUGraphicsPipelineCreateInfo info) => Current.Create("pipeline");
    public static uint SDL_CreateProperties() => (uint)Current.Create("properties");
    public static SDLBool SDL_SetStringProperty(uint props, string name, string value)
    {
        Current.Require((IntPtr)props, "properties");
        return true;
    }
    public static void SDL_DestroyProperties(uint props) => Current.Release((IntPtr)props, "properties");
    public static void SDL_SetGPUBufferName(IntPtr device, IntPtr buffer, string name) => Current.Require(buffer, "buffer");
    public static IntPtr SDL_MapGPUTransferBuffer(IntPtr device, IntPtr buffer, SDLBool cycle) => Current.Map(buffer);
    public static void SDL_UnmapGPUTransferBuffer(IntPtr device, IntPtr buffer) => Current.Unmap(buffer);
    public static IntPtr SDL_AcquireGPUCommandBuffer(IntPtr device) => Current.Create("command");
    public static IntPtr SDL_BeginGPUCopyPass(IntPtr command)
    {
        Current.Require(command, "command");
        return Current.Create("copy");
    }
    public static void SDL_UploadToGPUTexture(IntPtr copy, in SDL_GPUTextureTransferInfo source, in SDL_GPUTextureRegion target, SDLBool cycle)
    {
        Current.Require(copy, "copy");
        Current.Require(source.transfer_buffer, "transfer");
        Current.Require(target.texture, "texture");
    }
    public static void SDL_UploadToGPUBuffer(IntPtr copy, in SDL_GPUTransferBufferLocation source, in SDL_GPUBufferRegion target, SDLBool cycle)
    {
        Current.Require(copy, "copy");
        Current.Require(source.transfer_buffer, "transfer");
        Current.Require(target.buffer, "buffer");
    }
    public static void SDL_EndGPUCopyPass(IntPtr copy) => Current.Release(copy, "copy");
    public static SDLBool SDL_SubmitGPUCommandBuffer(IntPtr command)
    {
        Current.Release(command, "command");
        return !Current.Refuses("submit");
    }
    public static IntPtr SDL_SubmitGPUCommandBufferAndAcquireFence(IntPtr command)
    {
        Current.Release(command, "command");
        return Current.Refuses("submit") ? IntPtr.Zero : Current.Create("fence");
    }
    public static SDLBool SDL_WaitForGPUFences(IntPtr device, SDLBool all, Span<IntPtr> fences, uint count)
    {
        foreach (var fence in fences) Current.Require(fence, "fence");
        return !Current.Refuses("wait");
    }
    public static SDLBool SDL_WaitForGPUIdle(IntPtr device) => !Current.Refuses("idle");
    public static string SDL_GetError() => Current.Error;
    public static unsafe byte* SDL_GetErrorBytes() => (byte*)Current.ErrorBytes();
    public static SDLBool SDL_ClearError()
    {
        Current.Error = "";
        return true;
    }
    public static SDLBool SDL_GPUTextureSupportsFormat(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureType type, SDL_GPUTextureUsageFlags usage) => true;
    public static void SDL_ReleaseGPUFence(IntPtr device, IntPtr handle) => Current.Release(handle, "fence");
    public static void SDL_ReleaseGPUShader(IntPtr device, IntPtr handle) => Current.Release(handle, "shader");
    public static void SDL_ReleaseGPUSampler(IntPtr device, IntPtr handle) => Current.Release(handle, "sampler");
    public static void SDL_ReleaseGPUBuffer(IntPtr device, IntPtr handle) => Current.Release(handle, "buffer");
    public static void SDL_ReleaseGPUTransferBuffer(IntPtr device, IntPtr handle) => Current.Release(handle, "transfer");
    public static void SDL_ReleaseGPUTexture(IntPtr device, IntPtr handle) => Current.Release(handle, "texture");
    public static void SDL_ReleaseGPUGraphicsPipeline(IntPtr device, IntPtr handle) => Current.Release(handle, "pipeline");
}
#endif
