using System;
using System.Buffers.Binary;
using System.IO;
using ClassicUO.UnitTests.TestSupport;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public class RenderMetadataFileTests
{
    private static RenderMetadataTable Table() => RenderMetadataFile.ItemsTable(new RenderMetadata([
        new RenderItemRecord(42, new ItemVisualFacts(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY, MountBodyMode.Explicit, 200, 0))
    ]), new string('a', 64));

    [Fact]
    public void Independent_binary_layout_and_zero_presence_round_trip()
    {
        var bytes = RenderMetadataFile.Encode(Table());
        bytes.Length.Should().Be(104);
        BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0)).Should().Be(0x54444D52);
        bytes.AsSpan(96).ToArray().Should().Equal(42, 0, 3, 0, 1, 0, 200, 0);
        var facts = RenderMetadataFile.ReadItems(RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Items, 1, 8));
        facts.ResolveItem(42).HasRiderOffsetY.Should().BeTrue();
        facts.ResolveItem(43).Should().Be(default(ItemVisualFacts));
        RenderMetadata.Empty.ResolveItem(42).Should().Be(default(ItemVisualFacts));
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(4, 0)] [InlineData(4, 2)] [InlineData(6, 1)] [InlineData(8, 1)]
    [InlineData(16, 2)] [InlineData(18, 2)] [InlineData(20, 9)] [InlineData(24, 0)] [InlineData(28, 0)]
    [InlineData(32, 0)] [InlineData(36, 1)] [InlineData(40, 0)] [InlineData(44, 41)] [InlineData(48, 0)]
    [InlineData(52, 1)] [InlineData(56, 2)] [InlineData(60, 1)] [InlineData(98, 4)] [InlineData(100, 3)]
    public void Corrupt_header_or_payload_rejects_the_whole_table(int offset, byte value)
    {
        byte[] bytes = RenderMetadataFile.Encode(Table());
        bytes[offset] = value;
        Action read = () => RenderMetadataFile.ReadItems(RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Items, 1, 8));
        read.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Truncation_trailing_bytes_and_count_overflow_are_refused()
    {
        byte[] good = RenderMetadataFile.Encode(Table());
        for (int i = 0; i < good.Length; i++)
        {
            int length = i;
            Assert.Throws<InvalidDataException>(() => RenderMetadataFile.Decode(good.AsSpan(0, length), RenderMetadataFamily.Items, 1, 8));
        }
        Assert.Throws<InvalidDataException>(() => RenderMetadataFile.Decode([..good, 0], RenderMetadataFamily.Items, 1, 8));
        BinaryPrimitives.WriteUInt32LittleEndian(good.AsSpan(24), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => RenderMetadataFile.Decode(good, RenderMetadataFamily.Items, 1, 8));
    }

    [Fact]
    public void Dependency_admission_is_atomic_and_not_an_atlas_generation()
    {
        var original = Table();
        var table = new RenderMetadataTable(original.Family, 1, 8, original.SourceSetSha256, original.Rows,
            [new RenderMetadataDependency(RenderDependencyKind.BodyContent, 200, new string('b', 64))]);
        RenderMetadataFile.ReadItems(table, (kind, id) => id == 200 ? new string('b', 64) : null).ResolveItem(42).Body.Should().Be(200);
        Assert.Throws<InvalidDataException>(() => RenderMetadataFile.ReadItems(table, (_, _) => new string('c', 64)));
        Assert.Throws<InvalidDataException>(() => RenderMetadataFile.ReadItems(table));
    }

    [Fact]
    public void Missing_and_invalid_files_expose_empty_facts_with_a_single_admission_reason()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".bin");
        try
        {
            RenderMetadataFile.LoadItems(path, out var reason).Should().BeSameAs(RenderMetadata.Empty);
            reason.Should().BeNull();
            File.WriteAllBytes(path, [1, 2, 3]);
            RenderMetadataFile.LoadItems(path, out reason).Should().BeSameAs(RenderMetadata.Empty);
            reason.Should().NotBeNullOrEmpty();
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Resident_lookup_does_not_allocate()
    {
        var facts = RenderMetadataFile.ReadItems(Table());
        int sum = 0;
        for (int i = 0; i < 10000; i++) sum += facts.ResolveItem((ushort)(i & 63)).Body;
        long bytes = AllocationAssert.AtMost(0, () =>
        {
            for (int i = 0; i < 10000; i++) sum += facts.ResolveItem((ushort)(i & 63)).Body;
        });
        bytes.Should().Be(0);
        sum.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Oversized_file_is_refused_before_reading_or_allocating_its_payload()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".bin");
        try
        {
            using (var stream = File.Create(path)) stream.SetLength(RenderMetadataFile.MaxBytes + 1L);
            RenderMetadata result = null;
            string reason = null;
            long allocated = AllocationAssert.AtMost((1_000_000) - 1, () =>
            {
                result = RenderMetadataFile.LoadItems(path, out reason);
            });
            result.Should().BeSameAs(RenderMetadata.Empty);
            reason.Should().Contain("cap");
            allocated.Should().BeLessThan(1_000_000);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_bad_second_row_disables_all_rows_and_dependencies_are_validated_as_a_set()
    {
        var metadata = new RenderMetadata([
            new RenderItemRecord(1, new ItemVisualFacts(ItemVisualFields.MountBody, MountBodyMode.None, 0, 0)),
            new RenderItemRecord(2, new ItemVisualFacts(ItemVisualFields.RiderOffsetY, 0, 0, 0))
        ]);
        byte[] bytes = RenderMetadataFile.Encode(RenderMetadataFile.ItemsTable(metadata, new string('a', 64)));
        bytes[106] = 4; // second row: unknown presence bit
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".bin");
        try
        {
            File.WriteAllBytes(path, bytes);
            RenderMetadataFile.LoadItems(path, out var reason).Should().BeSameAs(RenderMetadata.Empty);
            reason.Should().NotBeNull();
        }
        finally { File.Delete(path); }
        var table = Table();
        Assert.Throws<InvalidDataException>(() => new RenderMetadataTable(table.Family, 1, 8, table.SourceSetSha256, table.Rows,
            [new RenderMetadataDependency((RenderDependencyKind)99, 1, new string('a', 64))]));
        Assert.Throws<InvalidDataException>(() => new RenderMetadataTable(table.Family, 1, 8, table.SourceSetSha256, table.Rows,
            [new RenderMetadataDependency(RenderDependencyKind.BodyContent, 1, new string('a', 64)),
             new RenderMetadataDependency(RenderDependencyKind.BodyContent, 1, new string('a', 64))]));
    }
}
