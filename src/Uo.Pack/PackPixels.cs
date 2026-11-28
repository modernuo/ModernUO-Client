using System.Runtime.InteropServices;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using Uo.Render;

namespace Uo.Pack;

/// <summary>Canonical pack texels to RGBA8 (red in the low byte), shared by CPU sprites and offline binding.</summary>
public static class PackPixels
{
    public static void ExpandPalette(ReadOnlySpan<ushort> raw, Span<uint> palette)
    {
        PixelExpand.Expand(raw, palette);
        palette[0] = 0;
    }

    public static void Decode(PixelFormat format, ReadOnlySpan<byte> texels, int width, int height,
        ReadOnlySpan<uint> palette, Span<uint> pixels)
    {
        int count = checked(width * height);
        pixels = pixels[..count];
        switch (format)
        {
            case PixelFormat.Indexed8:
                for (int i = 0; i < count; i++) pixels[i] = palette[texels[i]];
                break;
            case PixelFormat.B5G5R5A1:
                PixelExpand.Expand(MemoryMarshal.Cast<byte, ushort>(texels)[..count], pixels);
                break;
            case PixelFormat.Rgba8:
                MemoryMarshal.Cast<byte, uint>(texels)[..count].CopyTo(pixels);
                break;
            case PixelFormat.Bc7:
                var decoder = new BcDecoder();
                decoder.Options.IsParallel = false;
                var decoded = decoder.DecodeRaw(texels.ToArray(), width, height, CompressionFormat.Bc7);
                MemoryMarshal.Cast<ColorRgba32, uint>(decoded.AsSpan()).CopyTo(pixels);
                break;
            default:
                throw new NotSupportedException($"pack pixel format {format}");
        }
    }
}
