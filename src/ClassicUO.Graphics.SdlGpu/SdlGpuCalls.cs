// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Text;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>
    /// The one way from the backend to SDL_GPU, and the one place that knows that the device is lost. SDL_GPU does not say so,
    /// its functions just fail. Work that it refuses is a loss at once, whatever the text (<see cref="Must(bool, string)"/>):
    /// what was lost with it is not repaired. A thing that cannot be made, or a window that gives no texture, is one only if the
    /// text names it (<see cref="Failed"/>). From then on no call reaches SDL_GPU: it does nothing and gives zero or false, as a
    /// failure does. So whatever was under way, a wait in the middle of an upload or the end of the device, stops before its next
    /// native call, and the callers need no check of their own for that.
    /// </summary>
    /// <remarks>What asks SDL about the window, the displays or the time goes on after a loss: it is not SDL_GPU.</remarks>
    internal sealed unsafe class SdlGpuCalls
    {
        private readonly ISdlGpuApi _api;

        public SdlGpuCalls(ISdlGpuApi api) => _api = api;

        // ---- the loss ----

        public bool IsLost { get; private set; }

        /// <summary>Null, or why the device counts as lost.</summary>
        public string LostReason { get; private set; }

        /// <summary>Told once of the loss, when no call is made any more.</summary>
        public Action Losing { get; set; }

        /// <summary>From here on no function of SDL_GPU is called, also none that releases: on a lost device one may wait for
        /// good.</summary>
        /// <param name="named">False: SDL refused something, and its text names no loss. <see cref="LetGo"/> asks.</param>
        public void Lose(string reason, bool named = true)
        {
            if (!IsLost)
            {
                IsLost = true;
                _named = named;
                LostReason = string.IsNullOrEmpty(reason) ? "SDL gives no reason" : reason;
                Losing?.Invoke();
            }
        }

        /// <summary>After a native call that may fail on a good device: it is a loss if SDL's text names one.</summary>
        /// <returns><see cref="IsLost"/>.</returns>
        public bool Failed()
        {
            if (!IsLost && NamesLoss(_api.ErrorBytes))
            {
                Lose(_api.Error);
            }

            return IsLost;
        }

        /// <summary>SDL's text names a lost device. Vulkan's errors are in it by name. Direct3D 12's are Windows' own texts, in the
        /// language of the user, and only the code after them can be known: DXGI_ERROR_DEVICE_REMOVED, _HUNG, _RESET and
        /// DRIVER_INTERNAL_ERROR.</summary>
        internal static bool NamesLoss(ReadOnlySpan<byte> error) => Has(error, "DEVICE_LOST"u8) || Has(error, "0x887A0005"u8) || Has(error, "0x887A0006"u8)
            || Has(error, "0x887A0007"u8) || Has(error, "0x887A0020"u8);

        private static bool Has(ReadOnlySpan<byte> text, ReadOnlySpan<byte> name)
        {
            for (int i = 0; i <= text.Length - name.Length; i++)
            {
                if ((text[i] | 0x20) == (name[0] | 0x20) && Ascii.EqualsIgnoreCase(text.Slice(i, name.Length), name))
                {
                    return true;
                }
            }

            return false;
        }

        // work that must not fail
        private bool Must(bool result, string what)
        {
            if (!result)
            {
                Lose($"{what} failed: {(_api.Error is { Length: > 0 } error ? error : "SDL gives no reason")}", NamesLoss(_api.ErrorBytes));
            }

            return result;
        }

        private IntPtr Must(IntPtr result, string what)
        {
            Must(result != IntPtr.Zero, what);

            return result;
        }

        // after a call that tells a failure by its text alone, with ClearError before it
        private void MustBeSilent(string what) => Must(_api.ErrorBytes.IsEmpty, what);

        // what may fail
        private bool Good(bool result)
        {
            if (!result)
            {
                Failed();
            }

            return result;
        }

        private IntPtr Good(IntPtr result)
        {
            if (result == IntPtr.Zero)
            {
                Failed();
            }

            return result;
        }

        // ---- a start that is given up ----

        // What was made and not released, the oldest first: the device, the claim of the window, and so on. Null from the end of
        // the start on (EndStart): another backend cannot start any more.
        private List<(IntPtr Handle, Kind Kind)> _made = new();
        private bool _named;

        private enum Kind { Device, Window, Texture, Buffer, TransferBuffer, Sampler, Shader, Pipeline, Commands, CopyPass, RenderPass, Fence }

        private IntPtr Made(IntPtr handle, Kind kind)
        {
            if (handle != IntPtr.Zero)
            {
                _made?.Add((handle, kind));
            }

            return handle;
        }

        private IntPtr Gone(IntPtr handle)
        {
            for (int i = (_made?.Count ?? 0) - 1; i >= 0; i--)
            {
                if (_made[i].Handle == handle)
                {
                    _made.RemoveAt(i);

                    break;
                }
            }

            return handle;
        }

        /// <summary>The start is over: nothing is let go any more.</summary>
        public void EndStart() => _made = null;

        /// <summary>For the end of a backend that lost its device while it started: releases all that is left, up to the device, so
        /// that the next one finds the window and the memory free. Only if no text named the loss: SDL refused something, and the
        /// device still does the rest. It ends at the first failure, named or not.</summary>
        /// <returns>False: something failed, or nothing was to be tried. The device stays, and the window is not to be destroyed.
        /// </returns>
        public bool LetGo()
        {
            if (_made == null || _named)
            {
                return false;
            }

            if (_made.Count != 0)
            {
                IntPtr device = _made[0].Handle;

                if (!_api.WaitIdle(device))
                {
                    return false;
                }

                for (int i = _made.Count - 1; i >= 0; i--)
                {
                    if (!Release(device, _made[i].Handle, _made[i].Kind))
                    {
                        return false;
                    }
                }

                _made.Clear();
            }

            return true;
        }

        // false: SDL failed, which only these two releases can tell
        private bool Release(IntPtr device, IntPtr made, Kind kind)
        {
            switch (kind)
            {
                case Kind.Device: _api.DestroyDevice(made); break;
                case Kind.Window:
                    _api.ClearError();
                    _api.ReleaseWindow(device, made);

                    return _api.ErrorBytes.IsEmpty; // SDL waits for the GPU in it
                case Kind.Texture: _api.ReleaseTexture(device, made); break;
                case Kind.Buffer: _api.ReleaseBuffer(device, made); break;
                case Kind.TransferBuffer: _api.ReleaseTransferBuffer(device, made); break;
                case Kind.Sampler: _api.ReleaseSampler(device, made); break;
                case Kind.Shader: _api.ReleaseShader(device, made); break;
                case Kind.Pipeline: _api.ReleasePipeline(device, made); break;
                case Kind.Commands: return _api.Cancel(made);
                case Kind.CopyPass: _api.EndCopy(made); break;
                case Kind.RenderPass: _api.EndRender(made); break;
                case Kind.Fence: _api.ReleaseFence(device, made); break;
            }

            return true;
        }

        // ---- SDL itself ----

        public string Error => _api.Error;
        public void ClearError() => _api.ClearError();
        public long Milliseconds => _api.Milliseconds;
        public void Pause(int milliseconds) => _api.Pause(milliseconds);
        public void WindowSize(IntPtr window, out int width, out int height) => _api.WindowSize(window, out width, out height);
        public bool WindowShows(IntPtr window) => _api.WindowShows(window);
        public int DisplayCount => _api.DisplayCount;
        public string DisplayName(int index) => _api.DisplayName(index);

        // ---- the device ----

        public IntPtr CreateDevice(string driver, SDL_GPUShaderFormat formats, bool debug) => IsLost ? IntPtr.Zero : Made(Good(_api.CreateDevice(driver, formats, debug)), Kind.Device);

        public void DestroyDevice(IntPtr device)
        {
            if (!IsLost)
            {
                _api.DestroyDevice(Gone(device));
            }
        }

        public string Driver(IntPtr device) => IsLost ? null : _api.Driver(device);
        public string Adapter(IntPtr device) => IsLost ? null : _api.Adapter(device);
        public bool WaitIdle(IntPtr device) => !IsLost && Must(_api.WaitIdle(device), "the wait for the GPU");
        public bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage) => !IsLost && _api.Supports(device, format, usage);
        public SDL_GPUShaderFormat ShaderFormats(IntPtr device) => IsLost ? default : _api.ShaderFormats(device);

        // ---- resources ----

        public IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info) => IsLost ? IntPtr.Zero : Made(Good(_api.CreateTexture(device, info)), Kind.Texture);

        public IntPtr CreateTarget(IntPtr device, in SDL_GPUTextureCreateInfo info, in SDL_FColor clear, float clearDepth) =>
            IsLost ? IntPtr.Zero : Made(Good(_api.CreateTarget(device, info, clear, clearDepth)), Kind.Texture);

        public void ReleaseTexture(IntPtr device, IntPtr texture)
        {
            if (!IsLost)
            {
                _api.ReleaseTexture(device, Gone(texture));
            }
        }

        public IntPtr CreateBuffer(IntPtr device, in SDL_GPUBufferCreateInfo info) => IsLost ? IntPtr.Zero : Made(Good(_api.CreateBuffer(device, info)), Kind.Buffer);

        public void ReleaseBuffer(IntPtr device, IntPtr buffer)
        {
            if (!IsLost)
            {
                _api.ReleaseBuffer(device, Gone(buffer));
            }
        }

        public IntPtr CreateTransferBuffer(IntPtr device, in SDL_GPUTransferBufferCreateInfo info) => IsLost ? IntPtr.Zero : Made(Good(_api.CreateTransferBuffer(device, info)), Kind.TransferBuffer);

        public void ReleaseTransferBuffer(IntPtr device, IntPtr buffer)
        {
            if (!IsLost)
            {
                _api.ReleaseTransferBuffer(device, Gone(buffer));
            }
        }

        public IntPtr CreateSampler(IntPtr device, in SDL_GPUSamplerCreateInfo info) => IsLost ? IntPtr.Zero : Made(Good(_api.CreateSampler(device, info)), Kind.Sampler);

        public void ReleaseSampler(IntPtr device, IntPtr sampler)
        {
            if (!IsLost)
            {
                _api.ReleaseSampler(device, Gone(sampler));
            }
        }

        public IntPtr CreateShader(IntPtr device, in SDL_GPUShaderCreateInfo info) => IsLost ? IntPtr.Zero : Made(Good(_api.CreateShader(device, info)), Kind.Shader);

        public void ReleaseShader(IntPtr device, IntPtr shader)
        {
            if (!IsLost)
            {
                _api.ReleaseShader(device, Gone(shader));
            }
        }

        public IntPtr CreatePipeline(IntPtr device, in SDL_GPUGraphicsPipelineCreateInfo info) => IsLost ? IntPtr.Zero : Made(Good(_api.CreatePipeline(device, info)), Kind.Pipeline);

        public void ReleasePipeline(IntPtr device, IntPtr pipeline)
        {
            if (!IsLost)
            {
                _api.ReleasePipeline(device, Gone(pipeline));
            }
        }

        public byte* Map(IntPtr device, IntPtr transferBuffer, bool cycle) => IsLost ? null : (byte*)Must((IntPtr)_api.Map(device, transferBuffer, cycle), "a map");

        public void Unmap(IntPtr device, IntPtr transferBuffer)
        {
            if (!IsLost)
            {
                _api.Unmap(device, transferBuffer);
            }
        }

        // ---- command buffers and fences ----

        public IntPtr AcquireCommands(IntPtr device) => IsLost ? IntPtr.Zero : Made(Must(_api.AcquireCommands(device), "a command buffer"), Kind.Commands);
        public bool Submit(IntPtr commands) => !IsLost && Must(_api.Submit(Gone(commands)), "a submit");
        public IntPtr SubmitWithFence(IntPtr commands) => IsLost ? IntPtr.Zero : Made(Must(_api.SubmitWithFence(Gone(commands)), "a submit"), Kind.Fence);

        public void Cancel(IntPtr commands)
        {
            if (!IsLost)
            {
                Must(_api.Cancel(Gone(commands)), "a cancel");
            }
        }

        /// <summary>SDL answers "not done" to a question that failed too, and tells that by its text alone.</summary>
        public bool IsDone(IntPtr device, IntPtr fence)
        {
            if (IsLost)
            {
                return false;
            }

            _api.ClearError();

            if (_api.IsDone(device, fence))
            {
                return true;
            }

            MustBeSilent("a question for a fence");

            return false;
        }

        public bool Wait(IntPtr device, IntPtr fence) => !IsLost && Must(_api.Wait(device, fence), "the wait for a fence");

        public void ReleaseFence(IntPtr device, IntPtr fence)
        {
            if (!IsLost)
            {
                _api.ReleaseFence(device, Gone(fence));
            }
        }

        // ---- the window ----

        public bool ClaimWindow(IntPtr device, IntPtr window)
        {
            if (IsLost || !Good(_api.ClaimWindow(device, window)))
            {
                return false;
            }

            Made(window, Kind.Window);

            return true;
        }

        /// <summary>SDL waits for the GPU in it, and tells a failure of that by its text alone.</summary>
        public void ReleaseWindow(IntPtr device, IntPtr window)
        {
            if (!IsLost)
            {
                _api.ClearError();
                _api.ReleaseWindow(device, Gone(window));
                MustBeSilent("the release of the window");
            }
        }

        public bool SupportsPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode) => !IsLost && Good(_api.SupportsPresentMode(device, window, mode));
        public bool SetPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode) => !IsLost && Good(_api.SetPresentMode(device, window, mode));

        public bool AcquireSwapchain(IntPtr commands, IntPtr window, out IntPtr texture, out uint width, out uint height)
        {
            (texture, width, height) = (IntPtr.Zero, 0, 0);

            return !IsLost && Good(_api.AcquireSwapchain(commands, window, out texture, out width, out height));
        }

        public void Blit(IntPtr commands, in SDL_GPUBlitInfo info)
        {
            if (!IsLost)
            {
                _api.Blit(commands, info);
            }
        }

        public SDL_GPUTextureFormat WindowFormat(IntPtr device, IntPtr window) => IsLost ? default : _api.WindowFormat(device, window);

        // ---- recording ----

        public IntPtr BeginCopy(IntPtr commands) => IsLost ? IntPtr.Zero : Made(_api.BeginCopy(commands), Kind.CopyPass);

        public void EndCopy(IntPtr pass)
        {
            if (!IsLost)
            {
                _api.EndCopy(Gone(pass));
            }
        }

        public void UploadToTexture(IntPtr pass, in SDL_GPUTextureTransferInfo source, in SDL_GPUTextureRegion destination, bool cycle)
        {
            if (!IsLost)
            {
                _api.UploadToTexture(pass, source, destination, cycle);
            }
        }

        public void UploadToBuffer(IntPtr pass, in SDL_GPUTransferBufferLocation source, in SDL_GPUBufferRegion destination, bool cycle)
        {
            if (!IsLost)
            {
                _api.UploadToBuffer(pass, source, destination, cycle);
            }
        }

        public void DownloadFromTexture(IntPtr pass, in SDL_GPUTextureRegion source, in SDL_GPUTextureTransferInfo destination)
        {
            if (!IsLost)
            {
                _api.DownloadFromTexture(pass, source, destination);
            }
        }

        public IntPtr BeginRender(IntPtr commands, SDL_GPUColorTargetInfo* colour, SDL_GPUDepthStencilTargetInfo* depth) =>
            IsLost ? IntPtr.Zero : Made(Good(_api.BeginRender(commands, colour, depth)), Kind.RenderPass);

        public void EndRender(IntPtr pass)
        {
            if (!IsLost)
            {
                _api.EndRender(Gone(pass));
            }
        }

        public void BindPipeline(IntPtr pass, IntPtr pipeline)
        {
            if (!IsLost)
            {
                _api.BindPipeline(pass, pipeline);
            }
        }

        public void SetViewport(IntPtr pass, in SDL_GPUViewport viewport)
        {
            if (!IsLost)
            {
                _api.SetViewport(pass, viewport);
            }
        }

        public void SetScissor(IntPtr pass, in SDL_Rect rect)
        {
            if (!IsLost)
            {
                _api.SetScissor(pass, rect);
            }
        }

        public void SetStencilReference(IntPtr pass, byte reference)
        {
            if (!IsLost)
            {
                _api.SetStencilReference(pass, reference);
            }
        }

        public void BindVertexBuffers(IntPtr pass, uint first, SDL_GPUBufferBinding* bindings, uint count)
        {
            if (!IsLost)
            {
                _api.BindVertexBuffers(pass, first, bindings, count);
            }
        }

        public void BindIndexBuffer(IntPtr pass, in SDL_GPUBufferBinding binding)
        {
            if (!IsLost)
            {
                _api.BindIndexBuffer(pass, binding);
            }
        }

        public void BindPixelTextures(IntPtr pass, uint first, SDL_GPUTextureSamplerBinding* bindings, uint count)
        {
            if (!IsLost)
            {
                _api.BindPixelTextures(pass, first, bindings, count);
            }
        }

        public void PushVertexUniforms(IntPtr commands, void* data, uint size)
        {
            if (!IsLost)
            {
                _api.PushVertexUniforms(commands, data, size);
            }
        }

        public void PushPixelUniforms(IntPtr commands, void* data, uint size)
        {
            if (!IsLost)
            {
                _api.PushPixelUniforms(commands, data, size);
            }
        }

        public void DrawIndexed(IntPtr pass, uint indices, uint firstIndex)
        {
            if (!IsLost)
            {
                _api.DrawIndexed(pass, indices, firstIndex);
            }
        }

        public void Draw(IntPtr pass, uint vertices, uint instances, uint firstInstance)
        {
            if (!IsLost)
            {
                _api.Draw(pass, vertices, instances, firstInstance);
            }
        }
    }
}
