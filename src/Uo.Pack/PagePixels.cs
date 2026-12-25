using System.Runtime.InteropServices;

namespace Uo.Pack;

/// <summary>Skyline bottom-left rectangle packer.</summary>
public sealed class SkylinePacker
{
    private readonly int _w, _h;
    private readonly List<(int X, int Y, int W)> _nodes = new();
    public long UsedArea { get; private set; }

    public SkylinePacker(int w, int h) { _w = w; _h = h; _nodes.Add((0, 0, w)); }

    public bool TryInsert(int w, int h, out int x, out int y)
    {
        int bestIdx = -1, bestTop = int.MaxValue, bestWidth = int.MaxValue;
        x = y = 0;
        for (int i = 0; i < _nodes.Count; i++)
        {
            int fy = Fit(i, w, h);
            if (fy < 0) continue;
            int top = fy + h;
            if (top < bestTop || (top == bestTop && _nodes[i].W < bestWidth))
            {
                bestIdx = i; bestTop = top; bestWidth = _nodes[i].W; x = _nodes[i].X; y = fy;
            }
        }
        if (bestIdx < 0) return false;
        Add(bestIdx, x, y, w, h);
        UsedArea += (long)w * h;
        return true;
    }

    private int Fit(int i, int w, int h)
    {
        int x = _nodes[i].X;
        if (x + w > _w) return -1;
        int widthLeft = w, y = 0;
        while (widthLeft > 0)
        {
            if (i >= _nodes.Count) return -1;
            y = Math.Max(y, _nodes[i].Y);
            if (y + h > _h) return -1;
            widthLeft -= _nodes[i].W;
            i++;
        }
        return y;
    }

    private void Add(int idx, int x, int y, int w, int h)
    {
        _nodes.Insert(idx, (x, y + h, w));
        for (int i = idx + 1; i < _nodes.Count; i++)
        {
            var prev = _nodes[i - 1];
            var n = _nodes[i];
            if (n.X < prev.X + prev.W)
            {
                int shrink = prev.X + prev.W - n.X;
                if (n.W - shrink <= 0) { _nodes.RemoveAt(i); i--; }
                else { _nodes[i] = (n.X + shrink, n.Y, n.W - shrink); break; }
            }
            else break;
        }
        for (int i = 0; i < _nodes.Count - 1; i++)
        {
            if (_nodes[i].Y == _nodes[i + 1].Y)
            {
                _nodes[i] = (_nodes[i].X, _nodes[i].Y, _nodes[i].W + _nodes[i + 1].W);
                _nodes.RemoveAt(i + 1);
                i--;
            }
        }
    }
}

/// <summary>Page texels as the converter writes them. The client's own art layout (<see cref="ArtLayout"/>) uses the same code.</summary>
public static class PagePixels
{
    /// <summary>
    /// RGBA8 chain -> B5G5R5A1 chain. Colour channels are rounded to 5 bits ((v*31+127)/255, which maps UO's expanded
    /// values back to their original 5-bit codes exactly); alpha = a >= 128. Texels with alpha 0 are stored as 0.
    /// </summary>
    public static byte[] EncodeB5G5R5A1(ReadOnlySpan<byte> rgbaChain, int size, int mips)
    {
        var outBuf = new byte[AtlasPage.ChainBytes(size, mips, PixelFormat.B5G5R5A1)];
        EncodeB5G5R5A1(rgbaChain, outBuf);
        return outBuf;
    }

    /// <summary>As above into <paramref name="chain"/>, two bytes a texel.</summary>
    public static void EncodeB5G5R5A1(ReadOnlySpan<byte> rgbaChain, Span<byte> chain)
    {
        var src = MemoryMarshal.Cast<byte, uint>(rgbaChain);
        var dst = MemoryMarshal.Cast<byte, ushort>(chain);
        for (int i = 0; i < dst.Length; i++)
        {
            uint v = src[i];
            if ((v >> 24) < 128) { dst[i] = 0; continue; }
            uint r = ((v & 0xFF) * 31 + 127) / 255, g = (((v >> 8) & 0xFF) * 31 + 127) / 255, b = (((v >> 16) & 0xFF) * 31 + 127) / 255;
            dst[i] = (ushort)(b | (g << 5) | (r << 10) | 0x8000);
        }
    }

    // 5 bits to 8 as the converter's source colours are expanded (ClassicUO's colour table), not as the GPU samples them
    private static readonly byte[] Expand5 = [.. Enumerable.Range(0, 32).Select(v => (byte)(v * 255 / 31))];

    /// <summary>B5G5R5A1 to the RGBA8 the converter built the page from; texels without the alpha bit become 0.</summary>
    public static void DecodeB5G5R5A1(ReadOnlySpan<ushort> src, Span<uint> dst)
    {
        var e = Expand5;
        for (int i = 0; i < src.Length; i++)
        {
            uint v = src[i];
            dst[i] = v < 0x8000 ? 0 : e[(v >> 10) & 31] | ((uint)e[(v >> 5) & 31] << 8) | ((uint)e[v & 31] << 16) | 0xFF000000;
        }
    }

    /// <summary>Alpha-aware 2×2 box filter: colors are weighted by alpha (premultiply, average, unpremultiply).</summary>
    public static void BuildMips(Span<byte> chain, int size, int mips)
    {
        int off = 0;
        for (int m = 1; m < mips; m++)
        {
            int ss = size >> (m - 1), ds = size >> m;
            var src = MemoryMarshal.Cast<byte, uint>(chain.Slice(off, AtlasPage.MipBytes(size, m - 1)));
            off += AtlasPage.MipBytes(size, m - 1);
            var dst = MemoryMarshal.Cast<byte, uint>(chain.Slice(off, AtlasPage.MipBytes(size, m)));
            for (int y = 0; y < ds; y++)
            {
                var r0 = src.Slice(2 * y * ss, ss);
                var r1 = src.Slice((2 * y + 1) * ss, ss);
                var drow = dst.Slice(y * ds, ds);
                for (int x = 0; x < ds; x++)
                {
                    uint a = r0[2 * x], b = r0[2 * x + 1], c = r1[2 * x], d = r1[2 * x + 1];
                    if ((a | b | c | d) == 0) { drow[x] = 0; continue; }
                    uint aa = a >> 24, ab = b >> 24, ac = c >> 24, ad = d >> 24;
                    uint sa = aa + ab + ac + ad;
                    if (sa == 0) { drow[x] = 0; continue; }
                    uint sr = (a & 0xFF) * aa + (b & 0xFF) * ab + (c & 0xFF) * ac + (d & 0xFF) * ad;
                    uint sg = ((a >> 8) & 0xFF) * aa + ((b >> 8) & 0xFF) * ab + ((c >> 8) & 0xFF) * ac + ((d >> 8) & 0xFF) * ad;
                    uint sb = ((a >> 16) & 0xFF) * aa + ((b >> 16) & 0xFF) * ab + ((c >> 16) & 0xFF) * ac + ((d >> 16) & 0xFF) * ad;
                    uint half = sa >> 1;
                    uint r = (sr + half) / sa, gg = (sg + half) / sa, bb = (sb + half) / sa;
                    uint al = (sa + 2) >> 2;
                    drow[x] = r | (gg << 8) | (bb << 16) | (al << 24);
                }
            }
        }
    }
}
