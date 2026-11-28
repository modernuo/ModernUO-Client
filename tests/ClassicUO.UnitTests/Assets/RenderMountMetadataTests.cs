using ClassicUO.UnitTests.TestSupport;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public sealed class RenderMountMetadataTests
{
    internal static RenderMetadata Defaults() => new(MountTable.Entries.ToArray().Select(e =>
        new RenderItemRecord(e.Item, new ItemVisualFacts(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY,
            e.Item is 0x3E9B or 0x3E9C or 0x3E9D ? MountBodyMode.Explicit : MountBodyMode.TileAnimId, e.Body, e.OffsetY))));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Default_And_Absent_Facts_Preserve_All_Graphics_And_Seats(bool enabled)
    {
        foreach (var metadata in new[] { RenderMetadata.Empty, Defaults() })
        {
            var resolver = new RenderFactResolver(metadata, enabled);
            for (int g = 0; g <= ushort.MaxValue; g++)
            {
                ushort graphic = (ushort)g;
                foreach (ushort anim in new ushort[] { 0, 228 })
                    Assert.Equal(MountTable.MountBody(graphic, anim), resolver.MountBody(graphic, anim));
                foreach (var seat in new[] { default(MountSeat), new MountSeat(-27, false), new MountSeat(18, false), new MountSeat(0, true), new MountSeat(-9, true) })
                    Assert.Equal(seat.RiderOffset(graphic), resolver.MountOffsetY(graphic, seat));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sparse_Custom_Facts_Distinguish_Zero_None_And_Absence(bool enabled)
    {
        var metadata = new RenderMetadata(new[]
        {
            new RenderItemRecord(0x3EB4, new(ItemVisualFields.RiderOffsetY, 0, 0, 0)),
            new RenderItemRecord(42, new(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY, MountBodyMode.Explicit, 200, 17)),
            new RenderItemRecord(43, new(ItemVisualFields.MountBody, MountBodyMode.None, 0, 0)),
            new RenderItemRecord(44, new(ItemVisualFields.MountBody, MountBodyMode.TileAnimId, 228, 0))
        });
        var r = new RenderFactResolver(metadata, enabled);
        Assert.Equal(enabled ? 200 : 99, r.MountBody(42, 99));
        Assert.Equal(enabled ? ushort.MaxValue : 99, r.MountBody(43, 99));
        Assert.Equal(enabled ? 228 : 44, r.MountBody(44, 0));
        Assert.Equal(99, r.MountBody(44, 99));
        Assert.Equal(enabled ? 3 : -6, r.MountOffsetY(0x3EB4, new MountSeat(3, false)));
        Assert.Equal(0, r.MountOffsetY(42, new MountSeat(0, true)));
        Assert.Equal(enabled ? 20 : 3, r.MountOffsetY(42, new MountSeat(3, false)));
        Assert.Equal(0x1234, r.MountBody(0x1234, 0));
        Assert.False(r.IsMounted(1, 0x3E96, 200));
        Assert.False(r.IsMounted(0, 42, 200));
        Assert.Equal(enabled, r.ResolveMount(42, 99, new MountSeat(3, false)).BodyFromMetadata);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Warm_Resolution_Allocates_Nothing(bool enabled)
    {
        var r = new RenderFactResolver(Defaults(), enabled);
        var seat = new MountSeat(-27, false);
        for (int i = 0; i < 10000; i++) r.ResolveMount(0x3EB4, 0, seat);
        int sum = 0;
        long bytes = AllocationAssert.AtMost(0, () =>
        {
            sum = 0;
            for (int i = 0; i < 10000; i++) sum += r.ResolveMount(0x3EB4, 0, seat).RiderOffsetY;
        });
        Assert.Equal(-360000, sum);
        Assert.Equal(0, bytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Canonical_AnimId_Is_Required_Only_When_The_Mount_Mode_Uses_It(bool enabled)
    {
        var metadata = new RenderMetadata([
            new RenderItemRecord(42, new(ItemVisualFields.MountBody, MountBodyMode.Explicit, 200, 0)),
            new RenderItemRecord(43, new(ItemVisualFields.MountBody, MountBodyMode.None, 0, 0)),
            new RenderItemRecord(44, new(ItemVisualFields.MountBody, MountBodyMode.TileAnimId, 228, 0)),
            new RenderItemRecord(0x3E9B, new(ItemVisualFields.MountBody, MountBodyMode.TileAnimId, 228, 0))]);
        var r = new RenderFactResolver(metadata, enabled);
        Assert.Equal(!enabled, r.UsesMountAnimId(42));
        Assert.Equal(!enabled, r.UsesMountAnimId(43));
        Assert.True(r.UsesMountAnimId(44));
        Assert.Equal(enabled, r.UsesMountAnimId(0x3E9B));
        Assert.False(r.UsesMountAnimId(0x3E9C));
        Assert.False(r.UsesMountAnimId(0x3E9D));
        Assert.True(r.UsesMountAnimId(0x1234));
    }

    internal sealed class PackFixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "cuo-render-metadata-" + Guid.NewGuid().ToString("N"));
        internal readonly Manifest Manifest = new();
        internal string ItemsPath => Path.Combine(Root, RenderMetadataFile.ItemsFileName);
        internal PackFixture(RenderMetadata metadata, RenderMetadataDependency[] dependencies = null)
        {
            Directory.CreateDirectory(Path.Combine(Root, "render"));
            byte[] bytes = RenderMetadataFile.Encode(RenderMetadataFile.ItemsTable(metadata, new string('a', 64), dependencies ?? []));
            File.WriteAllBytes(ItemsPath, bytes);
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Manifest.Files.Add(new ManifestFile { Path = RenderMetadataFile.ItemsFileName, Size = bytes.Length, Sha256 = hash });
            Manifest.RenderMetadata = [new RenderMetadataDescriptor { Path = RenderMetadataFile.ItemsFileName, Schema = 1,
                Policy = 1, SourceSetSha256 = new string('a', 64), Sha256 = hash, Dependencies = dependencies?.ToList() ?? [] }];
            SaveManifest();
        }
        internal void SaveManifest() => ManifestFileIo.Write(Path.Combine(Root, "manifest.json"), Manifest);
        internal void RehashItems()
        {
            byte[] bytes = File.ReadAllBytes(ItemsPath);
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Manifest.Files[0].Size = bytes.Length;
            Manifest.Files[0].Sha256 = Manifest.RenderMetadata[0].Sha256 = hash;
            SaveManifest();
        }
        public void Dispose() => Directory.Delete(Root, true);
    }
}
