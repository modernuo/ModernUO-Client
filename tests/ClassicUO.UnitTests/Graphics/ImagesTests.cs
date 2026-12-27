// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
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
    public sealed class ImagesTests
    {
        private static readonly string _noSdl = NativeLibraries.TryLoad("SDL3", typeof(ImagesTests).Assembly, out _) ? null : "the SDL3 native library is not next to the tests";

        // until FNA goes, its reader is what the pictures are compared with
        private static readonly string _noFna = _noSdl ?? (FnaLibraries.TryLoadFna3d(out _) ? null : "the FNA3D native library is not next to the tests");

        private sealed class SdlFactAttribute : FactAttribute
        {
            public SdlFactAttribute() => Skip = _noSdl;
        }

        private sealed class SdlTheoryAttribute : TheoryAttribute
        {
            public SdlTheoryAttribute() => Skip = _noSdl;
        }

        private sealed class FnaFactAttribute : FactAttribute
        {
            public FnaFactAttribute() => Skip = _noFna;
        }

        private sealed class FnaTheoryAttribute : TheoryAttribute
        {
            public FnaTheoryAttribute() => Skip = _noFna;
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

        [SdlFact]
        public void LoadTexture_Keeps_Colour_And_Alpha_But_Clears_The_Colour_Of_Transparent_Texels()
        {
            var device = new RecordingGfxDevice();

            GfxTexture texture = Images.LoadTexture(device, Png(Source, 3, 2));

            Assert.Equal((3, 2, GfxFormat.Rgba8), (texture.Width, texture.Height, texture.Format));
            Assert.Equal(Decoded, ((RecordingGfxDevice.Texture)texture).Pixels);
            Assert.Equal(new[] { "texture:3x2,Rgba8", "update:?@0,0,3,2" }, device.Take());
        }

        // A PNG of the given kind, written here: the client's writer makes 8-bit RGBA only. rows: a filter byte and the samples.
        private static byte[] RawPng(int width, int height, byte bits, byte colourType, byte[] rows, bool interlaced, params (string Type, byte[] Data)[] before)
        {
            var png = new MemoryStream();
            png.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
            var header = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(header, width);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
            header[8] = bits;
            header[9] = colourType;
            header[12] = (byte)(interlaced ? 1 : 0);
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

            return png.ToArray();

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

        // Texture2D.FromStream decodes with this
        private static byte[] Fna(byte[] file, out int width, out int height)
        {
            Microsoft.Xna.Framework.Graphics.Texture2D.TextureDataFromStreamEXT(new MemoryStream(file), out width, out height, out byte[] pixels);

            return pixels;
        }

        private static void SameAsFna(byte[] file, byte[] expected = null)
        {
            byte[] fna = Fna(file, out int width, out int height);
            using DecodedImage image = Images.Decode(new MemoryStream(file));

            Assert.NotNull(image);
            Assert.Equal((width, height), (image.Width, image.Height));
            Assert.True(image.Span.SequenceEqual(fna), "other pixels than FNA's");

            if (expected != null)
            {
                Assert.Equal(expected, fna);
            }
        }

        private static string Root()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "ClassicUO.sln"))) root = Directory.GetParent(root)!.FullName;

            return root;
        }

        // every picture the client loads from its own files; the window's icon is an .ico, which the window reads
        [FnaTheory]
        [InlineData("game-background.png")]
        [InlineData("cuologo.png")]
        public void Images_DecodeAsFnaDid(string picture) => SameAsFna(File.ReadAllBytes(Path.Combine(Root(), "src", "ClassicUO.Client", picture)));

        public static TheoryData<byte, byte, bool, bool> Kinds()
        {
            var kinds = new TheoryData<byte, byte, bool, bool>();

            // colour type and its bit depths, from the PNG specification
            foreach ((byte colour, byte[] depths) in new (byte, byte[])[]
                { (0, [1, 2, 4, 8, 16]), (2, [8, 16]), (3, [1, 2, 4, 8]), (4, [8, 16]), (6, [8, 16]) })
            {
                foreach (byte bits in depths)
                {
                    foreach (bool interlaced in new[] { false, true })
                    {
                        kinds.Add(colour, bits, false, interlaced);

                        if (colour < 4)
                        {
                            kinds.Add(colour, bits, true, interlaced); // with a tRNS chunk
                        }
                    }
                }
            }

            return kinds;
        }

        [FnaTheory]
        [MemberData(nameof(Kinds))]
        public void Images_OfEveryPngKind_DecodeAsFnaDid(byte colour, byte bits, bool transparency, bool interlaced)
        {
            const int Width = 37, Height = 19;
            var random = new Random(colour * 100 + bits);
            int samples = colour switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };
            var rows = new MemoryStream();
            // Adam7: first column and row, step in columns and rows
            (int X, int Y, int Dx, int Dy)[] passes = interlaced
                ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)] : [(0, 0, 1, 1)];

            foreach ((int x, int y, int dx, int dy) in passes)
            {
                int columns = (Width - x + dx - 1) / dx;

                for (int row = y; row < Height; row += dy)
                {
                    var data = new byte[(columns * samples * bits + 7) / 8];
                    random.NextBytes(data);

                    if (random.Next(3) == 0)
                    {
                        data.AsSpan(0, data.Length / 2).Clear(); // zero alpha, and the transparent colour below
                    }

                    rows.WriteByte((byte)random.Next(5)); // the filter
                    rows.Write(data);
                }
            }

            var before = new List<(string, byte[])>();

            if (colour == 3)
            {
                var palette = new byte[3 << bits];
                random.NextBytes(palette);
                palette.AsSpan(0, 3).CopyTo(palette.AsSpan(3)); // two entries with one colour, of which the first is transparent
                before.Add(("PLTE", palette));
            }

            before.Add(("gAMA", [0, 0, 0xB1, 0x8F])); // ignored by FNA

            if (transparency)
            {
                before.Add(("tRNS", colour switch { 0 => new byte[2], 2 => new byte[6], _ => bits == 8 ? [0, 255, 128, 1] : [0, 255] }));
            }

            SameAsFna(RawPng(Width, Height, bits, colour, rows.ToArray(), interlaced, before.ToArray()));
        }

        // markers for the world map: players' own files. Written by Pillow; 21x13
        [FnaTheory]
        [InlineData("baseline, 4:2:0", "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wAARCAANABUDASIAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAABgAF/8QAIRAAAgICAgEFAAAAAAAAAAAAAQIAAwQRBSEiEyNhkcH/xAAXAQADAQAAAAAAAAAAAAAAAAAAAwQF/8QAHxEAAgICAQUAAAAAAAAAAAAAAQIAEQMFEgQhcaHB/9oADAMBAAIRAxEAPwAri8TvXjNajhVA2ygCIMDCq6mnjYVTe43ZA3EJmUIrEWT8k3Q7RoWfjHRV9DEa7e9+QXX3KOF49bUBF1lfwgH6DKCZ+S2EBm62xyk9mYeONexc/9k=")]
        [InlineData("baseline, 4:4:4", "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAUDBAQEAwUEBAQFBQUGBwwIBwcHBw8LCwkMEQ8SEhEPERETFhwXExQaFRERGCEYGh0dHx8fExciJCIeJBweHx7/2wBDAQUFBQcGBw4ICA4eFBEUHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh7/wAARCAANABUDAREAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAABgUH/8QAKBAAAQMDAwEJAQAAAAAAAAAAAQIDEQQFEgAGIVEHExUxMkFxkaHw/8QAGQEBAAIDAAAAAAAAAAAAAAAABQYHAgQI/8QAKBEAAQIFAwMEAwAAAAAAAAAAAQIRAAMEBTESQWEGFCETInGBI1GR/9oADAMBAAIRAxEAPwDEbFsfPE9z+aOpF93Gva+oQli8OrT2ftJQFutpSnqdPLtFLJk+tVKCE/s7+HYbksPADk7CLDtfUhJABeLdRtB9hlrw+wO3DIqzIdQ0ExEerznn60dSiwTyrWiYwwQgEHke4ED5APAiW1fVl0pZcvspAnO7/kCGw2QXfzjDcw42nt6iOEjgx7aH6MUZ2nVHEtHdJyWhlY7BRPA1TwyUlJVEcQBMDpoykq13BM26VnuUlJU2AyQSEjLD+7kuSSbPttymp0oTCZja7VZTtuN3Gqo4HKadKIPzkFfx1jb59VckmeuYU+AAlBUlI+goOTuSSfphE2VVVK5aRLmqQz40F/nWhWOG5eP/2Q==")]
        [InlineData("progressive", "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wgARCAANABUDASIAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAABQAE/8QAFgEBAQEAAAAAAAAAAAAAAAAAAwAE/9oADAMBAAIQAxAAAAErWhpMi5yt/wD/xAAZEAACAwEAAAAAAAAAAAAAAAAAAgEDExH/2gAIAQEAAQUCWoikzESBUgz6f//EABoRAAICAwAAAAAAAAAAAAAAAAABAgQDUaH/2gAIAQMBAT8BwWmOxLb4f//EABgRAQADAQAAAAAAAAAAAAAAAAEAAhEx/9oACAECAQE/AS5gwvpyf//EABoQAAICAwAAAAAAAAAAAAAAAAABEBECITH/2gAIAQEABj8CjWNxZ1o//8QAHBABAAIBBQAAAAAAAAAAAAAAAQARECFBYYGh/9oACAEBAAE/IeOHuRYF/esRGqAHkn//2gAMAwEAAgADAAAAEBwv/8QAGREBAAIDAAAAAAAAAAAAAAAAAQAhEXGh/9oACAEDAQE/EIFtBqnTM//EABgRAQEAAwAAAAAAAAAAAAAAAAEAESHB/9oACAECAQE/ECMMry3gW//EABsQAQADAAMBAAAAAAAAAAAAAAEAESFBYZHB/9oACAEBAAE/ELKghYBN8y7xT2Z5zwhcBp0CfRn/2Q==")]
        [InlineData("grey", "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//wAALCAANABUBAREA/8QAFgABAQEAAAAAAAAAAAAAAAAABQQG/8QAIRAAAgICAgEFAAAAAAAAAAAAAQIDEQAEBSEiEyNhkcH/2gAIAQEAAD8AyurxN144tBwqgWygDKn4x0VfQ1Gmu78gtfeLaGlF1ietpRN7jdkC8vXj1lQETSR/CAfoOf/Z")]
        [InlineData("CMYK", "/9j/7gAOQWRvYmUAZAAAAAAA/9sAQwANCQoLCggNCwoLDg4NDxMgFRMSEhMnHB4XIC4pMTAuKS0sMzpKPjM2RjcsLUBXQUZMTlJTUjI+WmFaUGBKUVJP/8AAFAgADQAVBEMRAE0RAFkRAEsRAP/EABgAAQEBAQEAAAAAAAAAAAAAAAAGBwME/8QALxAAAQIEAwYFBAMAAAAAAAAAAQIDAAQFERIhoRMVIjFRYQYUFkFiByMkkTJxgf/aAA4EQwBNAFkASwAAPwCRo1sjrEz6c+GkRNKpfnbcN7xp0XNIA4feHpz4aRVN+EZKXlPM1FbTDIyxLNrmxNgOZNgchnCKOcnKrKS7G6qMKjjxbT8lDOzta38ud7n9d4enPhpBimeH3MeCnVB1KVEBxDCcKu4uoGx7gQjIKOSMPTLKNV3VL9NI6/T+Ubf2WP3tCL2kZ4Dc9Ybql+mkdqWgVNubrtT++6ywp0NDhSEpSVBCedh++dzckwisEs8/LtFmfmZS177FLZxf3jQrS3OG6pfppHtpsrM1hnzS59+V4UpDUqtTaEi3QHM9zc/5YQj/2Q==")]
        public void Images_OfEveryJpegKind_DecodeAsFnaDid(string kind, string file)
        {
            byte[] bytes = Convert.FromBase64String(file);
            SameAsFna(bytes);
            Assert.True(Images.JpegSize(bytes, out int width, out int height) && (width, height) == (21, 13), kind);
        }

        [SdlFact]
        public void AFileOfAnotherKind_GivesNoImage()
        {
            Assert.Null(Images.Decode(new MemoryStream(Convert.FromBase64String("R0lGODdhFQANAIIAAL7IgsGFgj3Hb0KFZ7pDjLwKGj5CNkAKCiwAAAAAFQANAAAIZQAPCBxIsIDBgwgLEFx4IKHDhQYiSjxIoKJFAhIzSrzIsaLGjAM6XhzwcYBJkQQOajTJckCAiwUCyJQZsSXLmThzGrBpcqbLnD4HCBhKFAAAk0aTKiXKtKjSp02jPp0alenUpwEBADs="))));
        }

        [FnaFact]
        public void APaletteImage_HasTheColoursAndTheAlphaOfItsPalette() => SameAsFna(
            RawPng(2, 2, 8, 3, [0, 0, 1, 0, 2, 0], false, ("PLTE", [10, 20, 30, 40, 50, 60, 70, 80, 90]), ("tRNS", [255, 128, 0])),
            [10, 20, 30, 255, 40, 50, 60, 128, 0, 0, 0, 0, 10, 20, 30, 255]);

        [FnaFact]
        public void A16BitImage_GivesTheHighBytes() => SameAsFna(
            RawPng(2, 1, 16, 6, [0, 1, 200, 2, 200, 3, 200, 255, 255, 9, 0, 8, 0, 7, 0, 128, 10], false), [1, 2, 3, 255, 9, 8, 7, 128]);

        [FnaFact]
        public void TransparentPixels_HaveColourZero() => SameAsFna(Png(Source, 3, 2).ToArray(), Decoded);

        [SdlFact]
        public void ABrokenFile_GivesNoImage()
        {
            byte[] png = Png(Source, 3, 2).ToArray();
            byte[] jpeg = Convert.FromBase64String("/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wAARCAANABUDASIAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAABgAF/8QAIRAAAgICAgEFAAAAAAAAAAAAAQIAAwQRBSEiEyNhkcH/xAAXAQADAQAAAAAAAAAAAAAAAAAAAwQF/8QAHxEAAgICAQUAAAAAAAAAAAAAAQIAEQMFEgQhcaHB/9oADAMBAAIRAxEAPwAri8TvXjNajhVA2ygCIMDCq6mnjYVTe43ZA3EJmUIrEWT8k3Q7RoWfjHRV9DEa7e9+QXX3KOF49bUBF1lfwgH6DKCZ+S2EBm62xyk9mYeONexc/9k=");
            byte[] noPixels = png.ToArray();
            noPixels[png.AsSpan().IndexOf("IDAT"u8) + 4] ^= 0xFF; // the head of the compressed data

            foreach (byte[] file in new[] { [], [1], [1, 2, 3, 4], png[..8], png[..40], png[..^13], noPixels, [0xFF, 0xD8], jpeg[..30], jpeg[..170] })
            {
                Assert.Null(Images.Decode(new MemoryStream(file)));
            }
        }

        [Theory]
        [InlineData(7168, 4096, 1 << 20, 16384, true)] // a facet
        [InlineData(16384, 8192, 1 << 20, 16384, true)] // the largest
        [InlineData(16384, 8193, 1 << 20, 16384, false)]
        [InlineData(16385, 1, 1 << 20, 16384, false)] // no texture of the device
        [InlineData(4294967295, 4294967295, 1 << 20, int.MaxValue, false)]
        [InlineData(0, 5, 1 << 20, 16384, false)]
        [InlineData(8256, 100, 100, 16384, true)] // the most that a PNG can pack
        [InlineData(8256, 101, 100, 16384, false)]
        public void APicture_IsTaken_WhenTheFileCanHoldIt(long width, long height, int length, int maxSide, bool taken) =>
            Assert.Equal(taken, Images.Plausible(width, height, maxSide, length, Images.PngPixelsPerByte));

        // A few bytes that claim 8000 x 8000: 256 MB, which SDL would allocate and clear before it looks at the data
        [SdlTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void AHeaderAlone_TakesNoMemory(bool png)
        {
            byte[] file = png ? Png(Source, 3, 2).ToArray() : [0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, 0x1F, 0x40, 0x1F, 0x40, 1, 1, 0x11, 0, 0xFF, 0xDA, 0, 8, 1, 1];
            if (png) new byte[] { 0, 0, 0x1F, 0x40, 0, 0, 0x1F, 0x40 }.CopyTo(file, 16);
            var stream = new Claiming(file);
            Assert.Null(Images.Decode(stream));
            Assert.Equal(png ? 1 : 3, stream.Reads); // the header, its end and the whole JPEG; nothing is given to SDL
        }

        [Fact]
        public void AFileOfTooManyBytes_IsNotRead()
        {
            var stream = new Claiming([0xFF, 0xD8, 0xFF, 0xC0]) { Claimed = 1L << 32 };
            Assert.Null(Images.Decode(stream));
            Assert.Equal(2, stream.Reads); // the header and its end
        }

        private sealed class Claiming(byte[] file) : MemoryStream(file)
        {
            public long Claimed = file.Length;
            public int Reads;
            public override long Length => Claimed;

            public override int Read(Span<byte> buffer)
            {
                Reads++;

                return base.Read(buffer);
            }
        }

        [Fact]
        public void SavePng_RefusesASideThatSdlWouldCutOff() =>
            Assert.Throws<ArgumentOutOfRangeException>(() => Images.SavePng(new MemoryStream(), 65536, 1, new byte[65536 * 4]));

        // the header alone claims 24000x24000, 2.2 GB as RGBA
        [SdlFact]
        public void AJpegTooBigAsRgba_GivesNoImage_AndNoSurfaceIsAllocated()
        {
            byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, 0x5D, 0xC0, 0x5D, 0xC0, 1, 1, 0x11, 0, 0xFF, 0xDA, 0, 8, 1, 1];
            var stream = new MemoryStream(jpeg);
            long peak = PeakMemory();
            long before = GC.GetAllocatedBytesForCurrentThread();

            DecodedImage image = Images.Decode(stream);

            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64 * 1024);
            Assert.Null(image);
            // the peak never falls: a process that was bigger before hides the surface, which run alone it does not
            Assert.InRange(PeakMemory() - peak, 0, 1L << 30);

            static long PeakMemory()
            {
                using var process = System.Diagnostics.Process.GetCurrentProcess();

                return process.PeakPagedMemorySize64;
            }
        }

        // SDL takes a palette without any alpha for an opaque one
        [FnaFact]
        public void APaletteOfOnlyTransparentEntries_GivesTransparentPixels()
        {
            var palette = new byte[256 * 3];
            new Random(5).NextBytes(palette);

            SameAsFna(RawPng(2, 2, 8, 3, [0, 0, 1, 0, 2, 255], false, ("PLTE", palette), ("tRNS", new byte[256])), new byte[16]);
        }

        // good for some reads, then broken
        private sealed class FailingStream(byte[] data, int reads) : MemoryStream(data)
        {
            private int _reads = reads;

            public override int Read(Span<byte> buffer) => _reads-- > 0 ? base.Read(buffer) : throw new IOException("broken");

            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        }

        [SdlTheory]
        [InlineData(false, 0)]
        [InlineData(false, 1)]
        [InlineData(true, 0)]
        [InlineData(true, 1)]
        public void AStreamThatCannotBeRead_GivesNoImage(bool jpeg, int reads)
        {
            byte[] file = jpeg ? [0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, 0, 8, 0, 8, 1, 1, 0x11, 0] : Png(Source, 3, 2).ToArray();

            Assert.Null(Images.Decode(new FailingStream(file, reads)));
        }

        // every length up to some vectors and a tail, in every place: with and without colour at alpha 0, and alpha 1 and 255
        [Fact]
        public void ClearTransparent_DoesWhatOnePixelAtATimeDoes()
        {
            uint[] kinds = [0x00332211, 0x00000000, 0x01332211, 0xFF332211];
            var random = new Random(7);

            for (int length = 0; length <= 8 * System.Numerics.Vector<uint>.Count + 3; length++)
            {
                for (int turn = 0; turn < 20; turn++)
                {
                    var pixels = new uint[length + 2];
                    var expected = new uint[length + 2];

                    for (int i = 0; i < pixels.Length; i++)
                    {
                        pixels[i] = kinds[turn < kinds.Length ? (turn + i) % kinds.Length : random.Next(kinds.Length)];
                        expected[i] = i > 0 && i <= length && pixels[i] >> 24 == 0 ? 0 : pixels[i];
                    }

                    Images.ClearTransparent(MemoryMarshal.AsBytes(pixels.AsSpan(1, length)));

                    Assert.Equal(expected, pixels);
                }
            }
        }

        // a stream may give less than was asked for; stb_image takes that for the end
        private sealed class SlowStream(byte[] data) : MemoryStream(data)
        {
            public override int Read(Span<byte> buffer) => base.Read(buffer.Length > 5 ? buffer[..5] : buffer);
        }

        [SdlFact]
        public void AStream_IsReadFromItsPosition_InAnyPortions()
        {
            byte[] png = Png(Source, 3, 2).ToArray();
            using DecodedImage image = Images.Decode(new SlowStream([1, 2, 3, .. png]) { Position = 3 });

            Assert.Equal(Decoded, image.Span.ToArray());
        }

        // the facet image of the world map
        [SdlFact]
        public void ABigMap_IsNotCopiedToTheManagedHeap()
        {
            const int Width = 7170, Height = 4098;
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

            try
            {
                var pixels = new byte[Width * Height * 4];
                MemoryMarshal.Cast<byte, uint>(pixels).Fill(0xFF102030);
                Uo.Render.Png.Write(path, Width, Height, pixels);

                using FileStream file = File.OpenRead(path);
                long before = GC.GetAllocatedBytesForCurrentThread();
                DecodedImage image = Images.Decode(file);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

                Assert.InRange(allocated, 0, 64 * 1024);
                Assert.True(image.Span.SequenceEqual(pixels));
                image.Dispose();
                image.Dispose();
                Assert.Equal(IntPtr.Zero, image.Pixels);
                Assert.True(image.Span.IsEmpty);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [SdlFact]
        public void LoadTexture_Rewinds_A_Stream_At_Its_End()
        {
            MemoryStream stream = Png(Source, 3, 2);
            stream.Position = stream.Length;

            Assert.Equal(3, Images.LoadTexture(new RecordingGfxDevice(), stream).Width);
        }

        [SdlFact]
        public void LoadTexture_Refuses_What_Is_No_Image_And_Makes_No_Texture()
        {
            var device = new RecordingGfxDevice();

            Assert.Throws<InvalidDataException>(() => Images.LoadTexture(device, new MemoryStream(new byte[] { 1, 2, 3, 4 })));
            Assert.Empty(device.Calls);
        }

        [SdlFact]
        public void SavePng_Writes_Every_Pixel_As_It_Is()
        {
            var file = new MemoryStream();
            Images.SavePng(file, 3, 2, Decoded);
            file.Position = 0;

            Assert.Equal(Decoded, ((RecordingGfxDevice.Texture)Images.LoadTexture(new RecordingGfxDevice(), file)).Pixels);
        }

        [Fact]
        public void SaveTarget_Makes_No_File_When_The_Target_Cannot_Be_Read()
        {
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            var device = new RecordingGfxDevice { BackBufferSampleCount = 4 };
            GfxTarget target = device.CreateTarget(4, 4, GfxFormat.BackBuffer, GfxDepthBuffer.None, true);
            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, default);
            Assert.Throws<InvalidOperationException>(() => Images.SaveTarget(device, path, target)); // not resolved yet
            Assert.False(File.Exists(path));

            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            target.Dispose();
            Assert.Throws<ObjectDisposedException>(() => Images.SaveTarget(device, path, target));
            Assert.False(File.Exists(path));
        }

        [SdlFact]
        public void SavePng_Throws_What_The_Stream_Threw()
        {
            var closed = new MemoryStream();
            closed.Dispose();

            Assert.Throws<ObjectDisposedException>(() => Images.SavePng(closed, 3, 2, Decoded));
            Assert.Throws<ArgumentException>(() => Images.SavePng(new MemoryStream(), 3, 3, Decoded));
        }

        // FNA's reader is another program than SDL's writer
        [FnaFact]
        public void ASavedPicture_IsTheSameForFna()
        {
            var pixels = new byte[61 * 43 * 4];
            new Random(3).NextBytes(pixels);

            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] |= 1; // no transparent one: a reader clears its colour
            }

            var file = new MemoryStream();
            Images.SavePng(file, 61, 43, pixels);
            SameAsFna(file.ToArray(), pixels);
        }
    }
}
