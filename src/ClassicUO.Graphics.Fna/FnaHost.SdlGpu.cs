// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using SDL3;

namespace ClassicUO.Graphics.Fna
{
    // What the GPU renderer shares with FNA3D's SDL_GPU driver, and the names of driver and adapter. Needs our FNA3D fork
    // (github.com/modernuo/FNA3D). Goes when the GPU renderer has its own device (phase 5).
    public sealed partial class FnaHost
    {
        internal const int OpenGlDriver = 0, SdlGpuDriver = 4; // FNA3D_SysRendererTypeEXT

        /// <summary>The SDL_GPUDevice* FNA3D renders with, or zero when FNA3D is not on the SDL_GPU driver.</summary>
        public IntPtr SdlGpuDevice { get; private set; }

        /// <summary>FNA3D's driver for this device: "SDLGPU", "D3D11" or "OpenGL" (FNA3D_SysRendererTypeEXT), or null without a
        /// device.</summary>
        public override string DriverName => _driverName;

        private string _driverName;

        // the device keeps both for its life
        private void ReadDriver()
        {
            int type = _device.Driver(out IntPtr device);
            SdlGpuDevice = type == SdlGpuDriver ? device : IntPtr.Zero;
            _driverName = type switch
            {
                OpenGlDriver => "OpenGL",
                2 => "D3D11",
                SdlGpuDriver => "SDLGPU",
                _ => $"type {type}"
            };
        }

        /// <summary>The backend SDL_GPU runs on ("vulkan"), or null without the SDL_GPU driver.</summary>
        public string SdlGpuBackend => SdlGpuDevice == IntPtr.Zero ? null : SDL.SDL_GetGPUDeviceDriver(SdlGpuDevice);

        /// <summary>The adapter that draws, or null: the SDL_GPU device's, or the one FNA3D named in its log.</summary>
        public override string AdapterName =>
            _driverName == null ? null : SdlGpuDevice == IntPtr.Zero ? FnaLog.Adapter : SdlGpuAdapterName;

        /// <summary>SDL_PROP_GPU_DEVICE_NAME_STRING, or null.</summary>
        public string SdlGpuAdapterName
        {
            get
            {
                uint props = SdlGpuDevice == IntPtr.Zero ? 0 : SDL.SDL_GetGPUDeviceProperties(SdlGpuDevice);

                return props == 0 ? null : SDL.SDL_GetStringProperty(props, "SDL.gpu.device.name", null);
            }
        }

        public string SdlGpuShaderFormats
        {
            get
            {
                if (SdlGpuDevice == IntPtr.Zero)
                {
                    return null;
                }

                uint formats = (uint)SDL.SDL_GetGPUShaderFormats(SdlGpuDevice);
                string[] names = ["PRIVATE", "SPIRV", "DXBC", "DXIL", "MSL", "METALLIB"];
                string result = "";

                for (int i = 0; i < names.Length; i++)
                {
                    if ((formats & (1u << i)) != 0)
                    {
                        result += result.Length == 0 ? names[i] : "|" + names[i];
                    }
                }

                return result;
            }
        }

        [LibraryImport("FNA3D")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial IntPtr FNA3D_SDLGPU_GetTextureEXT(IntPtr device, IntPtr texture);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "GLDevice")]
        internal static extern ref IntPtr GLDevice(GraphicsDevice device);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "texture")]
        private static extern ref IntPtr NativeTexture(Texture texture);

        // no SDL_GPU device: FNA3D is on another driver, or it lacks our patch (the macOS and Linux binaries) and does not hand
        // the device out; then it has no FNA3D_SDLGPU_GetTextureEXT to call either
        private static bool SharesSdlGpu(GraphicsDevice device) =>
            GLDevice(device) != IntPtr.Zero && FnaHostDevice.Driver(device, out IntPtr shared) == SdlGpuDriver && shared != IntPtr.Zero;

        /// <summary>The SDL_GPUTexture* behind a target; zero on FNA3D's other drivers or without our FNA3D patch, for a disposed
        /// target and for one that is not FNA's. Ask every frame: targets are made again on a resize.</summary>
        public static IntPtr SdlGpuTexture(GfxTarget target)
        {
            if (target is not FnaTarget { IsDisposed: false } fna)
            {
                return IntPtr.Zero;
            }

            RenderTarget2D native = fna.Target;

            return SharesSdlGpu(native.GraphicsDevice)
                ? FNA3D_SDLGPU_GetTextureEXT(GLDevice(native.GraphicsDevice), NativeTexture(native))
                : IntPtr.Zero;
        }
    }
}
