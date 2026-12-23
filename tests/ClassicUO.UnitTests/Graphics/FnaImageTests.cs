// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaImageTests
    {
        private sealed class Fna3dFactAttribute : FactAttribute
        {
            public Fna3dFactAttribute()
            {
                if (!NativeLibrary.TryLoad("FNA3D", typeof(Microsoft.Xna.Framework.Graphics.Texture2D).Assembly, null, out _))
                {
                    Skip = "the FNA3D native library is not next to the tests";
                }
            }
        }

        // opaque, half transparent, almost transparent, transparent with a colour, transparent without, opaque black
        private static readonly byte[] Source =
        {
            10, 20, 30, 255,  200, 100, 50, 128,  255, 254, 253, 1,
            90, 80, 70, 0,    0, 0, 0, 0,         0, 0, 0, 255
        };

        // the colour goes only where alpha is 0, and nothing is premultiplied
        private static readonly byte[] Decoded =
        {
            10, 20, 30, 255,  200, 100, 50, 128,  255, 254, 253, 1,
            0, 0, 0, 0,       0, 0, 0, 0,         0, 0, 0, 255
        };

        private static MemoryStream Png(byte[] rgba, int width, int height)
        {
            var stream = new MemoryStream();
            Uo.Render.Png.Write(stream, width, height, rgba);
            stream.Position = 0;

            return stream;
        }

        [Fna3dFact]
        public void LoadTexture_Keeps_Colour_And_Alpha_But_Clears_The_Colour_Of_Transparent_Texels()
        {
            var device = new RecordingGfxDevice();

            GfxTexture texture = FnaImage.LoadTexture(device, Png(Source, 3, 2));

            Assert.Equal((3, 2, GfxFormat.Rgba8), (texture.Width, texture.Height, texture.Format));
            Assert.Equal(Decoded, ((RecordingGfxDevice.Texture)texture).Pixels);
            Assert.Equal(new[] { "texture:3x2,Rgba8", "update:?@0,0,3,2" }, device.Take());
        }

        // the rule holds on FNA's own path too: this is what Texture2D.FromStream decodes with
        [Fna3dFact]
        public void Decode_Gives_The_Pixels_Of_Fnas_Own_Reader()
        {
            Microsoft.Xna.Framework.Graphics.Texture2D.TextureDataFromStreamEXT(Png(Source, 3, 2), out int width, out int height, out byte[] fna);
            var device = new RecordingGfxDevice();
            GfxTexture texture = FnaImage.LoadTexture(device, Png(Source, 3, 2));

            Assert.Equal((width, height), (texture.Width, texture.Height));
            Assert.Equal(fna, ((RecordingGfxDevice.Texture)texture).Pixels);
        }

        // A PNG of the given kind, written here: the client's writer makes 8-bit RGBA only. rows: a filter byte and the samples.
        private static MemoryStream RawPng(int width, int height, byte bits, byte colourType, byte[] rows, params (string Type, byte[] Data)[] before)
        {
            var png = new MemoryStream();
            png.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
            var header = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(header, width);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
            header[8] = bits;
            header[9] = colourType;
            Chunk("IHDR", header);

            foreach ((string type, byte[] data) in before)
            {
                Chunk(type, data);
            }

            var packed = new MemoryStream();

            using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, true))
            {
                zlib.Write(rows);
            }

            Chunk("IDAT", packed.ToArray());
            Chunk("IEND", Array.Empty<byte>());
            png.Position = 0;

            return png;

            void Chunk(string type, byte[] data)
            {
                var number = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
                png.Write(number);
                byte[] body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
                png.Write(body);
                BinaryPrimitives.WriteUInt32BigEndian(number, Crc(body));
                png.Write(number);
            }

            static uint Crc(byte[] data)
            {
                uint crc = 0xFFFFFFFF;

                foreach (byte b in data)
                {
                    crc ^= b;

                    for (int i = 0; i < 8; i++)
                    {
                        crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
                    }
                }

                return ~crc;
            }
        }

        private static void SameAsFna(Func<MemoryStream> png, byte[] expected)
        {
            Microsoft.Xna.Framework.Graphics.Texture2D.TextureDataFromStreamEXT(png(), out int width, out int height, out byte[] fna);
            GfxTexture texture = FnaImage.LoadTexture(new RecordingGfxDevice(), png());

            Assert.Equal((width, height), (texture.Width, texture.Height));
            Assert.Equal(expected, fna);
            Assert.Equal(expected, ((RecordingGfxDevice.Texture)texture).Pixels);
        }

        [Fna3dFact]
        public void A_Palette_Png_Gives_The_Colours_And_The_Alpha_Of_Its_Palette() => SameAsFna(
            () => RawPng(2, 2, 8, 3, new byte[] { 0, 0, 1, 0, 2, 0 }, ("PLTE", new byte[] { 10, 20, 30, 40, 50, 60, 70, 80, 90 }), ("tRNS", new byte[] { 255, 128, 0 })),
            new byte[] { 10, 20, 30, 255, 40, 50, 60, 128, 0, 0, 0, 0, 10, 20, 30, 255 });

        [Fna3dFact]
        public void A_16_Bit_Png_Gives_The_High_Bytes() => SameAsFna(
            () => RawPng(2, 1, 16, 6, new byte[] { 0, 1, 200, 2, 200, 3, 200, 255, 255, 9, 0, 8, 0, 7, 0, 128, 10 }),
            new byte[] { 1, 2, 3, 255, 9, 8, 7, 128 });

        [Fna3dFact]
        public void LoadTexture_Rewinds_A_Stream_At_Its_End()
        {
            MemoryStream stream = Png(Source, 3, 2);
            stream.Position = stream.Length;

            Assert.Equal(3, FnaImage.LoadTexture(new RecordingGfxDevice(), stream).Width);
        }

        [Fna3dFact]
        public void LoadTexture_Refuses_What_Is_No_Image_And_Makes_No_Texture()
        {
            var device = new RecordingGfxDevice();

            Assert.Throws<InvalidDataException>(() => FnaImage.LoadTexture(device, new MemoryStream(new byte[] { 1, 2, 3, 4 })));
            Assert.Empty(device.Calls);
        }

        [Fna3dFact]
        public void SavePng_Writes_Every_Pixel_As_It_Is()
        {
            var file = new MemoryStream();
            FnaImage.SavePng(file, 3, 2, Decoded);
            file.Position = 0;

            Assert.Equal(Decoded, ((RecordingGfxDevice.Texture)FnaImage.LoadTexture(new RecordingGfxDevice(), file)).Pixels);
        }

        [Fna3dFact]
        public void SaveTarget_Makes_No_File_When_The_Target_Cannot_Be_Read()
        {
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            var device = new RecordingGfxDevice { BackBufferSampleCount = 4 };
            GfxTarget target = device.CreateTarget(4, 4, GfxFormat.BackBuffer, GfxDepthBuffer.None, true);
            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, default);
            Assert.Throws<InvalidOperationException>(() => FnaImage.SaveTarget(device, path, target)); // not resolved yet
            Assert.False(File.Exists(path));

            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            target.Dispose();
            Assert.Throws<ObjectDisposedException>(() => FnaImage.SaveTarget(device, path, target));
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void SavePng_Throws_What_The_Stream_Threw()
        {
            var closed = new MemoryStream();
            closed.Dispose();

            Assert.Throws<ObjectDisposedException>(() => FnaImage.SavePng(closed, 3, 2, Decoded));
            Assert.Throws<ArgumentException>(() => FnaImage.SavePng(new MemoryStream(), 3, 3, Decoded));
        }
    }
}
