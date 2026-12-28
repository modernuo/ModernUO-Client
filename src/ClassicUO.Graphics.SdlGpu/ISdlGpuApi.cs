// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using SDL3;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>
    /// The functions of SDL that the backend calls, through <see cref="SdlGpuCalls"/>, so that the tests can run it without a graphics driver. A call through
    /// this costs nothing in a release: the client has one class that implements it, and NativeAOT then calls that directly.
    /// Under the JIT with DOTNET_TieredCompilation=0 it costs about 1 ns.
    /// </summary>
    /// <remarks>Each does what the SDL function of that name does. Handles are SDL's pointers; zero is failure, and
    /// <see cref="Error"/> then says why.</remarks>
    internal unsafe interface ISdlGpuApi
    {
        string Error { get; }

        /// <summary>The same without an allocation, until the next call.</summary>
        ReadOnlySpan<byte> ErrorBytes { get; }

        void ClearError();

        /// <summary>Since SDL's start.</summary>
        long Milliseconds { get; }

        /// <summary>SDL_Delay.</summary>
        void Pause(int milliseconds);

        /// <param name="driver">Asked for as an argument that wins over the hint and the variable SDL_GPU_DRIVER, which SDL
        /// would otherwise put first.</param>
        /// <param name="formats">The device can be made if the driver takes one of them.</param>
        bool HasDevice(string driver, SDL_GPUShaderFormat formats);
        IntPtr CreateDevice(string driver, SDL_GPUShaderFormat formats, bool debug);
        void DestroyDevice(IntPtr device);
        string Driver(IntPtr device);

        /// <summary>Null when SDL does not know it.</summary>
        string Adapter(IntPtr device);
        /// <returns>False: the GPU may still work.</returns>
        bool WaitIdle(IntPtr device);
        bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage);
        SDL_GPUShaderFormat ShaderFormats(IntPtr device);

        IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info);

        /// <summary>For Direct3D 12: a target that is cleared to these values fast. Others are allowed, and the debug layer
        /// warns of each.</summary>
        IntPtr CreateTarget(IntPtr device, in SDL_GPUTextureCreateInfo info, in SDL_FColor clear, float clearDepth);
        void ReleaseTexture(IntPtr device, IntPtr texture);
        IntPtr CreateBuffer(IntPtr device, in SDL_GPUBufferCreateInfo info);
        void ReleaseBuffer(IntPtr device, IntPtr buffer);
        IntPtr CreateTransferBuffer(IntPtr device, in SDL_GPUTransferBufferCreateInfo info);
        void ReleaseTransferBuffer(IntPtr device, IntPtr buffer);
        IntPtr CreateSampler(IntPtr device, in SDL_GPUSamplerCreateInfo info);
        void ReleaseSampler(IntPtr device, IntPtr sampler);
        IntPtr CreateShader(IntPtr device, in SDL_GPUShaderCreateInfo info);
        void ReleaseShader(IntPtr device, IntPtr shader);
        IntPtr CreatePipeline(IntPtr device, in SDL_GPUGraphicsPipelineCreateInfo info);
        void ReleasePipeline(IntPtr device, IntPtr pipeline);
        byte* Map(IntPtr device, IntPtr transferBuffer, bool cycle);
        void Unmap(IntPtr device, IntPtr transferBuffer);

        IntPtr AcquireCommands(IntPtr device);
        bool Submit(IntPtr commands);
        IntPtr SubmitWithFence(IntPtr commands);
        bool Cancel(IntPtr commands);
        bool IsDone(IntPtr device, IntPtr fence);
        bool Wait(IntPtr device, IntPtr fence);
        void ReleaseFence(IntPtr device, IntPtr fence);

        // ---- the window ----

        /// <summary>In pixels; zero when SDL does not know it.</summary>
        void WindowSize(IntPtr window, out int width, out int height);

        /// <summary>Neither hidden, minimised nor covered, as far as SDL knows.</summary>
        bool WindowShows(IntPtr window);
        bool ClaimWindow(IntPtr device, IntPtr window);
        void ReleaseWindow(IntPtr device, IntPtr window);
        bool SupportsPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode);

        /// <summary>With SDR colours, which every window has.</summary>
        bool SetPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode);

        /// <summary>SDL_WaitAndAcquireGPUSwapchainTexture.</summary>
        /// <param name="texture">Zero, without an error, when the window shows nothing. SDL's own: never to be released.</param>
        bool AcquireSwapchain(IntPtr commands, IntPtr window, out IntPtr texture, out uint width, out uint height);
        void Blit(IntPtr commands, in SDL_GPUBlitInfo info);

        /// <summary>Of the window's textures. SDL may choose another one when it makes them again.</summary>
        SDL_GPUTextureFormat WindowFormat(IntPtr device, IntPtr window);

        int DisplayCount { get; }
        string DisplayName(int index);

        // ---- recording ----

        IntPtr BeginCopy(IntPtr commands);
        void EndCopy(IntPtr pass);
        void UploadToTexture(IntPtr pass, in SDL_GPUTextureTransferInfo source, in SDL_GPUTextureRegion destination, bool cycle);
        void UploadToBuffer(IntPtr pass, in SDL_GPUTransferBufferLocation source, in SDL_GPUBufferRegion destination, bool cycle);
        void DownloadFromTexture(IntPtr pass, in SDL_GPUTextureRegion source, in SDL_GPUTextureTransferInfo destination);

        /// <param name="depth">Null: none.</param>
        IntPtr BeginRender(IntPtr commands, SDL_GPUColorTargetInfo* colour, SDL_GPUDepthStencilTargetInfo* depth);
        void EndRender(IntPtr pass);
        void BindPipeline(IntPtr pass, IntPtr pipeline);
        void SetViewport(IntPtr pass, in SDL_GPUViewport viewport);
        void SetScissor(IntPtr pass, in SDL_Rect rect);
        void SetStencilReference(IntPtr pass, byte reference);
        void BindVertexBuffers(IntPtr pass, uint first, SDL_GPUBufferBinding* bindings, uint count);

        /// <summary>16-bit indices.</summary>
        void BindIndexBuffer(IntPtr pass, in SDL_GPUBufferBinding binding);
        void BindPixelTextures(IntPtr pass, uint first, SDL_GPUTextureSamplerBinding* bindings, uint count);

        /// <summary>Slot 0 of the stage, for the draws after it in the command buffer, in every pass.</summary>
        void PushVertexUniforms(IntPtr commands, void* data, uint size);
        void PushPixelUniforms(IntPtr commands, void* data, uint size);
        void DrawIndexed(IntPtr pass, uint indices, uint firstIndex);
        void Draw(IntPtr pass, uint vertices, uint instances, uint firstInstance);
    }

    internal sealed unsafe class SdlGpuApi : ISdlGpuApi
    {
        public string Error => SDL_GetError();

        public ReadOnlySpan<byte> ErrorBytes => MemoryMarshal.CreateReadOnlySpanFromNullTerminated(SdlNative.SDL_GetErrorBytes());
        public void ClearError() => SDL_ClearError();
        public long Milliseconds => (long)SDL_GetTicks();
        public void Pause(int milliseconds) => SDL_Delay((uint)milliseconds);

        public bool HasDevice(string driver, SDL_GPUShaderFormat formats) =>
            WithDriver(driver, formats, false, static properties => SDL_GPUSupportsProperties(properties) ? 1 : IntPtr.Zero) != IntPtr.Zero;

        private const int Gpu = (int)SDL_LogCategory.SDL_LOG_CATEGORY_GPU;
        private SDL_LogPriority _priority; // before our device

        public IntPtr CreateDevice(string driver, SDL_GPUShaderFormat formats, bool debug)
        {
            // as FNA3D: the log then names the driver and the adapter
            _priority = SDL_GetLogPriority(Gpu);
            SDL_SetLogPriority(Gpu, debug ? SDL_LogPriority.SDL_LOG_PRIORITY_DEBUG : SDL_LogPriority.SDL_LOG_PRIORITY_INFO);
            IntPtr device = WithDriver(driver, formats, debug, SDL_CreateGPUDeviceWithProperties);

            if (device == IntPtr.Zero)
            {
                SDL_SetLogPriority(Gpu, _priority); // another backend starts
            }

            return device;
        }

        // The hint wins over the property (SDL_gpu.c, SDL_GPUSelectBackend), and FNA's path sets it. So it is ours for this call.
        private static IntPtr WithDriver(string driver, SDL_GPUShaderFormat formats, bool debug, Func<uint, IntPtr> use)
        {
            const string Hint = "SDL_GPU_DRIVER";
            string old = SDL_GetHint(Hint);
            uint properties = Properties(driver, formats, debug);
            SDL_SetHintWithPriority(Hint, driver, SDL_HintPriority.SDL_HINT_OVERRIDE);

            try
            {
                return use(properties);
            }
            finally
            {
                string error = SDL_GetError(); // SDL's reason for a refusal
                SDL_DestroyProperties(properties);
                SDL_ResetHint(Hint); // back to the variable

                // With the variable set only an override could have given another value, as FNA3D's does, and only one goes past it.
                if (old != null && SDL_GetHint(Hint) != old && !SDL_SetHint(Hint, old))
                {
                    SDL_SetHintWithPriority(Hint, old, SDL_HintPriority.SDL_HINT_OVERRIDE);
                }

                SDL_SetError(error.Replace("%", "%%")); // a format string
            }
        }

        // What FNA3D's SDL_GPU driver asks for (SDLGPU_INTERNAL_FillProperties), with our shaders, but for its Agility SDK
        // (d3d12.agility_sdk_path: FNA3D_SDL_AGILITY_SDK_PATH or ".\\D3D12\\"; d3d12.agility_sdk_version: 619). Not set here, so
        // Direct3D 12 is the one of Windows; we ship no such folder.
        private static uint Properties(string driver, SDL_GPUShaderFormat formats, bool debug)
        {
            uint properties = SDL_CreateProperties();
            SDL_SetStringProperty(properties, "SDL.gpu.device.create.name", driver);
            Set("debugmode", debug);
            Set("preferlowpower", SDL_GetHintBoolean("FNA3D_PREFER_LOW_POWER", false)); // the user's switch keeps its name
            Set("shaders.spirv", (formats & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV) != 0);
            Set("shaders.dxil", (formats & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL) != 0);
            Set("shaders.dxbc", (formats & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC) != 0);
            Set("shaders.msl", (formats & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL) != 0);
            Set("feature.clip_distance", false);
            Set("feature.depth_clamping", false);
            Set("feature.indirect_draw_first_instance", false);
            Set("d3d12.allowtier1resourcebinding", true);
            Set("vulkan.requirehardwareacceleration", true);
            Set("metal.allowmacfamily1", true);

            return properties;

            void Set(string name, bool value) => SDL_SetBooleanProperty(properties, "SDL.gpu.device.create." + name, value);
        }

        public void DestroyDevice(IntPtr device)
        {
            SDL_DestroyGPUDevice(device);
            SDL_SetLogPriority(Gpu, _priority); // a window can refuse a device that was made, and another backend starts
        }

        public string Driver(IntPtr device) => SDL_GetGPUDeviceDriver(device);

        public string Adapter(IntPtr device)
        {
            uint properties = SDL_GetGPUDeviceProperties(device);

            return properties == 0 ? null : SDL_GetStringProperty(properties, "SDL.gpu.device.name", null);
        }

        public void WindowSize(IntPtr window, out int width, out int height) => SDL_GetWindowSizeInPixels(window, out width, out height);
        public bool WindowShows(IntPtr window) => (SDL_GetWindowFlags(window) & (SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL_WindowFlags.SDL_WINDOW_MINIMIZED | SDL_WindowFlags.SDL_WINDOW_OCCLUDED)) == 0;

        public bool WaitIdle(IntPtr device) => SDL_WaitForGPUIdle(device);

        public bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage) =>
            SDL_GPUTextureSupportsFormat(device, format, SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, usage);

        /// <summary>For the tests: SDL names DXIL wherever the chip has it, also when only DXBC was asked for.</summary>
        internal SDL_GPUShaderFormat Shaders { get; init; } = ~(SDL_GPUShaderFormat)0;

        public SDL_GPUShaderFormat ShaderFormats(IntPtr device) => SDL_GetGPUShaderFormats(device) & Shaders;

        public IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info) => SdlNative.SDL_CreateGPUTexture(device, info);

        public IntPtr CreateTarget(IntPtr device, in SDL_GPUTextureCreateInfo info, in SDL_FColor clear, float clearDepth)
        {
            SDL_GPUTextureCreateInfo with = info;
            with.props = SDL_CreateProperties(); // zero without memory: then without the values
            SDL_SetFloatProperty(with.props, SDL_PROP_GPU_TEXTURE_CREATE_D3D12_CLEAR_R_FLOAT, clear.r);
            SDL_SetFloatProperty(with.props, SDL_PROP_GPU_TEXTURE_CREATE_D3D12_CLEAR_G_FLOAT, clear.g);
            SDL_SetFloatProperty(with.props, SDL_PROP_GPU_TEXTURE_CREATE_D3D12_CLEAR_B_FLOAT, clear.b);
            SDL_SetFloatProperty(with.props, SDL_PROP_GPU_TEXTURE_CREATE_D3D12_CLEAR_A_FLOAT, clear.a);
            SDL_SetFloatProperty(with.props, SDL_PROP_GPU_TEXTURE_CREATE_D3D12_CLEAR_DEPTH_FLOAT, clearDepth);
            IntPtr texture = SdlNative.SDL_CreateGPUTexture(device, with);
            SDL_DestroyProperties(with.props);

            return texture;
        }

        public void ReleaseTexture(IntPtr device, IntPtr texture) => SDL_ReleaseGPUTexture(device, texture);
        public IntPtr CreateBuffer(IntPtr device, in SDL_GPUBufferCreateInfo info) => SdlNative.SDL_CreateGPUBuffer(device, info);
        public void ReleaseBuffer(IntPtr device, IntPtr buffer) => SDL_ReleaseGPUBuffer(device, buffer);
        public IntPtr CreateTransferBuffer(IntPtr device, in SDL_GPUTransferBufferCreateInfo info) => SdlNative.SDL_CreateGPUTransferBuffer(device, info);
        public void ReleaseTransferBuffer(IntPtr device, IntPtr buffer) => SDL_ReleaseGPUTransferBuffer(device, buffer);
        public IntPtr CreateSampler(IntPtr device, in SDL_GPUSamplerCreateInfo info) => SdlNative.SDL_CreateGPUSampler(device, info);
        public void ReleaseSampler(IntPtr device, IntPtr sampler) => SDL_ReleaseGPUSampler(device, sampler);
        public IntPtr CreateShader(IntPtr device, in SDL_GPUShaderCreateInfo info) => SdlNative.SDL_CreateGPUShader(device, info);
        public void ReleaseShader(IntPtr device, IntPtr shader) => SDL_ReleaseGPUShader(device, shader);
        public IntPtr CreatePipeline(IntPtr device, in SDL_GPUGraphicsPipelineCreateInfo info) => SdlNative.SDL_CreateGPUGraphicsPipeline(device, info);
        public void ReleasePipeline(IntPtr device, IntPtr pipeline) => SDL_ReleaseGPUGraphicsPipeline(device, pipeline);
        public byte* Map(IntPtr device, IntPtr transferBuffer, bool cycle) => (byte*)SDL_MapGPUTransferBuffer(device, transferBuffer, cycle);
        public void Unmap(IntPtr device, IntPtr transferBuffer) => SDL_UnmapGPUTransferBuffer(device, transferBuffer);

        public IntPtr AcquireCommands(IntPtr device) => SDL_AcquireGPUCommandBuffer(device);
        public bool Submit(IntPtr commands) => SDL_SubmitGPUCommandBuffer(commands);
        public IntPtr SubmitWithFence(IntPtr commands) => SDL_SubmitGPUCommandBufferAndAcquireFence(commands);
        public bool Cancel(IntPtr commands) => SDL_CancelGPUCommandBuffer(commands);
        public bool IsDone(IntPtr device, IntPtr fence) => SDL_QueryGPUFence(device, fence);
        public bool Wait(IntPtr device, IntPtr fence) => SdlNative.SDL_WaitForGPUFences(device, true, new Span<IntPtr>(ref fence), 1);
        public void ReleaseFence(IntPtr device, IntPtr fence) => SDL_ReleaseGPUFence(device, fence);

        public bool ClaimWindow(IntPtr device, IntPtr window) => SDL_ClaimWindowForGPUDevice(device, window);
        public void ReleaseWindow(IntPtr device, IntPtr window) => SDL_ReleaseWindowFromGPUDevice(device, window);
        public bool SupportsPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode) => SDL_WindowSupportsGPUPresentMode(device, window, mode);

        public bool SetPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode) =>
            SDL_SetGPUSwapchainParameters(device, window, SDL_GPUSwapchainComposition.SDL_GPU_SWAPCHAINCOMPOSITION_SDR, mode);

        public bool AcquireSwapchain(IntPtr commands, IntPtr window, out IntPtr texture, out uint width, out uint height) =>
            SDL_WaitAndAcquireGPUSwapchainTexture(commands, window, out texture, out width, out height);

        public void Blit(IntPtr commands, in SDL_GPUBlitInfo info) => SdlNative.SDL_BlitGPUTexture(commands, info);
        public SDL_GPUTextureFormat WindowFormat(IntPtr device, IntPtr window) => SDL_GetGPUSwapchainTextureFormat(device, window);

        public int DisplayCount
        {
            get
            {
                SDL_free(SDL_GetDisplays(out int count));

                return count;
            }
        }

        public string DisplayName(int index)
        {
            IntPtr list = SDL_GetDisplays(out int count);

            try
            {
                return index >= 0 && index < count ? SDL_GetDisplayName(((uint*)list)[index]) : null;
            }
            finally
            {
                SDL_free(list);
            }
        }

        public IntPtr BeginCopy(IntPtr commands) => SDL_BeginGPUCopyPass(commands);
        public void EndCopy(IntPtr pass) => SDL_EndGPUCopyPass(pass);

        public void UploadToTexture(IntPtr pass, in SDL_GPUTextureTransferInfo source, in SDL_GPUTextureRegion destination, bool cycle) =>
            SdlNative.SDL_UploadToGPUTexture(pass, source, destination, cycle);

        public void UploadToBuffer(IntPtr pass, in SDL_GPUTransferBufferLocation source, in SDL_GPUBufferRegion destination, bool cycle) =>
            SdlNative.SDL_UploadToGPUBuffer(pass, source, destination, cycle);

        public void DownloadFromTexture(IntPtr pass, in SDL_GPUTextureRegion source, in SDL_GPUTextureTransferInfo destination) =>
            SdlNative.SDL_DownloadFromGPUTexture(pass, source, destination);

        public IntPtr BeginRender(IntPtr commands, SDL_GPUColorTargetInfo* colour, SDL_GPUDepthStencilTargetInfo* depth) =>
            SdlNative.SDL_BeginGPURenderPass(commands, colour, 1, depth);

        public void EndRender(IntPtr pass) => SDL_EndGPURenderPass(pass);

        public void BindPipeline(IntPtr pass, IntPtr pipeline) => SDL_BindGPUGraphicsPipeline(pass, pipeline);
        public void SetViewport(IntPtr pass, in SDL_GPUViewport viewport) => SdlNative.SDL_SetGPUViewport(pass, viewport);
        public void SetScissor(IntPtr pass, in SDL_Rect rect) => SdlNative.SDL_SetGPUScissor(pass, rect);
        public void SetStencilReference(IntPtr pass, byte reference) => SDL_SetGPUStencilReference(pass, reference);

        public void BindVertexBuffers(IntPtr pass, uint first, SDL_GPUBufferBinding* bindings, uint count) =>
            SdlNative.SDL_BindGPUVertexBuffers(pass, first, new Span<SDL_GPUBufferBinding>(bindings, (int)count), count);

        public void BindIndexBuffer(IntPtr pass, in SDL_GPUBufferBinding binding) =>
            SdlNative.SDL_BindGPUIndexBuffer(pass, binding, SDL_GPUIndexElementSize.SDL_GPU_INDEXELEMENTSIZE_16BIT);

        public void BindPixelTextures(IntPtr pass, uint first, SDL_GPUTextureSamplerBinding* bindings, uint count) =>
            SdlNative.SDL_BindGPUFragmentSamplers(pass, first, new Span<SDL_GPUTextureSamplerBinding>(bindings, (int)count), count);

        public void PushVertexUniforms(IntPtr commands, void* data, uint size) => SDL_PushGPUVertexUniformData(commands, 0, (IntPtr)data, size);
        public void PushPixelUniforms(IntPtr commands, void* data, uint size) => SDL_PushGPUFragmentUniformData(commands, 0, (IntPtr)data, size);
        public void DrawIndexed(IntPtr pass, uint indices, uint firstIndex) => SDL_DrawGPUIndexedPrimitives(pass, indices, 1, firstIndex, 0, 0);
        public void Draw(IntPtr pass, uint vertices, uint instances, uint firstInstance) => SDL_DrawGPUPrimitives(pass, vertices, instances, 0, firstInstance);
    }
}
