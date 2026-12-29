using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Uo.Buffers;
using Uo.Pack;

namespace Uo.Render;

/// <summary>A map region kept as its raw file bytes; blocks are decoded in place (zero per-block allocation).</summary>
public sealed class Region
{
    public int Rx, Ry;
    public byte[] Data;     // null = region file absent (all blocks empty); a large-pool rent (ReleaseData returns it)
    public int BlocksW, BlocksH;
    public int Pins;        // in-flight bake jobs reading this region (main thread only)
    public long LastUsed;
    public bool Loaded;
    internal bool Failed;
    internal RegionJob Retry;

    static readonly int HeaderSize = Unsafe.SizeOf<FileHeader>() + Unsafe.SizeOf<RegionHeader>();

    /// <summary>Region (rx, ry) of <paramref name="pack"/>'s facet, composed when the facet is an overlay.</summary>
    public void Parse(PackSet pack, int rx, int ry)
    {
        pack.RegionSource(rx, ry, out var path, out var basePath);
        Parse(path, basePath);
    }

    /// <summary>Reads <paramref name="path"/>; with <paramref name="basePath"/> it is an overlay region (pack revision
    /// 1.7), which must exist, composed with its base region into one self-contained buffer
    /// (<see cref="FacetOverlay.ComposeInto"/>), so the bake reads it as any other region.</summary>
    public void Parse(string path, string basePath)
    {
        if (!File.Exists(path))
        {
            if (basePath != null) throw new InvalidDataException($"{path}: overlay region missing; convert the pack again");
            Data = null; BlocksW = BlocksH = 0; return;
        }
        byte[] bytes = null, baseBytes = null, composed = null;
        try
        {
            int length = ReadLogical(path, ref bytes);
            if (basePath != null)
            {
                int baseLength = ReadLogical(basePath, ref baseBytes);
                length = FacetOverlay.ComposeInto(bytes.AsSpan(0, length), baseBytes.AsSpan(0, baseLength), ref composed, pooled: true);
                BufferPool.ReturnShared(bytes, LargeUse.Region);
                bytes = composed;
                composed = null;
            }
            var logical = bytes.AsSpan(0, length);
            var fh = MemoryMarshal.Read<FileHeader>(logical);
            if (fh.Magic != PackConst.MagicRegion) throw new InvalidDataException($"{path}: bad magic");
            var rh = MemoryMarshal.Read<RegionHeader>(logical[Unsafe.SizeOf<FileHeader>()..]);
            BlocksW = rh.BlocksW;
            BlocksH = rh.BlocksH;
            Data = bytes;
            bytes = null;
        }
        finally
        {
            BufferPool.ReturnShared(bytes, LargeUse.Region);
            BufferPool.ReturnShared(baseBytes, LargeUse.Region);
            BufferPool.ReturnShared(composed, LargeUse.Region);
        }
    }

    // Chunked zstd (one chunk) after the FileHeader. Decompressed here, on the worker, into the logical Kind-0 file so
    // block offsets stay file-relative. The file and the logical bytes are pooled rents (both LOH-sized): the file is
    // returned here, the logical buffer when the region is evicted (ReleaseData).
    static int ReadLogical(string path, ref byte[] bytes)
    {
        using var handle = File.OpenHandle(path);
        int size = (int)RandomAccess.GetLength(handle);
        var file = BufferPool.Rent<byte>(size);
        try
        {
            int read = 0;
            while (read < size)
            {
                int n = RandomAccess.Read(handle, file.AsSpan(read, size - read), read);
                if (n <= 0) throw new EndOfStreamException($"{path}: incomplete region read");
                read += n;
            }
            return RegionFile.DecompressInto(file.AsSpan(0, size), ref bytes, pooled: true);
        }
        finally { BufferPool.Return(file); }
    }

    /// <summary>Returns <see cref="Data"/> to the pool. Main thread, only for a region no bake job pins.</summary>
    public void ReleaseData()
    {
        BufferPool.ReturnShared(Data, LargeUse.Region);
        Data = null;
    }

    /// <summary>Byte offset of the block record, or 0 if empty. bx/by are region-local.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint BlockOffset(int bx, int by)
    {
        if (Data == null || (uint)bx >= (uint)BlocksW || (uint)by >= (uint)BlocksH) return 0;
        return MemoryMarshal.Read<uint>(Data.AsSpan(HeaderSize + (by * BlocksW + bx) * 4));
    }

    public ReadOnlySpan<LandCell> Land(uint offset) => MemoryMarshal.Cast<byte, LandCell>(Data.AsSpan((int)offset, 64 * 4));

    public ReadOnlySpan<StaticCell> Statics(uint offset)
    {
        int count = MemoryMarshal.Read<ushort>(Data.AsSpan((int)offset + 256));
        return MemoryMarshal.Cast<byte, StaticCell>(Data.AsSpan((int)offset + 260, count * 8));
    }
}

public sealed class RegionJob : Job
{
    public bool Ok;
    public string Error;
    internal int Attempts;
    internal long RetryAt;
    public Region Region;
    public string Path;
    /// <summary>The base facet's region for an overlay region (<see cref="PackSet.RegionSource"/>), else null.</summary>
    public string BasePath;
    public override void Run()
    {
        Ok = false;
        Error = null;
        Region.Parse(Path, BasePath);
        Ok = true;
    }
}
