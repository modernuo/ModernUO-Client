using System.Numerics;
using System.Runtime.InteropServices;
using Uo.Buffers;

namespace Uo.Pack.WorldMap;

/// <summary>The world map's zoomed-out levels, on RGBA8 cells (R in the low byte). A pixel of 0 means outside the facet,
/// and nothing else: every other pixel has alpha 0xFF, and the tile builder writes unmapped blocks inside the facet as
/// opaque black (0xFF000000).</summary>
public static class MapLevels
{
    /// <summary>Extra pixels <see cref="Sharpen"/> reads on each side of the picture: the wide blur reaches 7, the
    /// neighbour range 1.</summary>
    public const int SharpenMargin = 8;

    private const int MaxCellsPerPixel = 16; // 255 * 16 * 16 still fits a 16-bit lane
    private const float Strength = 1.6f;
    private const float BusyLimit = 22f;

    private static readonly float[] FineKernel = Gaussian(1.0);
    private static readonly float[] WideKernel = Gaussian(2.0);

    /// <summary>Averages a <paramref name="size"/> x <paramref name="size"/> square of cells into
    /// size / <paramref name="cellsPerPixel"/> pixels a side. A pixel is the mean of its cells inside the facet, or 0
    /// when it has none. Each level averages the 1:1 cells, so rounding does not pile up. <paramref name="size"/> must be a
    /// multiple of <paramref name="cellsPerPixel"/>.</summary>
    public static void Average(ReadOnlySpan<uint> cells, int size, int cellsPerPixel, Span<uint> result)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellsPerPixel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cellsPerPixel, MaxCellsPerPixel);

        if (size % cellsPerPixel != 0)
        {
            throw new ArgumentException($"{size} cells a side do not divide by {cellsPerPixel}.", nameof(size));
        }

        int side = size / cellsPerPixel;

        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                // two channels per word, 16 bits each; outside cells are 0 and add nothing
                uint redBlue = 0, greenAlpha = 0;

                for (int row = 0; row < cellsPerPixel; row++)
                {
                    foreach (uint cell in cells.Slice((y * cellsPerPixel + row) * size + x * cellsPerPixel, cellsPerPixel))
                    {
                        redBlue += cell & 0x00FF00FF;
                        greenAlpha += (cell >> 8) & 0x00FF00FF;
                    }
                }

                uint count = (greenAlpha >> 16) / 0xFF;
                uint pixel = 0;

                if (count != 0)
                {
                    uint half = count / 2;
                    uint r = ((redBlue & 0xFFFF) + half) / count;
                    uint g = ((greenAlpha & 0xFFFF) + half) / count;
                    uint b = ((redBlue >> 16) + half) / count;
                    pixel = 0xFF00_0000u | (b << 16) | (g << 8) | r;
                }

                result[y * side + x] = pixel;
            }
        }
    }

    /// <summary>A gentle unsharp mask on luminance: weaker where the picture is already busy (towns), and never beyond
    /// the range of the 3 x 3 neighbours, so it makes no halos. <paramref name="source"/> holds the picture with
    /// <see cref="SharpenMargin"/> extra pixels on each side; <paramref name="result"/> gets
    /// <paramref name="width"/> x <paramref name="height"/> pixels.</summary>
    public static void Sharpen(ReadOnlySpan<uint> source, int sourceStride, int width, int height, Span<uint> result)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int lanes = Vector<float>.Count;
        int inner = (width + lanes - 1) / lanes * lanes; // whole vectors only; the extra columns are never stored
        int stride = inner + 2 * SharpenMargin;
        int rows = height + 2 * SharpenMargin;
        int plane = stride * rows;
        int output = inner * height;
        int pass = inner * (height + 2 * (WideKernel.Length / 2));

        // uint: LargeBufferPool has no element-type slot for float
        uint[] rented = BufferPool.Rent<uint>(2 * plane + pass + 3 * output);

        try
        {
            Span<float> scratch = MemoryMarshal.Cast<uint, float>(rented.AsSpan());
            Span<float> luminance = scratch.Slice(0, plane);
            Span<float> squared = scratch.Slice(plane, plane);
            Span<float> across = scratch.Slice(2 * plane, pass);
            Span<float> fine = scratch.Slice(2 * plane + pass, output);
            Span<float> mean = scratch.Slice(2 * plane + pass + output, output);
            Span<float> meanSquare = scratch.Slice(2 * plane + pass + 2 * output, output);

            if (!Luminance(source, sourceStride, width + 2 * SharpenMargin, rows, luminance, stride))
            {
                for (int y = 0; y < height; y++)
                {
                    result.Slice(y * width, width).Clear();
                }

                return;
            }

            for (int i = 0; i < plane; i++)
            {
                squared[i] = luminance[i] * luminance[i];
            }

            Blur(luminance, stride, FineKernel, across, fine, inner, height);
            Blur(luminance, stride, WideKernel, across, mean, inner, height);
            Blur(squared, stride, WideKernel, across, meanSquare, inner, height);
            Apply(source, sourceStride, width, height, inner, luminance, stride, fine, mean, meanSquare, result);
        }
        finally
        {
            BufferPool.Return(rented);
        }
    }

    /// <summary>Fills the luminance plane. Rule at the facet's edge: a pixel outside takes the luminance of the nearest
    /// pixel inside (along its row, then by row). With no 0 pixel inside the facet (see the class) that depends only on the
    /// facet's rectangle, so neighbouring tiles agree.
    /// False when nothing is inside.</summary>
    private static bool Luminance(ReadOnlySpan<uint> source, int sourceStride, int width, int rows, Span<float> plane,
        int stride)
    {
        int firstRow = -1;

        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<uint> from = source.Slice(y * sourceStride, width);
            Span<float> to = plane.Slice(y * stride, stride);
            int first = -1;
            float last = 0;

            for (int x = 0; x < width; x++)
            {
                uint pixel = from[x];

                if (pixel != 0)
                {
                    last = Luminance(pixel);
                    first = first < 0 ? x : first;
                }

                to[x] = last;
            }

            if (first < 0)
            {
                if (firstRow >= 0)
                {
                    plane.Slice((y - 1) * stride, stride).CopyTo(to);
                }

                continue;
            }

            to[..first].Fill(to[first]);
            to[width..].Fill(last);
            firstRow = firstRow < 0 ? y : firstRow;
        }

        for (int y = 0; y < firstRow; y++)
        {
            plane.Slice(firstRow * stride, stride).CopyTo(plane.Slice(y * stride, stride));
        }

        return firstRow >= 0;
    }

    private static float Luminance(uint pixel) =>
        0.299f * (pixel & 0xFF) + 0.587f * ((pixel >> 8) & 0xFF) + 0.114f * ((pixel >> 16) & 0xFF);

    /// <summary>Separable blur of the picture inside a plane with margins, into a width x height block.</summary>
    private static void Blur(ReadOnlySpan<float> plane, int stride, float[] kernel, Span<float> across,
        Span<float> result, int width, int height)
    {
        int radius = kernel.Length / 2;
        int top = (SharpenMargin - radius) * stride + SharpenMargin - radius;
        Convolve(plane[top..], stride, 1, kernel, across, width, height + 2 * radius);
        Convolve(across, width, width, kernel, result, width, height);
    }

    /// <summary>result[y * width + x] = sum of kernel[i] * source[y * sourceStride + x + i * step];
    /// <paramref name="width"/> is a whole number of vectors.</summary>
    private static void Convolve(ReadOnlySpan<float> source, int sourceStride, int step, float[] kernel,
        Span<float> result, int width, int height)
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x += Vector<float>.Count)
            {
                int at = y * sourceStride + x;
                var sum = Vector<float>.Zero;

                for (int i = 0; i < kernel.Length; i++)
                {
                    sum += new Vector<float>(source[(at + i * step)..]) * kernel[i];
                }

                sum.CopyTo(result[(y * width + x)..]);
            }
        }
    }

    private static void Apply(ReadOnlySpan<uint> source, int sourceStride, int width, int height, int inner,
        ReadOnlySpan<float> luminance, int stride, ReadOnlySpan<float> fine, ReadOnlySpan<float> mean,
        ReadOnlySpan<float> meanSquare, Span<uint> result)
    {
        Span<float> ratios = stackalloc float[Vector<float>.Count];
        var one = Vector<float>.One;

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<uint> from = source.Slice((y + SharpenMargin) * sourceStride + SharpenMargin, width);
            Span<uint> to = result.Slice(y * width, width);

            for (int x = 0; x < width; x += Vector<float>.Count)
            {
                int at = (y + SharpenMargin) * stride + SharpenMargin + x;
                var centre = new Vector<float>(luminance[at..]);
                Vector<float> low = centre, high = centre;

                for (int row = -stride; row <= stride; row += stride)
                {
                    for (int column = -1; column <= 1; column++)
                    {
                        var neighbour = new Vector<float>(luminance[(at + row + column)..]);
                        low = Vector.Min(low, neighbour);
                        high = Vector.Max(high, neighbour);
                    }
                }

                int blurred = y * inner + x;
                var average = new Vector<float>(mean[blurred..]);
                var variance = new Vector<float>(meanSquare[blurred..]) - average * average;
                var busy = Vector.SquareRoot(Vector.Max(variance, Vector<float>.Zero));
                var gain = Vector.Min(Vector.Max(one - busy / new Vector<float>(BusyLimit), Vector<float>.Zero), one)
                    * Strength;
                var target = centre + gain * (centre - new Vector<float>(fine[blurred..]));
                target = Vector.Min(Vector.Max(target, low), high);
                ((target + one) / (centre + one)).CopyTo(ratios);

                for (int i = 0, end = Math.Min(Vector<float>.Count, width - x); i < end; i++)
                {
                    uint pixel = from[x + i];
                    to[x + i] = pixel == 0 ? 0 : Scale(pixel, ratios[i]);
                }
            }
        }
    }

    private static uint Scale(uint pixel, float ratio)
    {
        uint r = (uint)Math.Min(255f, (pixel & 0xFF) * ratio + 0.5f);
        uint g = (uint)Math.Min(255f, ((pixel >> 8) & 0xFF) * ratio + 0.5f);
        uint b = (uint)Math.Min(255f, ((pixel >> 16) & 0xFF) * ratio + 0.5f);

        return 0xFF00_0000u | (b << 16) | (g << 8) | r;
    }

    /// <summary>Normalised weights, reaching int(3 * sigma) + 1 pixels to each side.</summary>
    private static float[] Gaussian(double sigma)
    {
        int radius = (int)(3 * sigma) + 1;
        var weights = new double[2 * radius + 1];
        double total = 0;

        for (int i = 0; i < weights.Length; i++)
        {
            double d = i - radius;
            total += weights[i] = Math.Exp(-d * d / (2 * sigma * sigma));
        }

        return Array.ConvertAll(weights, w => (float)(w / total));
    }
}
