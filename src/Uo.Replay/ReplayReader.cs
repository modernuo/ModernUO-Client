using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Uo.Buffers;

namespace Uo.Replay;

/// <summary>Open validates the entire finalized container before exposing any events, then rewinds.
/// The caller must keep the seekable source immutable and exclusively positioned until disposal.
/// Payload views expire at the next ReadNext/ValidateComplete/Dispose. Leaves the source open.</summary>
public sealed class ReplayReader : IDisposable
{
    private readonly Stream _stream;
    private readonly ReplayLimits _limits;
    private readonly long _dataStart;
    private byte[]? _block, _compressed;
    private int _offset, _length;
    private bool _eof;
    private readonly ReplayHeader _header;
    /// <summary>Returns an isolated metadata snapshot; keep one per consumer outside capture boundaries.</summary>
    public ReplayHeader Header => _header.CopyPinned();
    public ReplayIndex Index { get; private set; } = new();
    public string AggregateSha256 { get; private set; } = "";

    private ReplayReader(Stream stream, ReplayLimits limits)
    {
        _stream = stream; _limits = limits;
        Span<byte> prefix = stackalloc byte[16]; ReplayFormat.Read(stream, prefix);
        ReplayFormat.Require(prefix[..8].SequenceEqual(ReplayFormat.Magic) && ReplayFormat.U16(prefix, 8) == 1 && ReplayFormat.U16(prefix, 10) == 0, "magic/container version");
        uint size = ReplayFormat.U32(prefix, 12);
        ReplayFormat.Require(size > 0 && size <= limits.MaxHeaderBytes && size <= stream.Length - stream.Position && size + 16L <= limits.MaxUncompressedBytes, "header limit/length");
        byte[] json = new byte[(int)size]; ReplayFormat.Read(stream, json);
        try
        {
            _header = JsonSerializer.Deserialize(json, ReplayJsonContext.Default.ReplayHeader) ?? throw new InvalidDataException("INVALID_INPUT: null header");
            _header.Validate();
            ReplayFormat.Require(json.AsSpan().SequenceEqual(ReplayCanonicalJson.Encode(_header)), "noncanonical/duplicate header fields");
        }
        catch (JsonException ex) { throw new InvalidDataException("INVALID_INPUT: header JSON/schema", ex); }
        _dataStart = stream.Position;
        try
        {
            _block = BufferPool.Rent<byte>(limits.MaxBlockBytes); _compressed = BufferPool.Rent<byte>(limits.MaxCompressedBytes);
            Scan(json); stream.Position = _dataStart;
        }
        catch { Dispose(); throw; }
    }
    public static ReplayReader Open(Stream stream, ReplayLimits limits)
    {
        ArgumentNullException.ThrowIfNull(stream); ArgumentNullException.ThrowIfNull(limits); limits.Validate();
        if (!stream.CanRead || !stream.CanSeek || stream.Position != 0) throw new ArgumentException("Readable seekable stream positioned at zero required", nameof(stream));
        return new(stream, limits);
    }
    private void Scan(ReadOnlySpan<byte> headerBytes)
    {
        using var validation = new ReplayValidation(_header, _limits);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); hash.AppendData(headerBytes);
        long total = 0; uint blocks = 0;
        Span<byte> tag = stackalloc byte[4];
        while (true)
        {
            long blockOffset = _stream.Position; ReplayFormat.Read(_stream, tag);
            if (ReplayFormat.U32(tag) == ReplayFormat.IndexTag) break;
            ReplayFormat.Require(ReplayFormat.U32(tag) == ReplayFormat.BlockTag && blocks < _limits.MaxBlocks, "block tag/count");
            uint count = LoadBlock(total + _dataStart); total += _length; blocks++;
            hash.AppendData(_block.AsSpan(0, _length));
            int offset = 0; uint actualCount = 0;
            while (offset < _length)
            {
                var e = ReplayEvent.Decode(_block.AsSpan(offset, _length - offset));
                validation.Accept(e, blockOffset, (uint)offset);
                offset = checked(offset + 40 + e.Payload.Length); actualCount++;
            }
            ReplayFormat.Require(offset == _length && count == actualCount, "block event count");
        }
        validation.Complete();
        Span<byte> number = stackalloc byte[4]; ReplayFormat.Read(_stream, number); uint indexCount = ReplayFormat.U32(number);
        ReplayFormat.Require(indexCount <= _limits.MaxIndexEntries && indexCount == validation.Index.Entries.Count &&
            (long)indexCount * 48 + 72 == _stream.Length - _stream.Position &&
            80L + indexCount * 48L <= _limits.MaxUncompressedBytes - total - _dataStart, "index count/file length/corpus limit");
        Span<byte> expected = stackalloc byte[48]; Span<byte> actual = stackalloc byte[48];
        foreach (var entry in validation.Index.Entries)
        {
            ReplayIndex.Encode(entry, expected); ReplayFormat.Read(_stream, actual);
            ReplayFormat.Require(expected.SequenceEqual(actual), "index differs from event stream");
        }
        Span<byte> footer = stackalloc byte[72]; ReplayFormat.Read(_stream, footer);
        Span<byte> digest = stackalloc byte[32]; hash.GetHashAndReset(digest);
        ReplayFormat.Require(ReplayFormat.U32(footer) == ReplayFormat.FooterTag && ReplayFormat.U32(footer, 4) == 1 &&
            ReplayFormat.U64(footer, 8) == validation.Events && ReplayFormat.U64(footer, 16) == validation.Frames &&
            ReplayFormat.U32(footer, 24) == blocks && ReplayFormat.U32(footer, 28) == indexCount && ReplayFormat.U64(footer, 32) == (ulong)total &&
            digest.SequenceEqual(footer[40..]) && _stream.Position == _stream.Length, "footer/digest/counts/finalized flag");
        Index = validation.Index; AggregateSha256 = Convert.ToHexStringLower(digest);
        _offset = _length = 0;
    }
    // Tag has already been consumed. Every allocation and decompression is bounded by validated lengths.
    private uint LoadBlock(long total)
    {
        Span<byte> rest = stackalloc byte[44]; ReplayFormat.Read(_stream, rest);
        uint compressed = ReplayFormat.U32(rest), raw = ReplayFormat.U32(rest, 4), count = ReplayFormat.U32(rest, 8);
        ReplayFormat.Require(compressed > 0 && compressed <= _limits.MaxCompressedBytes && raw >= 40 && raw <= _limits.MaxBlockBytes &&
            raw <= _limits.MaxUncompressedBytes - total && count > 0 && count <= raw / 40 && compressed <= _stream.Length - _stream.Position,
            "block lengths/count/corpus limit");
        ReplayFormat.Read(_stream, _compressed.AsSpan(0, (int)compressed));
        ReplayDeflate.Validate(_compressed.AsSpan(0, (int)compressed), raw);
        using var input = new MemoryStream(_compressed!, 0, (int)compressed, false, true);
        using (var deflate = new DeflateStream(input, CompressionMode.Decompress, true))
        {
            ReplayFormat.Read(deflate, _block.AsSpan(0, (int)raw));
            ReplayFormat.Require(deflate.ReadByte() == -1, "block inflation exceeds declared size");
        }
        ReplayFormat.Require(input.Position == compressed && ReplayFormat.HashEquals(_block.AsSpan(0, (int)raw), rest[12..]), "block checksum/compression length");
        _length = (int)raw; _offset = 0; return count;
    }
    public bool ReadNext(out ReplayEvent e)
    {
        ObjectDisposedException.ThrowIf(_block == null, this); e = default;
        if (_eof) return false;
        if (_offset == _length)
        {
            Span<byte> tag = stackalloc byte[4]; ReplayFormat.Read(_stream, tag);
            if (ReplayFormat.U32(tag) == ReplayFormat.IndexTag) { _eof = true; return false; }
            ReplayFormat.Require(ReplayFormat.U32(tag) == ReplayFormat.BlockTag, "block tag"); LoadBlock(0);
        }
        e = ReplayEvent.Decode(_block.AsSpan(_offset, _length - _offset)); _offset += 40 + e.Payload.Length; return true;
    }
    /// <summary>Drains remaining events. Open already validated completion, including the footer and final index.</summary>
    public void ValidateComplete() { while (ReadNext(out _)) { } }
    public void Dispose()
    {
        if (_block != null) { BufferPool.Return(_block); _block = null; }
        if (_compressed != null) { BufferPool.Return(_compressed); _compressed = null; }
    }
}
