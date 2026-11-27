using System;
using System.IO;
using ClassicUO.Game.Map;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Map;

public class RenderGroupSessionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Real_pack_admission_requires_declared_facet_before_reading_display_aliased_source(bool declared)
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-group-alias", Guid.NewGuid().ToString("N"));
        try
        {
            var groups = new RenderGroupCatalog(new[] { new RenderGroupTemplate(7, new[] { new RenderGroupMember(256, 0, 0, 0, RenderGroupRole.Component, 0) }) });
            var block = new BlockData(new LandCell[64], new[] { new StaticCell { Graphic = 256 } });
            var key = new PlacementKey(1, 0, 0, 0, 256, 0);
            var set = new RenderPlacementSet(1, groups, new[] { new RenderPlacementRecord(key, 12, 7, 0, RenderPlacementSource.Hash(block)) });
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderGroupFile.FileName), RenderMetadataFile.Encode(RenderGroupFile.Table(groups)));
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderPlacementFile.FileName(1)), RenderMetadataFile.Encode(RenderPlacementFile.Table(set)));
            using var pack = ClassicUO.Assets.PackAssets.OpenForTests(root);
            pack.Manifest.Facets.Add(new FacetInfo { Index = declared ? 1 : 0, Width = 8, Height = 8, BlocksX = 1, BlocksY = 1, RegionBlocks = 64 });
            int reads = 0;
            var index = RenderGroupIndex.LoadValidated(root, 1, true,
                (directory, b) => { reads++; return directory.ValidateBlock(b, block.Land, block.Statics); }, out string reason,
                RenderGroupSession.For(new object(), pack));
            if (declared) Assert.Null(reason); else Assert.NotNull(reason);
            Assert.Equal(declared, index.Admitted);
            Assert.Equal(declared ? 1 : 0, reads);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Directory_consumers_can_distinguish_revoked_members_from_valid_unloaded_neighbours()
    {
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var groups = new RenderGroupCatalog(new[] { new RenderGroupTemplate(7, new[]
        {
            new RenderGroupMember(256, 0, 0, 0, RenderGroupRole.Component, 0),
            new RenderGroupMember(256, 8, 0, 0, RenderGroupRole.Component, 0)
        }) });
        var a = new PlacementKey(0, 0, 0, 0, 256, 0); var b = new PlacementKey(0, 8, 0, 0, 256, 0);
        var set = new RenderPlacementSet(0, groups, new[]
        {
            new RenderPlacementRecord(a, 12, 7, 0, hash), new RenderPlacementRecord(b, 12, 7, 1, hash)
        });
        var index = new RenderGroupIndex(groups, set, true, _ => hash);
        index.LoadBlock(a.Block, hash); index.LoadBlock(b.Block, hash);
        index.ReplaceBlock(a.Block); index.UnloadBlock(b.Block);
        Assert.Equal(2, index.Members(12).Length);
        Assert.False(index.IsBlockActive(a.Block)); Assert.False(index.IsBlockActive(b.Block));
        Assert.False(index.IsBlockValid(a.Block));
        Assert.True(index.IsBlockValid(b.Block));
    }

    [Fact]
    public void Map_recreation_reuses_immutable_tables_and_source_binding_until_pack_identity_changes()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-group-session", Guid.NewGuid().ToString("N"));
        try
        {
            var groups = new RenderGroupCatalog(new[] { new RenderGroupTemplate(7, new[] { new RenderGroupMember(256, 0, 0, 0, RenderGroupRole.Component, 19) }) });
            var block = new BlockData(new LandCell[64], new[] { new StaticCell { Graphic = 256 } });
            string hash = RenderPlacementSource.Hash(block);
            var key = new PlacementKey(0, 0, 0, 0, 256, 0);
            var set = new RenderPlacementSet(0, groups, new[] { new RenderPlacementRecord(key, 12, 7, 0, hash) });
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderGroupFile.FileName), RenderMetadataFile.Encode(RenderGroupFile.Table(groups)));
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderPlacementFile.FileName(0)), RenderMetadataFile.Encode(RenderPlacementFile.Table(set)));
            object world = new(), pack = new(); int reads = 0;
            var store = RenderGroupSession.For(world, pack);
            var first = RenderGroupIndex.LoadValidated(root, 0, true,
                (index, b) => { reads++; return index.ValidateBlock(b, block.Land, block.Statics); }, out string reason, store);
            Assert.Null(reason); Assert.Equal(1, reads);
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderGroupFile.FileName), new byte[] { 0 });
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderPlacementFile.FileName(0)), new byte[] { 0 });
            var revisited = RenderGroupIndex.LoadValidated(root, 0, true,
                (index, b) => { reads++; return index.ValidateBlock(b, block.Land, block.Statics); }, out reason, store);
            Assert.Null(reason); Assert.Equal(1, reads);
            object instance = new();
            revisited.LoadBlock(key.Block, hash); revisited.BindSourceObject(instance, key.Block, 0);
            Assert.True(revisited.TryResolveObject(instance, out var binding)); Assert.Equal(19U, binding.Facts.Socket);
            RenderGroupIndex.LoadValidated(root, 0, true, (_, _) => true, out reason,
                RenderGroupSession.For(world, new object()));
            Assert.NotNull(reason);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Replacing_a_map_preserves_only_edited_block_revocations_until_world_or_pack_session_changes()
    {
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var groups = new RenderGroupCatalog(new[] { new RenderGroupTemplate(7, new[] { new RenderGroupMember(256, 0, 0, 0, RenderGroupRole.Component, 0) }) });
        var a = new PlacementKey(0, 0, 0, 0, 256, 0); var b = new PlacementKey(0, 8, 0, 0, 256, 0);
        var set = new RenderPlacementSet(0, groups, new[]
        {
            new RenderPlacementRecord(a, 12, 7, 0, hash), new RenderPlacementRecord(b, 13, 7, 0, hash)
        });
        object world = new(), pack = new();
        var first = new RenderGroupIndex(groups, set, true, _ => hash, RenderGroupSession.For(world, pack));
        first.LoadBlock(a.Block, hash); first.LoadBlock(b.Block, hash);
        Assert.True(first.TryResolve(a, out _)); first.ReplaceBlock(a.Block);
        var revisited = new RenderGroupIndex(groups, set, true, _ => hash, RenderGroupSession.For(world, pack));
        revisited.LoadBlock(a.Block, hash); revisited.LoadBlock(b.Block, hash);
        Assert.False(revisited.TryResolve(a, out _));
        Assert.True(revisited.TryResolve(b, out _));
        uint before = revisited.BlockVersion(b.Block);
        first.UnloadBlock(b.Block);
        Assert.True(revisited.TryResolve(b, out _)); Assert.Equal(before, revisited.BlockVersion(b.Block));
        var otherWorld = new RenderGroupIndex(groups, set, true, _ => hash, RenderGroupSession.For(new object(), pack));
        otherWorld.LoadBlock(a.Block, hash); Assert.True(otherWorld.TryResolve(a, out _));
        var newPack = new RenderGroupIndex(groups, set, true, _ => hash, RenderGroupSession.For(world, new object()));
        newPack.LoadBlock(a.Block, hash); Assert.True(newPack.TryResolve(a, out _));
    }
}
