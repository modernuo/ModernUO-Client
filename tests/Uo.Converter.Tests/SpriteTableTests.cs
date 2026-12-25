using System.Runtime.InteropServices;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public sealed class SpriteTableTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"uo_sprite_table_{Guid.NewGuid():N}.bin");
    public void Dispose() => File.Delete(_path);

    private static SpriteEntry[] Entries(int n)
    {
        var e = new SpriteEntry[n];
        new Random(5).NextBytes(MemoryMarshal.AsBytes(e.AsSpan()));
        return e;
    }

    private static byte[] Logical(int count, SpriteEntry[] entries) =>
        [.. MemoryMarshal.AsBytes(new ReadOnlySpan<int>(in count)), .. MemoryMarshal.AsBytes(entries.AsSpan())];

    private void WriteChunked(byte[] logical, int chunkBytes, ushort kind = FileKind.ChunkedZstd)
    {
        using var fs = File.Create(_path);
        StructIo.WriteHeader(fs, PackConst.MagicSprites, kind);
        ChunkedFile.Write(fs, logical, PackCodec.Zstd, chunkBytes);
    }

    private void Refused(string message) =>
        FluentActions.Invoking(() => SpriteTable.Read(_path)).Should().Throw<InvalidDataException>().WithMessage(message);

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void A_raw_table_reads_back(int n)
    {
        SpriteTable.Write(_path, Entries(n));
        SpriteTable.Read(_path).AsSpan().SequenceEqual(Entries(n)).Should().BeTrue();
    }

    [Theory]
    [InlineData(1000, 4096)]
    [InlineData(1000, 16384)]
    [InlineData(1000, 1 << 20)]
    [InlineData(5000, 16384)]
    [InlineData(1, 3)] // the count itself is split between frames
    [InlineData(0, 16384)]
    public void A_chunked_table_reads_back(int n, int chunkBytes)
    {
        WriteChunked(Logical(n, Entries(n)), chunkBytes);
        SpriteTable.Read(_path).AsSpan().SequenceEqual(Entries(n)).Should().BeTrue();
    }

    [Theory]
    [InlineData(1, "*Convert the client again*")]
    [InlineData(2, "*Convert the client again*")]
    [InlineData(9, "*unknown file kind 9*")]
    public void Another_kind_is_refused_instead_of_read_as_a_raw_table(ushort kind, string message)
    {
        WriteChunked(Logical(1000, Entries(1000)), 4096, kind);
        Refused(message);
    }

    [Fact]
    public void A_count_that_does_not_match_the_size_is_refused()
    {
        WriteChunked(Logical(999, Entries(1000)), 4096);
        Refused("*999*");
        WriteChunked(Logical(1000, Entries(1000))[..^1], 4096);
        Refused("*size*");
        WriteChunked([1, 0], 4096);
        Refused("*size*");
        foreach (int count in new[] { 1001, -1, int.MaxValue })
        {
            using (var fs = File.Create(_path)) { StructIo.WriteHeader(fs, PackConst.MagicSprites); fs.Write(Logical(count, Entries(1000))); }
            Refused($"*{count}*");
        }
    }

    [Fact]
    public void A_cut_off_chunked_table_is_refused()
    {
        WriteChunked(Logical(1000, Entries(1000)), 4096);
        File.WriteAllBytes(_path, File.ReadAllBytes(_path)[..^10]);
        Refused("*end of the file*");
    }
}
