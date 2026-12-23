// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>What the GPU renderer needs of FNA3D's SDL_GPU driver, whose device it shares. Needs our FNA3D fork.</summary>
    internal static partial class FnaSdlGpu
    {
        [LibraryImport("FNA3D")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial IntPtr FNA3D_SDLGPU_GetTextureEXT(IntPtr device, IntPtr texture);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "GLDevice")]
        private static extern ref IntPtr GLDevice(GraphicsDevice device);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "texture")]
        private static extern ref IntPtr NativeTexture(Texture texture);

        /// <summary>The SDL_GPUTexture* behind a target; zero on FNA3D's other drivers and for a disposed target.</summary>
        public static IntPtr Texture(GfxTarget target)
        {
            if (target == null || target.IsDisposed)
            {
                return IntPtr.Zero;
            }

            RenderTarget2D native = ((FnaTarget)target).Target;

            return FNA3D_SDLGPU_GetTextureEXT(GLDevice(native.GraphicsDevice), NativeTexture(native));
        }
    }
}
