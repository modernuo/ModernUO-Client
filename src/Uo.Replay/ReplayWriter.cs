using System.IO.Compression;
using System.Security.Cryptography;
using Uo.Buffers;

namespace Uo.Replay;

/// <summary>Single-threaded serialization outside hot capture boundaries. Leaves the stream open.
/// Disposing without Complete deliberately leaves an invalid recording. Any append failure poisons the writer.</summary>
public sealed class ReplayWriter : IDisposable
{
    private readonly Stream _stream;
    private readonly ReplayLimits _limits;
    private readonly ReplayValidation _validation;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private byte[]? _block;
    private byte[]? _compressed;
    private int _used, _blockEvents;
    private uint _blocks;
    private long _total;
    private readonly int _headerBytes;
    private bool _complete, _faulted;

    public ReplayWriter(Stream stream, ReplayHeader header, ReplayLimits limits)
    {
        ArgumentNullException.ThrowIfNull(stream); ArgumentNullException.ThrowIfNull(header); ArgumentNullException.ThrowIfNull(limits);
        limits.Validate(); header.Validate();
        if (!stream.CanWrite || !stream.CanSeek || stream.Position != 0 || stream.Length != 0)
            throw new ArgumentException("An empty writable seekable stream is required", nameof(stream));
        byte[] json = ReplayCanonicalJson.Encode(header);
        ReplayFormat.Require(json.Length <= limits.MaxHeaderBytes, "header limit");
        // Own a frozen metadata copy, so mutating the caller's inventory arrays cannot change validation.
        var frozen = header.CopyPinned();
        ReplayFormat.Require(json.Length + 16L <= limits.MaxUncompressedBytes, "header corpus limit");
        _headerBytes = json.Length + 16;
        _stream = stream; _limits = limits; _validation = new(frozen, limits);
        try
        {
            _block = BufferPool.Rent<byte>(limits.MaxBlockBytes);
            _compressed = BufferPool.Rent<byte>(limits.MaxCompressedBytes);
            Span<byte> prefix = stackalloc byte[16]; ReplayFormat.Magic.CopyTo(prefix);
            ReplayFormat.Put(prefix, 8, ReplayFormat.Major); ReplayFormat.Put(prefix, 10, ReplayFormat.Minor);
            ReplayFormat.Put(prefix, 12, (uint)json.Length); stream.Write(prefix); stream.Write(json);
            _hash.AppendData(json);
        }
        catch { Dispose(); throw; }
    }
    public void Append(in ReplayEvent e)
    {
        Ready();
        try
        {
            int size = checked(40 + e.Payload.Length);
            ReplayFormat.Require(size <= _limits.MaxEventBytes && size <= _limits.MaxBlockBytes && size <= _limits.MaxUncompressedBytes - _total - _headerBytes, "event/corpus limit");
            if (_used + size > _limits.MaxBlockBytes) FlushBlock();
            _validation.Accept(e, _stream.Position, (uint)_used);
            e.Encode(_block.AsSpan(_used, size));
            _hash.AppendData(_block.AsSpan(_used, size)); _used += size; _total += size; _blockEvents++;
        }
        catch { _faulted = true; throw; }
    }
    private void FlushBlock()
    {
        if (_used == 0) return;
        ReplayFormat.Require(_blocks < _limits.MaxBlocks, "block count limit");
        using var output = new MemoryStream(_compressed!, 0, _limits.MaxCompressedBytes, true, true);
        using (var deflate = new DeflateStream(output, CompressionLevel.SmallestSize, true)) deflate.Write(_block.AsSpan(0, _used));
        int compressedLength = checked((int)output.Position);
        Span<byte> blockHeader = stackalloc byte[48];
        ReplayFormat.Put(blockHeader, 0, ReplayFormat.BlockTag); ReplayFormat.Put(blockHeader, 4, (uint)compressedLength);
        ReplayFormat.Put(blockHeader, 8, (uint)_used); ReplayFormat.Put(blockHeader, 12, (uint)_blockEvents);
        SHA256.HashData(_block.AsSpan(0, _used), blockHeader[16..]);
        _stream.Write(blockHeader); _stream.Write(_compressed.AsSpan(0, compressedLength));
        _blocks++; _used = _blockEvents = 0;
    }
    public void Complete()
    {
        Ready();
        try
        {
            _validation.Complete(); FlushBlock();
            ReplayFormat.Require(80L + _validation.Index.Entries.Count * 48L <= _limits.MaxUncompressedBytes - _total - _headerBytes,
                "index/footer corpus limit");
            Span<byte> indexHeader = stackalloc byte[8];
            ReplayFormat.Put(indexHeader, 0, ReplayFormat.IndexTag); ReplayFormat.Put(indexHeader, 4, (uint)_validation.Index.Entries.Count);
            _stream.Write(indexHeader);
            Span<byte> entry = stackalloc byte[48];
            foreach (var item in _validation.Index.Entries) { ReplayIndex.Encode(item, entry); _stream.Write(entry); }
            Span<byte> footer = stackalloc byte[72]; footer.Clear();
            ReplayFormat.Put(footer, 0, ReplayFormat.FooterTag); ReplayFormat.Put(footer, 4, 1u);
            ReplayFormat.Put(footer, 8, _validation.Events); ReplayFormat.Put(footer, 16, _validation.Frames);
            ReplayFormat.Put(footer, 24, _blocks); ReplayFormat.Put(footer, 28, (uint)_validation.Index.Entries.Count);
            ReplayFormat.Put(footer, 32, (ulong)_total); _hash.GetHashAndReset(footer[40..]);
            _stream.Write(footer); _stream.Flush(); _complete = true;
        }
        catch { _faulted = true; throw; }
    }
    private void Ready()
    {
        ObjectDisposedException.ThrowIf(_block == null, this);
        if (_complete || _faulted) throw new InvalidOperationException("Replay writer is finalized or faulted");
    }
    public void Dispose()
    {
        if (_block != null) { BufferPool.Return(_block); _block = null; }
        if (_compressed != null) { BufferPool.Return(_compressed); _compressed = null; }
        _validation?.Dispose(); _hash.Dispose();
    }
}
