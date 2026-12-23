using System;
using ClassicUO.Utility.Logging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    // Native handles behind FNA3D's SDL_GPU driver. Needs our FNA3D fork (github.com/modernuo/FNA3D,).
    public static unsafe partial class GpuInterop
    {
        private const int RENDERER_TYPE_SDL_GPU = 4;

        [StructLayout(LayoutKind.Explicit, Size = 72)]
        private struct SysRenderer
        {
            [FieldOffset(0)] public uint Version;
            [FieldOffset(4)] public int RendererType;
            [FieldOffset(8)] public IntPtr SdlGpuDevice;
        }

        [LibraryImport("FNA3D")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial void FNA3D_GetSysRendererEXT(IntPtr device, SysRenderer* sysrenderer);

        [LibraryImport("FNA3D")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial IntPtr FNA3D_SDLGPU_GetTextureEXT(IntPtr device, IntPtr texture);

        [LibraryImport("FNA3D")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial byte FNA3D_SupportsHardwareInstancing(IntPtr device);

        [LibraryImport("SDL3")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial byte* SDL_GetGPUDeviceDriver(IntPtr device);

        [LibraryImport("SDL3")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial uint SDL_GetGPUShaderFormats(IntPtr device);

        [LibraryImport("SDL3")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial uint SDL_GetGPUDeviceProperties(IntPtr device);

        [LibraryImport("SDL3", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial IntPtr SDL_GetStringProperty(uint props, string name, IntPtr defaultValue);

        [LibraryImport("SDL3")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial IntPtr SDL_GetRevision();

        /// <summary>SDL3.dll's revision, e.g. "SDL-3.4.18-27ac7d2 (modernuo modernuo/3.4.18-patched 27ac7d26b)" for the fork build
        /// (external/x64/SDL3.version).</summary>
        public static string GetSdlRevision() => Marshal.PtrToStringUTF8(SDL_GetRevision());

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "GLDevice")]
        private static extern ref IntPtr GLDevice(GraphicsDevice device);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "texture")]
        private static extern ref IntPtr NativeTexture(Texture texture);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "glDepthStencilBuffer")]
        private static extern ref IntPtr NativeDepth(RenderTarget2D target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "glColorBuffer")]
        private static extern ref IntPtr NativeMultisample(RenderTarget2D target);

        internal static bool RenderTargetAllocationValid(IntPtr color, IntPtr depth, IntPtr multisample, DepthFormat format, int samples)
            => color != IntPtr.Zero && (format == DepthFormat.None || depth != IntPtr.Zero) && (samples == 0 || multisample != IntPtr.Zero);

        internal static bool RenderTargetAllocationValid(RenderTarget2D target) => target != null && !target.IsDisposed
            && NativeTexture(target) != IntPtr.Zero
            && RenderTargetAllocationValid(GetTexture(target), NativeDepth(target), NativeMultisample(target), target.DepthStencilFormat, target.MultiSampleCount);

        /// <summary>The SDL_GPUDevice* FNA3D renders with, or zero when FNA3D is not on the SDL_GPU driver.</summary>
        public static IntPtr GetDevice(GraphicsDevice device)
        {
            IntPtr fna3d = GLDevice(device);

            if (fna3d == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            SysRenderer sys = default;
            FNA3D_GetSysRendererEXT(fna3d, &sys);

            return sys.RendererType == RENDERER_TYPE_SDL_GPU ? sys.SdlGpuDevice : IntPtr.Zero;
        }

        /// <summary>
        /// Whether GraphicsDevice.DrawInstancedPrimitives works on this device: FNA asks FNA3D the same question per draw and
        /// throws when the answer is no, but does not expose it.
        /// </summary>
        public static bool SupportsHardwareInstancing(GraphicsDevice device)
        {
            try
            {
                IntPtr fna3d = GLDevice(device);

                if (fna3d != IntPtr.Zero && FNA3D_SupportsHardwareInstancing(fna3d) != 0)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                // a failed probe must not stop the start: the quad path is always available
                Log.Warn($"Legacy batcher: the instancing probe failed ({ex.GetType().Name}: {ex.Message})");
            }

            return false;
        }

        /// <summary>FNA3D's driver for this device: "SDLGPU", "D3D11" or "OpenGL" (FNA3D_SysRendererTypeEXT), or null.</summary>
        public static string GetFna3dDriverName(GraphicsDevice device)
        {
            IntPtr fna3d = GLDevice(device);

            if (fna3d == IntPtr.Zero)
            {
                return null;
            }

            SysRenderer sys = default;
            FNA3D_GetSysRendererEXT(fna3d, &sys);

            return sys.RendererType switch
            {
                0 => "OpenGL",
                2 => "D3D11",
                RENDERER_TYPE_SDL_GPU => "SDLGPU",
                _ => $"type {sys.RendererType}"
            };
        }

        /// <summary>The adapter an SDL_GPU device runs on (SDL_PROP_GPU_DEVICE_NAME_STRING), or null.</summary>
        public static string GetAdapterName(IntPtr gpuDevice)
        {
            if (gpuDevice == IntPtr.Zero)
            {
                return null;
            }

            uint props = SDL_GetGPUDeviceProperties(gpuDevice);

            return props == 0 ? null : Marshal.PtrToStringUTF8(SDL_GetStringProperty(props, "SDL.gpu.device.name", IntPtr.Zero));
        }

        /// <summary>The SDL_GPUTexture* behind a render target. Re-fetch it every frame: render targets are recreated on resize.</summary>
        public static IntPtr GetTexture(RenderTarget2D texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return IntPtr.Zero;
            }

            return FNA3D_SDLGPU_GetTextureEXT(GLDevice(texture.GraphicsDevice), NativeTexture(texture));
        }

        public static string GetDriverName(IntPtr gpuDevice)
        {
            return gpuDevice == IntPtr.Zero ? null : Marshal.PtrToStringUTF8((IntPtr)SDL_GetGPUDeviceDriver(gpuDevice));
        }

        public static string GetShaderFormats(IntPtr gpuDevice)
        {
            if (gpuDevice == IntPtr.Zero)
            {
                return null;
            }

            uint formats = SDL_GetGPUShaderFormats(gpuDevice);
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
}
