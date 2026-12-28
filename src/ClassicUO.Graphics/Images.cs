// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using static SDL3.SDL;

namespace ClassicUO.Graphics
{
    /// <summary>A picture in native memory: RGBA8, rows top to bottom without gaps. The owner disposes it.</summary>
    public sealed unsafe class DecodedImage : IDisposable
    {
        private SDL_Surface* _surface;

        internal DecodedImage(SDL_Surface* surface)
        {
            _surface = surface;
            (Width, Height) = (surface->w, surface->h);
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary>The pixels; zero after <see cref="Dispose"/>.</summary>
        public IntPtr Pixels => _surface == null ? IntPtr.Zero : _surface->pixels;

        public Span<byte> Span => _surface == null ? default : new Span<byte>((void*)_surface->pixels, checked(Width * Height * 4));

        public void Dispose()
        {
            SDL_DestroySurface((IntPtr)_surface); // null is allowed
            _surface = null;
        }
    }

    /// <summary>
    /// PNG and JPEG files to pixels, and pixels to PNG files, with SDL. SDL's reader is stb_image, as FNA's was, so the pixels are
    /// the same. Any thread, no GPU work, except <see cref="LoadTexture"/> and <see cref="SaveTarget"/>.
    /// </summary>
    /// <remarks>
    /// The pixels are RGBA8, not premultiplied, but with colour 0 where alpha is 0: the batcher's blend adds the colour of a
    /// transparent texel.
    /// </remarks>
    public static unsafe class Images
    {
        /// <summary>Decodes from the stream's position; the stream can seek. An RGBA picture, such as the world map's facet image
        /// (~118 MB), stays in the buffer it was decoded to.</summary>
        /// <param name="maxSide">The largest width and height that the caller can use.</param>
        /// <returns>Null if it is no image that can be read, or a larger one than <see cref="Plausible"/> takes. The size is
        /// looked at in the file's header, before there is any memory for the pixels.</returns>
        public static DecodedImage Decode(Stream stream, int maxSide = int.MaxValue)
        {
            Span<byte> start = stackalloc byte[24]; // a PNG's signature, the head of its first chunk, its width and its height
            int read;
            long length;

            try
            {
                read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
                stream.Seek(-read, SeekOrigin.Current);
                length = stream.Length - stream.Position;
            }
            catch (IOException)
            {
                return null;
            }

            SDL_Surface* surface;

            if (length > MaxFile)
            {
                return null;
            }

            if (read >= 2 && start[..2].SequenceEqual(JpegStart))
            {
                surface = DecodeJpeg(stream, (int)length, maxSide);
            }
            else
            {
                if (read < start.Length || !start[..8].SequenceEqual(PngStart) || !start[12..16].SequenceEqual("IHDR"u8)
                    || !Plausible(BinaryPrimitives.ReadUInt32BigEndian(start[16..]), BinaryPrimitives.ReadUInt32BigEndian(start[20..]), maxSide, length, PngPixelsPerByte))
                {
                    return null;
                }

                surface = DecodePng(stream);
            }

            if (surface == null)
            {
                return null;
            }

            var image = new DecodedImage(surface);

            try
            {
                ClearTransparent(image.Span);
            }
            catch
            {
                image.Dispose();

                throw;
            }

            return image;
        }

        private static SDL_Surface* DecodePng(Stream stream)
        {
            var data = new StreamData { Stream = stream };
            GCHandle handle = GCHandle.Alloc(data);
            SDL_Surface* surface;

            try
            {
                IntPtr io = Open(handle);
                surface = (SDL_Surface*)SDL_LoadPNG_IO(io, false);
                SDL_CloseIO(io);
            }
            finally
            {
                handle.Free();
            }

            // grey, palette and RGB pictures come in formats of their own
            if (surface != null && surface->format != SDL_PixelFormat.SDL_PIXELFORMAT_RGBA32)
            {
                bool transparent = OnlyTransparent((SDL_Palette*)SDL_GetSurfacePalette((IntPtr)surface));
                var converted = (SDL_Surface*)SDL_ConvertSurface((IntPtr)surface, SDL_PixelFormat.SDL_PIXELFORMAT_RGBA32);
                SDL_DestroySurface((IntPtr)surface);
                surface = converted;

                // SDL takes a palette without any alpha for one without an alpha channel, and makes it opaque
                if (transparent && surface != null)
                {
                    SDL_ClearSurface((IntPtr)surface, 0, 0, 0, 0);
                }
            }

            return surface;
        }

        private static bool OnlyTransparent(SDL_Palette* palette)
        {
            if (palette == null)
            {
                return false;
            }

            for (int i = 0; i < palette->ncolors; i++)
            {
                if (palette->colors[i].a != 0)
                {
                    return false;
                }
            }

            return true;
        }

        // The largest picture we have is a facet of the world map: 7168 x 4096 is 112 MiB, and shards make larger ones.
        internal const int MaxPixelBytes = 512 << 20, MaxFile = 256 << 20;

        // The most that a byte of the file can hold: in a PNG 1-bit pixels, which deflate makes 1032 times smaller; in a JPEG
        // blocks of 64 pixels with one bit each, the shortest code.
        internal const int PngPixelsPerByte = 8 * 1032, JpegPixelsPerByte = 8 * 64;

        /// <summary>Whether a file of this length can hold a picture of this size, and we want it.</summary>
        internal static bool Plausible(long width, long height, int maxSide, long length, int pixelsPerByte) =>
            width > 0 && height > 0 && Math.Max(width, height) <= maxSide && width <= MaxPixelBytes / 4 / height && width * height <= length * pixelsPerByte;

        private static ReadOnlySpan<byte> JpegStart => [0xFF, 0xD8];
        private static ReadOnlySpan<byte> PngStart => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

        // SDL has no function that loads a JPEG file, but reads one as a frame of motion JPEG, for which it wants the size
        private static SDL_Surface* DecodeJpeg(Stream stream, int length, int maxSide)
        {
            var file = new byte[length];

            try
            {
                stream.ReadExactly(file);
            }
            catch (IOException) // the end of the data too: EndOfStreamException
            {
                return null;
            }

            // the surface would be made by the header's word, before any data is checked
            if (!JpegSize(file, out int width, out int height) || !Plausible(width, height, maxSide, length, JpegPixelsPerByte))
            {
                return null;
            }

            var surface = (SDL_Surface*)SDL_CreateSurface(width, height, SDL_PixelFormat.SDL_PIXELFORMAT_RGBA32);

            if (surface == null)
            {
                return null;
            }

            fixed (byte* p = file)
            {
                if (SDL_ConvertPixels(width, height, SDL_PixelFormat.SDL_PIXELFORMAT_MJPG, (IntPtr)p, file.Length, surface->format, surface->pixels, surface->pitch))
                {
                    return surface;
                }
            }

            SDL_DestroySurface((IntPtr)surface);

            return null;
        }

        /// <summary>The size in the frame header, the first segment FFC0 to FFCF that is not a table (C4, C8, CC). False if the
        /// file ends in it.</summary>
        internal static bool JpegSize(ReadOnlySpan<byte> file, out int width, out int height)
        {
            (width, height) = (0, 0);

            for (int at = 2; at + 9 <= file.Length;)
            {
                if (file[at] != 0xFF)
                {
                    at++; // stb_image skips what is between segments too

                    continue;
                }

                byte marker = file[at + 1];

                if (marker is 0xFF or 0)
                {
                    at++; // fill bytes

                    continue;
                }

                if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                {
                    height = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 5)..]);
                    width = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 7)..]);

                    return width > 0 && height > 0 && at + 2 + BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]) <= file.Length;
                }

                at += 2 + BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]);
            }

            return false;
        }

        internal static void ClearTransparent(Span<byte> rgba)
        {
            const uint Alpha = 0xFF000000; // alpha is the last byte; every system we run on is little-endian
            Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(rgba);
            var alpha = new Vector<uint>(Alpha);

            foreach (ref Vector<uint> some in MemoryMarshal.Cast<uint, Vector<uint>>(pixels))
            {
                Vector<uint> clear = Vector.Equals(some & alpha, Vector<uint>.Zero);

                if (clear != Vector<uint>.Zero) // opaque pictures are only read
                {
                    some = Vector.AndNot(some, clear);
                }
            }

            foreach (ref uint pixel in pixels[(pixels.Length - pixels.Length % Vector<uint>.Count)..])
            {
                if ((pixel & Alpha) == 0)
                {
                    pixel = 0;
                }
            }
        }

        /// <summary>A new texture with the image, or <paramref name="into"/>, which has its size. Game thread; the caller keeps its GpuSuspend guard and upload counter.</summary>
        /// <exception cref="InvalidDataException">It is no image.</exception>
        public static GfxTexture LoadTexture(GfxDevice device, Stream stream, GfxTexture into = null)
        {
            if (stream.Position == stream.Length)
            {
                stream.Seek(0, SeekOrigin.Begin);
            }

            using DecodedImage image = Decode(stream, device.MaxTextureSize) ?? throw new InvalidDataException("Decoding image failed!");
            GfxTexture texture = into ?? device.CreateTexture(image.Width, image.Height, GfxFormat.Rgba8);

            try
            {
                device.Update(texture, new Microsoft.Xna.Framework.Rectangle(0, 0, image.Width, image.Height), (ReadOnlySpan<byte>)image.Span);

                return texture;
            }
            catch
            {
                texture.Dispose();

                throw;
            }
        }

        /// <summary>Reads the target back and writes it as a PNG; a multisampled one must not be current. For developer captures:
        /// it allocates and waits for the GPU. False, and no file, when it cannot be read.</summary>
        public static bool SaveTarget(GfxDevice device, string path, GfxTarget target, FileMode mode = FileMode.Create)
        {
            var pixels = new byte[target.Width * target.Height * 4];

            if (!device.ReadPixels(target, target.Bounds, pixels))
            {
                ObjectDisposedException.ThrowIf(target.IsDisposed && !device.IsLost, target);

                return false;
            }

            using var stream = new FileStream(path, mode);
            SavePng(stream, target.Width, target.Height, pixels);

            return true;
        }

        /// <summary>Writes RGBA8 pixels, rows without gaps, as a PNG.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A side of more than 65,535 pixels: SDL would write only its low 16 bits
        /// and call that a success.</exception>
        public static void SavePng(Stream stream, int width, int height, ReadOnlySpan<byte> rgba)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(Math.Max(width, height), ushort.MaxValue, nameof(width));

            if (width <= 0 || height <= 0 || rgba.Length < checked(width * height * 4))
            {
                throw new ArgumentException("The pixels do not fill the picture", nameof(rgba));
            }

            var data = new StreamData { Stream = stream };
            GCHandle handle = GCHandle.Alloc(data);
            string error;

            try
            {
                fixed (byte* p = rgba)
                {
                    IntPtr surface = SDL_CreateSurfaceFrom(width, height, SDL_PixelFormat.SDL_PIXELFORMAT_RGBA32, (IntPtr)p, width * 4);
                    IntPtr io = Open(handle);
                    error = SDL_SavePNG_IO(surface, io, false) ? null : SDL_GetError();
                    SDL_CloseIO(io);
                    SDL_DestroySurface(surface);
                }
            }
            finally
            {
                handle.Free();
            }

            data.Error?.Throw();

            if (error != null)
            {
                throw new IOException($"SDL could not write the picture: {error}");
            }
        }

        private sealed class StreamData
        {
            public Stream Stream;
            public ExceptionDispatchInfo Error; // of a write
        }

        /// <summary>SDL's view of the stream. Closing it leaves the stream open.</summary>
        private static IntPtr Open(GCHandle data)
        {
            var calls = new SDL_IOStreamInterface
            {
                version = (uint)sizeof(SDL_IOStreamInterface),
                seek = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, long, int, long>)&Seek,
                read = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nuint, int*, nuint>)&Read,
                write = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nuint, int*, nuint>)&Write
            };

            return SDL_OpenIO(ref calls, GCHandle.ToIntPtr(data));
        }

        // The callbacks run inside native code: an exception must not escape them. A stream error reads as the end of the data
        // and the decode fails; a failed write is thrown after the call.

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static long Seek(IntPtr context, long offset, int whence)
        {
            try
            {
                return ((StreamData)GCHandle.FromIntPtr(context).Target).Stream.Seek(offset, (SeekOrigin)whence); // the same numbers
            }
            catch
            {
                return -1;
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static nuint Read(IntPtr context, IntPtr target, nuint size, int* status)
        {
            int read = 0;

            try
            {
                // stb_image takes a short read for the end
                read = ((StreamData)GCHandle.FromIntPtr(context).Target).Stream.ReadAtLeast(new Span<byte>((void*)target, (int)size), (int)size, false);
            }
            catch
            {
            }

            if (read < (int)size)
            {
                *status = (int)SDL_IOStatus.SDL_IO_STATUS_EOF;
            }

            return (nuint)read;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static nuint Write(IntPtr context, IntPtr source, nuint size, int* status)
        {
            var data = (StreamData)GCHandle.FromIntPtr(context).Target;

            try
            {
                data.Stream.Write(new ReadOnlySpan<byte>((void*)source, (int)size));

                return size;
            }
            catch (Exception e)
            {
                data.Error = ExceptionDispatchInfo.Capture(e);
                *status = (int)SDL_IOStatus.SDL_IO_STATUS_ERROR;

                return 0;
            }
        }
    }
}
