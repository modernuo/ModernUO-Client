// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Graphics.SdlGpu;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>SDL, with a texture of its own in place of the window's, which SDL lets nobody read. So the pixels of a frame can
    /// be compared on every driver, also of a hidden window.</summary>
    internal sealed unsafe class ReadableWindowApi : ISdlGpuApi
    {
        private readonly SdlGpuApi _sdl = new();
        private readonly SDL_GPUTextureFormat _format;
        private readonly uint _width, _height;
        private IntPtr _device;

        public ReadableWindowApi(SDL_GPUTextureFormat format, int width, int height) => (_format, _width, _height) = (format, (uint)width, (uint)height);

        public IntPtr Texture { get; private set; }

        public IntPtr CreateDevice(string driver, SDL_GPUShaderFormat formats, bool debug) => _device = _sdl.CreateDevice(driver, formats, debug);

        public SDL_GPUTextureFormat WindowFormat(IntPtr device, IntPtr window) => _format;

        public bool AcquireSwapchain(IntPtr commands, IntPtr window, out IntPtr texture, out uint width, out uint height)
        {
            if (Texture == IntPtr.Zero)
            {
                Texture = _sdl.CreateTexture(_device, new SDL_GPUTextureCreateInfo
                {
                    type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, format = _format, width = _width, height = _height, layer_count_or_depth = 1, num_levels = 1,
                    usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER
                });
                Assert.True(Texture != IntPtr.Zero, _sdl.Error);
            }

            (texture, width, height) = (Texture, _width, _height);

            return true;
        }

        public void DestroyDevice(IntPtr device)
        {
            if (Texture != IntPtr.Zero) _sdl.ReleaseTexture(device, Texture);
            _sdl.DestroyDevice(device);
        }

        public string Error => _sdl.Error;
        public ReadOnlySpan<byte> ErrorBytes => _sdl.ErrorBytes;
        public long Milliseconds => _sdl.Milliseconds;
        public void Pause(int milliseconds) => _sdl.Pause(milliseconds);
        public void ClearError() => _sdl.ClearError();
        public bool HasDevice(string driver, SDL_GPUShaderFormat formats) => _sdl.HasDevice(driver, formats);
        public string Driver(IntPtr device) => _sdl.Driver(device);
        public string Adapter(IntPtr device) => _sdl.Adapter(device);
        public bool WaitIdle(IntPtr device) => _sdl.WaitIdle(device);
        public bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage) => _sdl.Supports(device, format, usage);
        public SDL_GPUShaderFormat ShaderFormats(IntPtr device) => _sdl.ShaderFormats(device);
        public IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info) => _sdl.CreateTexture(device, in info);
        public IntPtr CreateTarget(IntPtr device, in SDL_GPUTextureCreateInfo info, in SDL_FColor clear, float clearDepth) => _sdl.CreateTarget(device, in info, in clear, clearDepth);
        public void ReleaseTexture(IntPtr device, IntPtr texture) => _sdl.ReleaseTexture(device, texture);
        public IntPtr CreateBuffer(IntPtr device, in SDL_GPUBufferCreateInfo info) => _sdl.CreateBuffer(device, in info);
        public void ReleaseBuffer(IntPtr device, IntPtr buffer) => _sdl.ReleaseBuffer(device, buffer);
        public IntPtr CreateTransferBuffer(IntPtr device, in SDL_GPUTransferBufferCreateInfo info) => _sdl.CreateTransferBuffer(device, in info);
        public void ReleaseTransferBuffer(IntPtr device, IntPtr buffer) => _sdl.ReleaseTransferBuffer(device, buffer);
        public IntPtr CreateSampler(IntPtr device, in SDL_GPUSamplerCreateInfo info) => _sdl.CreateSampler(device, in info);
        public void ReleaseSampler(IntPtr device, IntPtr sampler) => _sdl.ReleaseSampler(device, sampler);
        public IntPtr CreateShader(IntPtr device, in SDL_GPUShaderCreateInfo info) => _sdl.CreateShader(device, in info);
        public void ReleaseShader(IntPtr device, IntPtr shader) => _sdl.ReleaseShader(device, shader);
        public IntPtr CreatePipeline(IntPtr device, in SDL_GPUGraphicsPipelineCreateInfo info) => _sdl.CreatePipeline(device, in info);
        public void ReleasePipeline(IntPtr device, IntPtr pipeline) => _sdl.ReleasePipeline(device, pipeline);
        public byte* Map(IntPtr device, IntPtr transferBuffer, bool cycle) => _sdl.Map(device, transferBuffer, cycle);
        public void Unmap(IntPtr device, IntPtr transferBuffer) => _sdl.Unmap(device, transferBuffer);
        public IntPtr AcquireCommands(IntPtr device) => _sdl.AcquireCommands(device);
        public bool Submit(IntPtr commands) => _sdl.Submit(commands);
        public IntPtr SubmitWithFence(IntPtr commands) => _sdl.SubmitWithFence(commands);
        public void Cancel(IntPtr commands) => _sdl.Cancel(commands);
        public bool IsDone(IntPtr device, IntPtr fence) => _sdl.IsDone(device, fence);
        public bool Wait(IntPtr device, IntPtr fence) => _sdl.Wait(device, fence);
        public void ReleaseFence(IntPtr device, IntPtr fence) => _sdl.ReleaseFence(device, fence);
        public void WindowSize(IntPtr window, out int width, out int height) => _sdl.WindowSize(window, out width, out height);
        public bool WindowShows(IntPtr window) => _sdl.WindowShows(window);
        public bool ClaimWindow(IntPtr device, IntPtr window) => _sdl.ClaimWindow(device, window);
        public void ReleaseWindow(IntPtr device, IntPtr window) => _sdl.ReleaseWindow(device, window);
        public bool SupportsPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode) => _sdl.SupportsPresentMode(device, window, mode);
        public bool SetPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode) => _sdl.SetPresentMode(device, window, mode);
        public void Blit(IntPtr commands, in SDL_GPUBlitInfo info) => _sdl.Blit(commands, in info);
        public int DisplayCount => _sdl.DisplayCount;
        public string DisplayName(int index) => _sdl.DisplayName(index);
        public IntPtr BeginCopy(IntPtr commands) => _sdl.BeginCopy(commands);
        public void EndCopy(IntPtr pass) => _sdl.EndCopy(pass);
        public void UploadToTexture(IntPtr pass, in SDL_GPUTextureTransferInfo source, in SDL_GPUTextureRegion destination, bool cycle) => _sdl.UploadToTexture(pass, in source, in destination, cycle);
        public void UploadToBuffer(IntPtr pass, in SDL_GPUTransferBufferLocation source, in SDL_GPUBufferRegion destination, bool cycle) => _sdl.UploadToBuffer(pass, in source, in destination, cycle);
        public void DownloadFromTexture(IntPtr pass, in SDL_GPUTextureRegion source, in SDL_GPUTextureTransferInfo destination) => _sdl.DownloadFromTexture(pass, in source, in destination);
        public IntPtr BeginRender(IntPtr commands, SDL_GPUColorTargetInfo* colour, SDL_GPUDepthStencilTargetInfo* depth) => _sdl.BeginRender(commands, colour, depth);
        public void EndRender(IntPtr pass) => _sdl.EndRender(pass);
        public void BindPipeline(IntPtr pass, IntPtr pipeline) => _sdl.BindPipeline(pass, pipeline);
        public void SetViewport(IntPtr pass, in SDL_GPUViewport viewport) => _sdl.SetViewport(pass, in viewport);
        public void SetScissor(IntPtr pass, in SDL_Rect rect) => _sdl.SetScissor(pass, in rect);
        public void SetStencilReference(IntPtr pass, byte reference) => _sdl.SetStencilReference(pass, reference);
        public void BindVertexBuffers(IntPtr pass, uint first, SDL_GPUBufferBinding* bindings, uint count) => _sdl.BindVertexBuffers(pass, first, bindings, count);
        public void BindIndexBuffer(IntPtr pass, in SDL_GPUBufferBinding binding) => _sdl.BindIndexBuffer(pass, in binding);
        public void BindPixelTextures(IntPtr pass, uint first, SDL_GPUTextureSamplerBinding* bindings, uint count) => _sdl.BindPixelTextures(pass, first, bindings, count);
        public void PushVertexUniforms(IntPtr commands, void* data, uint size) => _sdl.PushVertexUniforms(commands, data, size);
        public void PushPixelUniforms(IntPtr commands, void* data, uint size) => _sdl.PushPixelUniforms(commands, data, size);
        public void DrawIndexed(IntPtr pass, uint indices, uint firstIndex) => _sdl.DrawIndexed(pass, indices, firstIndex);
        public void Draw(IntPtr pass, uint vertices, uint instances, uint firstInstance) => _sdl.Draw(pass, vertices, instances, firstInstance);
    }
}
