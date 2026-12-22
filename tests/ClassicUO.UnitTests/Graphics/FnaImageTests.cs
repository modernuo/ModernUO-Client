// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Runtime.InteropServices;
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
        public void SavePng_Throws_What_The_Stream_Threw()
        {
            var closed = new MemoryStream();
            closed.Dispose();

            Assert.Throws<ObjectDisposedException>(() => FnaImage.SavePng(closed, 3, 2, Decoded));
            Assert.Throws<ArgumentException>(() => FnaImage.SavePng(new MemoryStream(), 3, 3, Decoded));
        }
    }
}
