// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>
    /// FNA3D's image reader and writer (stb_image, the ones Texture2D.FromStream and SaveAsPng use), called directly: FNA's
    /// public methods need a texture or copy the pixels into a managed array, which for the world map's facet image is a
    /// ~118 MB large-object allocation left to the GC. Any thread, no GPU work, except <see cref="LoadTexture"/>.
    /// </summary>
    /// <remarks>
    /// The pixels are RGBA8, not premultiplied, but with colour 0 where alpha is 0 (FNA3D_Image.c does that): the batcher's
    /// blend adds the colour of a transparent texel. A later backend's reader must do the same.
    /// </remarks>
    public static unsafe class FnaImage
    {
        /// <summary>Decodes from the stream's position. The result is freed with <see cref="Free"/>; zero if it is no image.</summary>
        public static IntPtr Decode(Stream stream, out int width, out int height, out int bytes)
        {
            int w = 0, h = 0, len = 0;
            GCHandle handle = GCHandle.Alloc(stream);

            try
            {
                IntPtr pixels = Fna3d.Load(&Read, &Skip, &Eof, GCHandle.ToIntPtr(handle), &w, &h, &len, -1, -1, 0);
                (width, height, bytes) = (w, h, len);

                return pixels;
            }
            finally
            {
                handle.Free();
            }
        }

        /// <summary>Reads the target back and writes it as a PNG; a multisampled one must not be current. For developer captures:
        /// it allocates and waits for the GPU. When it cannot be read, no file is made.</summary>
        public static void SaveTarget(GfxDevice device, string path, GfxTarget target, FileMode mode = FileMode.Create)
        {
            var pixels = new byte[target.Width * target.Height * 4];
            ObjectDisposedException.ThrowIf(!device.ReadPixels(target, target.Bounds, pixels), target);
            using var stream = new FileStream(path, mode);
            SavePng(stream, target.Width, target.Height, pixels);
        }

        public static void Free(IntPtr pixels) => Fna3d.Free(pixels);

        /// <summary>A new texture with the image, as Texture2D.FromStream makes it. Game thread; the caller keeps its
        /// GpuSuspend guard and upload counter.</summary>
        /// <exception cref="InvalidDataException">It is no image.</exception>
        public static GfxTexture LoadTexture(GfxDevice device, Stream stream)
        {
            if (stream.Position == stream.Length)
            {
                stream.Seek(0, SeekOrigin.Begin);
            }

            IntPtr pixels = Decode(stream, out int width, out int height, out int bytes);

            if (pixels == IntPtr.Zero)
            {
                throw new InvalidDataException("Decoding image failed!");
            }

            GfxTexture texture = null;

            try
            {
                texture = device.CreateTexture(width, height, GfxFormat.Rgba8);
                device.Update(texture, new Microsoft.Xna.Framework.Rectangle(0, 0, width, height), new ReadOnlySpan<byte>((void*)pixels, bytes));

                return texture;
            }
            catch
            {
                texture?.Dispose();

                throw;
            }
            finally
            {
                Free(pixels);
            }
        }

        /// <summary>Writes RGBA8 pixels, rows without gaps, as a PNG: the file SaveAsPng writes for a texture with them.</summary>
        public static void SavePng(Stream stream, int width, int height, ReadOnlySpan<byte> rgba)
        {
            if (width <= 0 || height <= 0 || rgba.Length < checked(width * height * 4))
            {
                throw new ArgumentException("The pixels do not fill the picture", nameof(rgba));
            }

            var target = new WriteTarget { Stream = stream };
            GCHandle handle = GCHandle.Alloc(target);

            try
            {
                fixed (byte* p = rgba)
                {
                    Fna3d.SavePng(&Write, GCHandle.ToIntPtr(handle), width, height, width, height, (IntPtr)p);
                }
            }
            finally
            {
                handle.Free();
            }

            target.Error?.Throw();
        }

        private sealed class WriteTarget
        {
            public Stream Stream;
            public ExceptionDispatchInfo Error;
        }

        // The library is loaded through FNA's assembly so its DllMap (FNA.dll.config on Linux and macOS) resolves the name, as
        // it does for FNA's own calls.
        private static class Fna3d
        {
            public static readonly delegate* unmanaged[Cdecl]<
                delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int, int>,
                delegate* unmanaged[Cdecl]<IntPtr, int, void>,
                delegate* unmanaged[Cdecl]<IntPtr, int>,
                IntPtr, int*, int*, int*, int, int, byte, IntPtr> Load;

            public static readonly delegate* unmanaged[Cdecl]<IntPtr, void> Free;

            public static readonly delegate* unmanaged[Cdecl]<
                delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int, void>,
                IntPtr, int, int, int, int, IntPtr, void> SavePng;

            static Fna3d()
            {
                IntPtr lib = NativeLibrary.Load("FNA3D", typeof(Texture2D).Assembly, null);
                Load = (delegate* unmanaged[Cdecl]<
                    delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int, int>,
                    delegate* unmanaged[Cdecl]<IntPtr, int, void>,
                    delegate* unmanaged[Cdecl]<IntPtr, int>,
                    IntPtr, int*, int*, int*, int, int, byte, IntPtr>)NativeLibrary.GetExport(lib, "FNA3D_Image_Load");
                Free = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(lib, "FNA3D_Image_Free");
                SavePng = (delegate* unmanaged[Cdecl]<
                    delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int, void>,
                    IntPtr, int, int, int, int, IntPtr, void>)NativeLibrary.GetExport(lib, "FNA3D_Image_SavePNG");
            }
        }

        // The callbacks run inside native code: an exception must not escape them. A stream error reads as the end of the data
        // and stb_image fails the decode; a failed write is thrown after the call.

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int Read(IntPtr context, IntPtr data, int size)
        {
            try
            {
                var stream = (Stream)GCHandle.FromIntPtr(context).Target;

                return stream.Read(new Span<byte>((void*)data, size));
            }
            catch
            {
                return 0;
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Skip(IntPtr context, int n)
        {
            try
            {
                var stream = (Stream)GCHandle.FromIntPtr(context).Target;
                stream.Seek(n, SeekOrigin.Current);
            }
            catch
            {
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int Eof(IntPtr context)
        {
            try
            {
                var stream = (Stream)GCHandle.FromIntPtr(context).Target;

                return stream.Position >= stream.Length ? 1 : 0;
            }
            catch
            {
                return 1;
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Write(IntPtr context, IntPtr data, int size)
        {
            var target = (WriteTarget)GCHandle.FromIntPtr(context).Target;

            if (target.Error != null)
            {
                return;
            }

            try
            {
                target.Stream.Write(new ReadOnlySpan<byte>((void*)data, size));
            }
            catch (Exception e)
            {
                target.Error = ExceptionDispatchInfo.Capture(e);
            }
        }
    }
}
