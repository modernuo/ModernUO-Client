using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using ClassicUO.Game.Map;
using ClassicUO.Game.Data;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Map;

public sealed class RenderPlacementPatchTests
{
    [Fact]
    public void Admission_requires_declared_facet_matching_inventory_descriptor_and_complete_family()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-patch-admission-" + Guid.NewGuid().ToString("N"));
        try
        {
            var block = new BlockData(new LandCell[64], [new StaticCell { X = 1, Y = 2, Graphic = 42 }]);
            var key = new PlacementKey(0, 1, 2, 0, 42, 0);
            var facts = new StaticVisualFacts { Fields = StaticVisualFields.LightEnabled };
            var set = new RenderPlacementPatchSet(0, [new(key, RenderContext.World, facts, RenderPlacementSource.Hash(block))]);
            var table = RenderPlacementPatchFile.Table(set); byte[] bytes = RenderMetadataFile.Encode(table);
            string path = RenderPlacementPatchFile.FileName(0), hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Directory.CreateDirectory(Path.Combine(root, "render")); File.WriteAllBytes(Path.Combine(root, path), bytes);
            var descriptor = new RenderMetadataDescriptor { Path = path, Schema = table.Schema, Policy = 1, Sha256 = hash, SourceSetSha256 = table.SourceSetSha256, Dependencies = table.Dependencies.ToArray().ToList() };
            var manifest = new Manifest { Facets = [new() { Index = 0 }], Files = [new() { Path = path, Size = bytes.Length, Sha256 = hash }], RenderMetadata = [descriptor] };
            Assert.Equal(facts, RenderPlacementPatchIndex.Read(root, manifest, 0).Find(key));
            manifest.RenderMetadata.Add(null); manifest.Files.Add(null); manifest.Facets.Add(null);
            Assert.Equal(facts, RenderPlacementPatchIndex.Read(root, manifest, 0).Find(key));
            manifest.RenderMetadata.Remove(null); manifest.Files.Remove(null); manifest.Facets.Remove(null);
            Assert.Throws<InvalidDataException>(() => RenderPlacementPatchIndex.Read(root, manifest, 1));
            descriptor.SourceSetSha256 = new string('0', 64);
            Assert.Throws<InvalidDataException>(() => RenderPlacementPatchIndex.Read(root, manifest, 0));
            descriptor.SourceSetSha256 = table.SourceSetSha256;
            descriptor.Dependencies.Clear();
            Assert.Throws<InvalidDataException>(() => RenderPlacementPatchIndex.Read(root, manifest, 0));
            descriptor.Dependencies = table.Dependencies.ToArray().ToList();
            manifest.RenderMetadata.Add(descriptor);
            Assert.Throws<InvalidDataException>(() => RenderPlacementPatchIndex.Read(root, manifest, 0));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Block_replacement_revokes_only_its_patches_and_persists_across_views(bool enabled)
    {
        var block = new BlockData(new LandCell[64], [new StaticCell { X = 1, Y = 2, Graphic = 42 }]);
        string hash = RenderPlacementSource.Hash(block);
        var a = new PlacementKey(0, 1, 2, 0, 42, 0);
        var b = new PlacementKey(0, 9, 2, 0, 42, 0);
        var patch = new StaticVisualFacts { Fields = StaticVisualFields.LightShape, LightShape = 7 };
        var set = new RenderPlacementPatchSet(0, [new(a, RenderContext.World, patch, hash), new(b, RenderContext.World, patch, hash)]);
        var session = new RenderGroupSession();
        var index = new RenderPlacementPatchIndex(RenderMetadata.Empty, set, enabled, _ => block, session);
        var identity = new object();
        index.BindSourceObject(identity, a.Block, 0);
        Assert.Equal(enabled, index.TryGetKey(identity, out var key));
        if (enabled) Assert.Equal(a, key);
        var resolver = new RenderFactResolver(index.Metadata, enabled);
        Assert.Equal(enabled ? 7 : 0, resolver.ResolveStatic(42, 42, a).Facts.LightShape);
        index.ReplaceBlock(a.Block);
        Assert.Equal(0, index.Metadata.ResolveStatic(42, 42, a).LightShape);
        Assert.Equal(enabled ? 7 : 0, index.Metadata.ResolveStatic(42, 42, b).LightShape);
        var next = new RenderPlacementPatchIndex(RenderMetadata.Empty, set, enabled, _ => block, session);
        Assert.Equal(0, next.Metadata.ResolveStatic(42, 42, a).LightShape);
        Assert.Equal(enabled ? 7 : 0, next.Metadata.ResolveStatic(42, 42, b).LightShape);
        int sum = 0;
        AllocationAssert.Zero(() => { for (int i = 0; i < 1000; i++) sum += next.Metadata.ResolveStatic(42, 42, b).LightShape; }, setup: () => sum = 0);
        Assert.Equal(enabled ? 7000 : 0, sum);
        index.ReplaceBlock(b.Block);
        Assert.Equal(0, next.Metadata.ResolveStatic(42, 42, b).LightShape);
    }

    [Fact]
    public void Initial_mismatch_refuses_whole_facet_and_disabled_path_never_reads_source()
    {
        var block = new BlockData(new LandCell[64], [new StaticCell { X = 1, Y = 2, Graphic = 42 }]);
        var key = new PlacementKey(0, 1, 2, 0, 42, 0);
        var set = new RenderPlacementPatchSet(0, [new(key, RenderContext.World, new() { Fields = StaticVisualFields.LightShape, LightShape = 7 }, new string('0', 64))]);
        var refused = new RenderPlacementPatchIndex(RenderMetadata.Empty, set, true, _ => block, new());
        Assert.False(refused.Admitted);
        Assert.NotNull(refused.Reason);
        Assert.Equal(0, refused.Metadata.ResolveStatic(42, 42, key).LightShape);
        var disabled = new RenderPlacementPatchIndex(RenderMetadata.Empty, set, false, _ => throw new Exception("disabled source read"), new());
        Assert.Equal(0, disabled.Metadata.ResolveStatic(42, 42, key).LightShape);
        var session = new RenderGroupSession();
        var valid = new RenderPlacementPatchSet(0, [new(key, RenderContext.World, new() { Fields = StaticVisualFields.LightShape, LightShape = 7 }, RenderPlacementSource.Hash(block))]);
        var empty = new BlockData(new LandCell[64], []);
        var first = new RenderPlacementPatchIndex(RenderMetadata.Empty, valid, true, _ => empty, session);
        Assert.False(first.Admitted);
        var next = new RenderPlacementPatchIndex(RenderMetadata.Empty, valid, true, _ => block, session);
        Assert.False(next.Admitted);
    }

    [Fact]
    public void Unload_rebind_and_source_edit_preserve_occurrence_and_revoke_only_changed_block()
    {
        var block = new BlockData(new LandCell[64], [new StaticCell { X = 1, Y = 2, Graphic = 42 }, new StaticCell { X = 1, Y = 2, Graphic = 42 }]);
        var a = new PlacementKey(0, 1, 2, 0, 42, 0);
        var b = new PlacementKey(0, 1, 2, 0, 42, 1);
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.LightShape, LightShape = 7 };
        var set = new RenderPlacementPatchSet(0, [new(a, RenderContext.World, facts, RenderPlacementSource.Hash(block)), new(b, RenderContext.World, facts, RenderPlacementSource.Hash(block))]);
        var index = new RenderPlacementPatchIndex(RenderMetadata.Empty, set, true, _ => block, new());
        var first = new object(); var second = new object(); var duplicate = new object();
        index.BindSourceObject(first, a.Block, 0); index.BindSourceObject(duplicate, a.Block, 0);
        Assert.False(index.TryGetKey(duplicate, out _));
        index.BindSourceObject(second, b.Block, 1);
        Assert.True(index.TryGetKey(second, out var key)); Assert.Equal(b, key);
        index.UnloadBlock(a.Block);
        Assert.False(index.TryGetKey(first, out _));
        Assert.Equal(facts, index.Find(b));
        AllocationAssert.Zero(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                index.LoadBlock(a.Block, block.Land, block.Statics);
                index.BindSourceObject(first, a.Block, 0);
                index.TryGetKey(first, out _);
                index.UnloadBlock(a.Block);
            }
        });
        index.LoadBlock(a.Block, block.Land, block.Statics);
        index.BindSourceObject(second, b.Block, 1);
        Assert.True(index.TryGetKey(second, out key)); Assert.Equal(b, key);
        block.Statics[0].Hue = 7;
        index.LoadBlock(a.Block, block.Land, block.Statics);
        Assert.Equal(default, index.Find(b));
        block.Statics[0].Hue = 0;
        index.LoadBlock(a.Block, block.Land, block.Statics);
        Assert.Equal(default, index.Find(b));
    }

#if CUO_DEVTOOLS
    [Fact]
    public void Checker_detects_omitted_and_wrong_payloads_and_accepts_valid_and_revoked_results()
    {
        var block = new BlockData(new LandCell[64], [new StaticCell { X = 1, Y = 2, Graphic = 42 }]);
        var key = new PlacementKey(0, 1, 2, 0, 42, 0);
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.LightShape, LightShape = 7 };
        var set = new RenderPlacementPatchSet(0, [new(key, RenderContext.World, facts, RenderPlacementSource.Hash(block))]);
        var index = new RenderPlacementPatchIndex(RenderMetadata.Empty, set, true, _ => block, new());
        Assert.True(ClassicUO.RenderDiagnostics.RenderPlacementPatchCheck.Matches(index, key, RenderContext.World, facts));
        Assert.False(ClassicUO.RenderDiagnostics.RenderPlacementPatchCheck.Matches(index, key, RenderContext.World, default));
        Assert.False(ClassicUO.RenderDiagnostics.RenderPlacementPatchCheck.Matches(index, key, RenderContext.World, facts with { LightShape = 8 }));
        index.ReplaceBlock(key.Block);
        Assert.True(ClassicUO.RenderDiagnostics.RenderPlacementPatchCheck.Matches(index, key, RenderContext.World, default));
    }
#endif
}
