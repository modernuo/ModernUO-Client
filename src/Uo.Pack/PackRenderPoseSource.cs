using System.Security.Cryptography;
using Uo.Pack;


namespace Uo.Pack;

internal readonly record struct PackPoseReadBudget(int MaxFrames, long MaxPixels)
{
    public static PackPoseReadBudget Default => new(RenderMetadataFile.MaxRows, 64L * 1024 * 1024);
    internal void Check(long frames, long pixels)
    {
        if (MaxFrames <= 0 || MaxFrames > RenderMetadataFile.MaxRows || MaxPixels <= 0 || MaxPixels > 64L * 1024 * 1024 || frames > MaxFrames || pixels > MaxPixels)
            throw new InvalidDataException("render content: source frame/pixel budget; select fewer bodies");
    }
}

internal sealed class PackPoseContentFrame
{
    private readonly uint[] _pixels;
    public PoseKey Key { get; }
    public int Width { get; }
    public int Height { get; }
    public short CenterX { get; }
    public short CenterY { get; }
    public bool Mirrored { get; }
    public ReadOnlySpan<uint> Pixels => _pixels;
    public PackPoseContentFrame(PoseKey key, int width, int height, short centerX, short centerY, ReadOnlySpan<uint> pixels, bool mirrored = false)
    {
        if (key.Pose != PoseKind.Live || key.Direction > 7 || width < 0 || height < 0 || width > 4096 || height > 4096 ||
            (long)width * height != pixels.Length) throw new InvalidDataException("render content: dimensions/key");
        Key = key; Width = width; Height = height; CenterX = centerX; CenterY = centerY; Mirrored = mirrored;
        _pixels = pixels.ToArray();
        // Transparent RGB is not visible art and may change during atlas encoding.
        for (int i = 0; i < _pixels.Length; i++) if ((_pixels[i] >> 24) == 0) _pixels[i] = 0;
    }
}

/// <summary>Session admission follows the mobile reader's canonical direction and mirror policy. Signature v1: logical action/direction/ordinal, center, dimensions, mirror and RGBA pixels.</summary>
public sealed class PackRenderPoseSource : IRenderPoseSource
{
    private readonly PackPoseContentFrame[] _frames;
    private readonly Dictionary<PoseKey, PackPoseContentFrame> _index;
    private readonly Dictionary<ushort, string> _hashes = new();
    public IEnumerable<PoseKey> Keys => _frames.Select(f => f.Key);
    internal IReadOnlyList<PackPoseContentFrame> Frames { get; }
    internal PackRenderPoseSource(IEnumerable<PackPoseContentFrame> frames)
    {
        _frames = frames.OrderBy(f => f.Key.Body).ThenBy(f => f.Key.Action).ThenBy(f => f.Key.Direction).ThenBy(f => f.Key.Frame).ToArray();
        PackPoseReadBudget.Default.Check(_frames.Length, _frames.Sum(f => (long)f.Width * f.Height));
        _index = new();
        foreach (var f in _frames) if (!_index.TryAdd(f.Key, f)) throw new InvalidDataException("render content: duplicate frame");
        Frames = Array.AsReadOnly(_frames);
        foreach (var body in _frames.GroupBy(f => f.Key.Body))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var stream = new HashStream(hash); using var w = new BinaryWriter(stream);
            w.Write("CUO-resolved-pose-content-v1"); w.Write(body.Key); w.Write(body.Count());
            foreach (var f in body)
            {
                w.Write(f.Key.Action); w.Write(f.Key.Direction); w.Write(f.Key.Frame); w.Write(f.Mirrored);
                w.Write(f.Width); w.Write(f.Height); w.Write(f.CenterX); w.Write(f.CenterY);
                foreach (uint pixel in f.Pixels) w.Write(pixel);
            }
            _hashes.Add(body.Key, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
    }
    public string? BodyHash(ushort body) => _hashes.GetValueOrDefault(body);
    public RenderPoseFrameInfo Frame(in PoseKey key)
    {
        if (!_index.TryGetValue(key with { Pose = PoseKind.Live }, out var f)) throw new InvalidDataException("render content: frame not found");
        return new(f.Width, f.Height);
    }
    public bool CanMirror(in PoseKey canonical, byte targetDirection)
    {
        if (!_index.TryGetValue(canonical with { Pose = PoseKind.Live }, out var a) ||
            !_index.TryGetValue(canonical with { Pose = PoseKind.Live, Direction = targetDirection }, out var b)) return false;
        return !a.Mirrored && b.Mirrored && a.Width == b.Width && a.Height == b.Height &&
            a.CenterX == b.CenterX && a.CenterY == b.CenterY && a.Pixels.SequenceEqual(b.Pixels);
    }

    public static PackRenderPoseSource FromPack(string pack, IEnumerable<ushort> selectedBodies) => FromPack(pack, selectedBodies, PackPoseReadBudget.Default);
    internal static PackRenderPoseSource FromPack(string pack, IEnumerable<ushort> selectedBodies, PackPoseReadBudget budget)
    {
        var selected = selectedBodies.Distinct().Order().ToArray();
        if (selected.Length == 0) return new([]);
        string dir = Path.Combine(pack, "anim");
        var (bodies, dirs, frames) = AnimTableFile.Read(Path.Combine(dir, AnimTableFile.FileName));
        var result = new List<PackPoseContentFrame>();
        long count = 0, pixelsTotal = 0;
        foreach (ushort body in selected)
        {
            if (body >= bodies.Length || bodies[body].ActionCount == 0)
                throw new InvalidDataException($"render content: body {body} has no resolved drawn frames; follow alias/corpse selection first");
            for (int action = 0; action < bodies[body].ActionCount; action++)
                for (int direction = 0; direction < 8; direction++)
                    foreach (var frame in AnimTableFile.Frames(bodies, dirs, frames, body, action, AnimConst.MapDirection(direction).Stored + 3, out _))
                    {
                        var e = frame.Sprite;
                        if (e.OrigW > 4096 || e.OrigH > 4096) throw new InvalidDataException("render content: frame dimension cap");
                        budget.Check(++count, pixelsTotal += (long)e.OrigW * e.OrigH);
                    }
        }
        int cachedPage = -1; byte[]? cachedTexels = null; uint[]? cachedPixels = null; PageHeader cachedHeader = default;
        uint[]? framePalette = null; ushort[]? palettes = null;
        var palette = new uint[AnimPaletteFile.Entries];
        foreach (ushort body in selected)
        {
            if (body >= bodies.Length || bodies[body].ActionCount == 0)
                throw new InvalidDataException($"render content: body {body} has no resolved drawn frames; follow alias/corpse selection first");
            for (ushort action = 0; action < bodies[body].ActionCount; action++)
                for (byte direction = 0; direction < 8; direction++)
                {
                    var actionFrames = AnimTableFile.Frames(bodies, dirs, frames, body, action, AnimConst.MapDirection(direction).Stored + 3, out var de);
                    for (ushort ordinal = 0; ordinal < actionFrames.Length; ordinal++)
                    {
                        var f = actionFrames[ordinal]; var e = f.Sprite;
                        if (e.OrigW > 4096 || e.OrigH > 4096 || (long)e.OrigW * e.OrigH > 16_777_216)
                            throw new InvalidDataException("render content: frame dimension cap");
                        var pixels = new uint[e.OrigW * e.OrigH];
                        if (e.Present)
                        {
                            if (e.TrimX + (long)e.W > e.OrigW || e.TrimY + (long)e.H > e.OrigH)
                                throw new InvalidDataException("render content: invalid trim");
                            if (cachedPage != e.Page)
                            {
                                using var chain = AtlasPage.OpenChain(PackConst.PagePath(dir, e.Page), out cachedHeader);
                                cachedTexels = new byte[AtlasPage.MipBytes(cachedHeader.Width, 0, cachedHeader.Format)];
                                chain.ReadExactly(cachedTexels);
                                cachedPixels = null;
                                if (cachedHeader.Format != PixelFormat.Indexed8)
                                {
                                    cachedPixels = new uint[cachedHeader.Width * cachedHeader.Height];
                                    PackPixels.Decode(cachedHeader.Format, cachedTexels, cachedHeader.Width, cachedHeader.Height, default, cachedPixels);
                                    cachedTexels = null;
                                }
                                cachedPage = e.Page;
                            }
                            var ph = cachedHeader;
                            if (e.X + (long)e.W > ph.Width || e.Y + (long)e.H > ph.Height) throw new InvalidDataException("render content: sprite outside atlas");
                            if (ph.Format == PixelFormat.Indexed8)
                            {
                                if (framePalette == null)
                                {
                                    (framePalette, palettes) = AnimPaletteFile.Read(Path.Combine(dir, AnimPaletteFile.FileName));
                                    if (framePalette.Length != frames.Length) throw new InvalidDataException("render content: frame palette count mismatch");
                                }
                                uint id = framePalette[checked((int)de.FirstFrame + ordinal)];
                                if (id == uint.MaxValue) throw new InvalidDataException("render content: present frame has no palette");
                                PackPixels.ExpandPalette(palettes!.AsSpan(checked((int)id * AnimPaletteFile.Entries), AnimPaletteFile.Entries), palette);
                            }
                            for (int y = 0; y < e.H; y++)
                            {
                                var dest = pixels.AsSpan((e.TrimY + y) * e.OrigW + e.TrimX, e.W);
                                int offset = (e.Y + y) * ph.Width + e.X;
                                if (ph.Format == PixelFormat.Indexed8)
                                    PackPixels.Decode(PixelFormat.Indexed8, cachedTexels!.AsSpan(offset, e.W), e.W, 1, palette, dest);
                                else cachedPixels!.AsSpan(offset, e.W).CopyTo(dest);
                            }
                        }
                        result.Add(new(new(body, action, direction, PoseKind.Live, ordinal), e.OrigW, e.OrigH, f.CenterX, f.CenterY,
                            pixels, AnimConst.MapDirection(direction).Mirrored));
                    }
                }
        }
        return new(result);
    }

    private sealed class HashStream(IncrementalHash hash) : Stream
    {
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => hash.AppendData(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => hash.AppendData(buffer);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
