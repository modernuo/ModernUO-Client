using System;
using System.IO;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game.Map;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Map;

public class RenderGroupSourceObjectTests
{
    private sealed class Visual { public ushort DrawnGraphic = 256; }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Source_occurrence_survives_materialization_visual_replacement_and_chunk_recycling(bool enabled)
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-source-object", Guid.NewGuid().ToString("N"));
        try
        {
            var groups = new RenderGroupCatalog(new[] { new RenderGroupTemplate(7, new[] { new RenderGroupMember(256, 0, 0, 0, RenderGroupRole.Component, 19) }) });
            var block = new BlockData(new LandCell[64], new[] { new StaticCell { Graphic = 256 }, new StaticCell { Graphic = 256 } });
            string hash = RenderPlacementSource.Hash(block);
            var key = new PlacementKey(0, 0, 0, 0, 256, 1);
            var set = new RenderPlacementSet(0, groups, new[] { new RenderPlacementRecord(key, 12, 7, 0, hash) });
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderGroupFile.FileName), RenderMetadataFile.Encode(RenderGroupFile.Table(groups)));
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderPlacementFile.FileName(0)), RenderMetadataFile.Encode(RenderPlacementFile.Table(set)));
            var index = RenderGroupIndex.Load(root, 0, enabled, _ => block, out string reason);
            Assert.Null(reason);
            var first = new Visual(); var second = new Visual();
            index.LoadBlock(key.Block, hash);
            index.BindSourceObject(first, key.Block, 0); index.BindSourceObject(second, key.Block, 1);
            Assert.False(index.TryResolveObject(first, out _));
            Assert.Equal(enabled, index.TryResolveObject(second, out var binding));
            if (enabled) { Assert.Equal(12U, binding.Group.Id); Assert.Equal(19U, binding.Facts.Socket); }
            second.DrawnGraphic = 999;
            Assert.Equal(enabled, index.TryResolveObject(second, out _));
            index.UnloadBlock(key.Block);
            Assert.False(index.TryResolveObject(second, out _));
            index.LoadBlock(key.Block, hash);
            Assert.False(index.TryResolveObject(second, out _));
            index.BindSourceObject(first, key.Block, 1);
            Assert.Equal(enabled, index.TryResolveObject(first, out _));
            Assert.False(index.TryResolveObject(second, out _));
            index.ReplaceBlock(key.Block);
            Assert.False(index.TryResolveObject(first, out _));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Source_hash_binding_lookup_and_reached_block_lifecycle_allocate_zero_after_warmup()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-source-warm", Guid.NewGuid().ToString("N"));
        try
        {
            var groups = new RenderGroupCatalog(new[] { new RenderGroupTemplate(7, new[] { new RenderGroupMember(256, 0, 0, 0, RenderGroupRole.Component, 0) }) });
            var block = new BlockData(new LandCell[64], new[] { new StaticCell { Graphic = 256 } });
            var key = new PlacementKey(0, 0, 0, 0, 256, 0);
            var set = new RenderPlacementSet(0, groups, new[] { new RenderPlacementRecord(key, 12, 7, 0, RenderPlacementSource.Hash(block)) });
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderGroupFile.FileName), RenderMetadataFile.Encode(RenderGroupFile.Table(groups)));
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderPlacementFile.FileName(0)), RenderMetadataFile.Encode(RenderPlacementFile.Table(set)));
            var index = RenderGroupIndex.Load(root, 0, true, _ => block, out string reason);
            Assert.Null(reason);
            object instance = new(); Span<byte> hash = stackalloc byte[32];
            for (int i = 0; i < 10000; i++)
            {
                RenderPlacementSource.WriteHash(block.Land, block.Statics, hash);
                index.LoadBlock(key.Block, hash); index.BindSourceObject(instance, key.Block, 0);
                index.TryResolveObject(instance, out _); index.UnloadBlock(key.Block);
            }
            int found = 0;
            long allocated = AllocationAssert.AtMost(0, () =>
            {
                Span<byte> measuredHash = stackalloc byte[32];
                found = 0;
                for (int i = 0; i < 10000; i++)
                {
                    RenderPlacementSource.WriteHash(block.Land, block.Statics, measuredHash);
                    index.LoadBlock(key.Block, measuredHash); index.BindSourceObject(instance, key.Block, 0);
                    if (index.TryResolveObject(instance, out _)) found++;
                    index.UnloadBlock(key.Block);
                }
            });
            Assert.Equal(10000, found); Assert.Equal(0, allocated);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
