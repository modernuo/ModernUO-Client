// SPDX-License-Identifier: BSD-2-Clause

using System;
using SDL3;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>
    /// The functions of SDL_GPU that the backend calls, so that the tests can run it without a graphics driver. A call through
    /// this costs nothing in a release: the client has one class that implements it, and NativeAOT then calls that directly.
    /// Under the JIT with DOTNET_TieredCompilation=0 it costs about 1 ns.
    /// </summary>
    /// <remarks>Each does what the SDL function of that name does. Handles are SDL's pointers; zero is failure, and
    /// <see cref="Error"/> then says why.</remarks>
    internal unsafe interface ISdlGpuApi
    {
        string Error { get; }

        string Driver(IntPtr device);
        bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage);
        SDL_GPUShaderFormat ShaderFormats(IntPtr device);

        IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info);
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
        void Cancel(IntPtr commands);
        bool IsDone(IntPtr device, IntPtr fence);
        bool Wait(IntPtr device, IntPtr fence);
        void ReleaseFence(IntPtr device, IntPtr fence);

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

        public string Driver(IntPtr device) => SDL_GetGPUDeviceDriver(device);

        public bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage) =>
            SDL_GPUTextureSupportsFormat(device, format, SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, usage);

        public SDL_GPUShaderFormat ShaderFormats(IntPtr device) => SDL_GetGPUShaderFormats(device);

        public IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info) => SdlNative.SDL_CreateGPUTexture(device, info);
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
        public void Cancel(IntPtr commands) => SDL_CancelGPUCommandBuffer(commands);
        public bool IsDone(IntPtr device, IntPtr fence) => SDL_QueryGPUFence(device, fence);
        public bool Wait(IntPtr device, IntPtr fence) => SdlNative.SDL_WaitForGPUFences(device, true, new Span<IntPtr>(ref fence), 1);
        public void ReleaseFence(IntPtr device, IntPtr fence) => SDL_ReleaseGPUFence(device, fence);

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
