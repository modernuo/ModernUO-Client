using FluentAssertions;
using Uo.Pack.WorldMap;
using Xunit;

namespace ClassicUO.UnitTests.Game.WorldMapTiles
{
    public class MapLevelsTests
    {
        private const int Margin = MapLevels.SharpenMargin;

        private static uint Rgb(int r, int g, int b) => 0xFF00_0000u | ((uint)b << 16) | ((uint)g << 8) | (uint)r;

        private static uint Gray(int v) => Rgb(v, v, v);

        private static float Lum(uint p) => 0.299f * (p & 0xFF) + 0.587f * ((p >> 8) & 0xFF) + 0.114f * ((p >> 16) & 0xFF);

        /// <summary>A picture with its margin, as <see cref="MapLevels.Sharpen"/> takes it.</summary>
        private static uint[] Picture(int width, int height, Func<int, int, uint> pixel)
        {
            int stride = width + 2 * Margin;
            var source = new uint[stride * (height + 2 * Margin)];

            for (int y = -Margin; y < height + Margin; y++)
            {
                for (int x = -Margin; x < width + Margin; x++)
                {
                    source[(y + Margin) * stride + x + Margin] = pixel(x, y);
                }
            }

            return source;
        }

        private static uint[] Sharpen(int width, int height, Func<int, int, uint> pixel)
        {
            var result = new uint[width * height];
            MapLevels.Sharpen(Picture(width, height, pixel), width + 2 * Margin, width, height, result);

            return result;
        }

        /// <summary>Faint noise: busy enough to sharpen, quiet enough that the gain stays above zero.</summary>
        private static Func<int, int, uint> Noise(int seed, int low, int spread)
        {
            var random = new Random(seed);
            var pixels = new uint[128 * 128];

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = Rgb(low + random.Next(spread), low + random.Next(spread), low + random.Next(spread));
            }

            return (x, y) => pixels[((y + 32) & 127) * 128 + ((x + 32) & 127)];
        }

        [Fact]
        public void Average_Of_A_Checkerboard_Is_The_Mean()
        {
            var cells = new uint[8 * 8];

            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = ((i & 7) + (i >> 3)) % 2 == 0 ? Rgb(10, 0, 255) : Rgb(21, 100, 255);
            }

            foreach (int n in new[] { 2, 4, 8 })
            {
                var result = new uint[8 / n * (8 / n)];
                MapLevels.Average(cells, 8, n, result);

                result.Should().AllBeEquivalentTo(Rgb(16, 50, 255), $"{n} cells per pixel rounds 15.5 up");
            }
        }

        [Fact]
        public void Average_At_One_Cell_Per_Pixel_Copies_The_Cells()
        {
            uint[] cells = { Rgb(1, 2, 3), 0, Rgb(255, 254, 253), Rgb(7, 8, 9) };
            var result = new uint[4];

            MapLevels.Average(cells, 2, 1, result);

            result.Should().Equal(cells);
        }

        [Fact]
        public void Average_Is_The_Mean_Of_The_Cells_Not_Of_Halved_Levels()
        {
            var cells = new uint[4 * 4];
            Array.Fill(cells, Gray(0));
            cells[0] = cells[2] = cells[8] = Gray(2); // one cell in three of the four 2 x 2 blocks
            var result = new uint[1];

            MapLevels.Average(cells, 4, 4, result);

            // 6 / 16 rounds to 0; halving rounds each block's 2 / 4 up to 1, then 3 / 4 up to 1
            result[0].Should().Be(Gray(0));
        }

        [Fact]
        public void Average_At_Sixteen_Cells_Per_Pixel_Does_Not_Overflow()
        {
            var cells = new uint[16 * 16];
            Array.Fill(cells, Gray(255));
            var result = new uint[1];

            MapLevels.Average(cells, 16, 16, result);

            result[0].Should().Be(Gray(255));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(17)]
        public void Average_Refuses_A_Cell_Count_Out_Of_Range(int cellsPerPixel)
        {
            Action act = () => MapLevels.Average(new uint[34 * 34], 34, cellsPerPixel, new uint[34 * 34]);

            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void Average_Refuses_A_Size_That_Would_Drop_Cells()
        {
            Action act = () => MapLevels.Average(new uint[10 * 10], 10, 4, new uint[4]);

            act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Average_Ignores_Cells_Outside_The_Facet()
        {
            var cells = new uint[4 * 4];
            cells[0] = Rgb(200, 100, 50);
            cells[1] = Rgb(100, 100, 50);
            var result = new uint[4];
            Array.Fill(result, 0xDEADBEEF);

            MapLevels.Average(cells, 4, 2, result);

            result.Should().Equal(Rgb(150, 100, 50), 0u, 0u, 0u);
        }

        [Fact]
        public void Sharpen_Leaves_A_Flat_Area_Unchanged()
        {
            foreach (uint colour in new[] { Rgb(0, 0, 0), Rgb(37, 143, 201), Rgb(255, 255, 255) })
            {
                Sharpen(19, 11, (_, _) => colour).Should().AllBeEquivalentTo(colour);
            }
        }

        [Fact]
        public void Sharpen_Deepens_A_Soft_Edge()
        {
            int[] ramp = { 100, 110, 130, 140 };
            uint[] result = Sharpen(32, 4, (x, _) => Gray(ramp[Math.Clamp(x - 14, 0, 3)]));

            (result[15] & 0xFF).Should().BeLessThan(110);
            (result[16] & 0xFF).Should().BeGreaterThan(130);
        }

        [Theory]
        [InlineData(1, 90, 24)]
        [InlineData(2, 0, 30)]
        [InlineData(3, 0, 256)]
        public void Sharpen_Never_Leaves_The_Range_Of_Its_Neighbours(int seed, int low, int spread)
        {
            const int Width = 45, Height = 33;
            Func<int, int, uint> pixel = Noise(seed, low, spread);
            uint[] result = Sharpen(Width, Height, pixel);

            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    float min = float.MaxValue, max = float.MinValue;

                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            float l = Lum(pixel(x + dx, y + dy));
                            min = Math.Min(min, l);
                            max = Math.Max(max, l);
                        }
                    }

                    Lum(result[y * Width + x]).Should().BeInRange(min - 1, max + 1, $"pixel {x},{y}");
                }
            }
        }

        [Fact]
        public void Sharpen_Gives_The_Same_Pixels_On_Both_Sides_Of_A_Tile_Border()
        {
            const int Width = 37, Height = 21, Cut = 19;
            Func<int, int, uint> pixel = Noise(7, 80, 30);
            uint[] whole = Sharpen(Width, Height, pixel);
            uint[] left = Sharpen(Cut, Height, pixel);
            uint[] right = Sharpen(Width - Cut, Height, (x, y) => pixel(x + Cut, y));

            for (int y = 0; y < Height; y++)
            {
                left.AsSpan(y * Cut, Cut).ToArray().Should().Equal(whole.AsSpan(y * Width, Cut).ToArray());
                right.AsSpan(y * (Width - Cut), Width - Cut).ToArray()
                    .Should().Equal(whole.AsSpan(y * Width + Cut, Width - Cut).ToArray());
            }

            const int Row = 9;
            uint[] top = Sharpen(Width, Row, pixel);
            uint[] bottom = Sharpen(Width, Height - Row, (x, y) => pixel(x, y + Row));

            top.Should().Equal(whole.AsSpan(0, Row * Width).ToArray());
            bottom.Should().Equal(whole.AsSpan(Row * Width).ToArray());
        }

        [Theory]
        [InlineData(0, 0, 23, 17)]
        [InlineData(-3, -5, 40, 40)]
        [InlineData(5, 4, 12, 9)]
        public void Sharpen_At_A_Facet_Edge_Reads_The_Nearest_Cell_Inside(int left, int top, int right, int bottom)
        {
            const int Width = 24, Height = 18;
            Func<int, int, uint> pixel = Noise(11, 80, 30);
            bool Inside(int x, int y) => x >= left && x < right && y >= top && y < bottom;

            uint[] cut = Sharpen(Width, Height, (x, y) => Inside(x, y) ? pixel(x, y) : 0u);
            uint[] extended = Sharpen(Width, Height,
                (x, y) => pixel(Math.Clamp(x, left, right - 1), Math.Clamp(y, top, bottom - 1)));

            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    cut[y * Width + x].Should().Be(Inside(x, y) ? extended[y * Width + x] : 0u, $"pixel {x},{y}");
                }
            }
        }

        [Fact]
        public void Sharpen_Of_A_Tile_Outside_The_Facet_Is_Empty()
        {
            var result = new uint[16 * 16];
            Array.Fill(result, 0xDEADBEEF);

            MapLevels.Sharpen(new uint[32 * 32], 32, 16, 16, result);

            result.Should().AllBeEquivalentTo(0u);
        }

        [Fact]
        public void Sharpen_Reads_A_Source_Wider_Than_The_Picture()
        {
            const int Width = 20, Height = 10, Stride = Width + 2 * Margin + 5;
            Func<int, int, uint> pixel = Noise(13, 80, 30);
            var source = new uint[Stride * (Height + 2 * Margin)];

            for (int y = 0; y < Height + 2 * Margin; y++)
            {
                for (int x = 0; x < Width + 2 * Margin; x++)
                {
                    source[y * Stride + x] = pixel(x - Margin, y - Margin);
                }
            }

            var result = new uint[Width * Height];
            MapLevels.Sharpen(source, Stride, Width, Height, result);

            result.Should().Equal(Sharpen(Width, Height, pixel));
        }
    }
}
