using System;
using System.Linq;
using System.IO;
using ClassicUO.Game.Map;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Map;

public class RenderGroupBehaviorTests
{
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static RenderGroupCatalog Catalog() => new(new[] { new RenderGroupTemplate(7, new[]
    {
        new RenderGroupMember(256, 0, 0, 0, RenderGroupRole.Component, 0),
        new RenderGroupMember(256, 8, 0, 0, RenderGroupRole.Roof, 19)
    }) });

    private static RenderPlacementSet Set(RenderGroupCatalog groups) => new(0, groups, new[]
    {
        new RenderPlacementRecord(new PlacementKey(0, 0, 0, 0, 256, 0), 12, 7, 0, Hash),
        new RenderPlacementRecord(new PlacementKey(0, 8, 0, 0, 256, 0), 12, 7, 1, Hash),
        new RenderPlacementRecord(new PlacementKey(0, 1, 0, 0, 256, 0), 13, 7, 0, Hash)
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cross_chunk_directory_survives_unload_and_unrelated_neighbours_stay_separate(bool enabled)
    {
        var groups = Catalog(); var set = Set(groups);
        var index = new RenderGroupIndex(groups, set, enabled, _ => Hash);
        var a = set.Records[0].Key; var neighbour = set.Records[1].Key; var b = set.Records[2].Key;
        index.LoadBlock(a.Block, Hash); index.LoadBlock(b.Block, Hash);
        Assert.Equal(enabled, index.TryResolve(a, out var first));
        Assert.Equal(enabled, index.TryResolve(neighbour, out var adjacent));
        Assert.Equal(enabled, index.TryResolve(b, out var far));
        if (enabled)
        {
            Assert.Equal(first.Group, far.Group);
            Assert.NotEqual(first.Group, adjacent.Group);
            Assert.Equal(19U, far.Facts.Socket);
        }
        index.UnloadBlock(b.Block);
        Assert.Equal(enabled ? 2 : 0, index.Members(12).Length);
        Assert.False(index.TryResolve(b, out _));
        Assert.Equal(enabled, index.TryResolve(a, out _));
        index.LoadBlock(b.Block, Hash);
        Assert.Equal(enabled, index.TryResolve(b, out _));
        Assert.False(index.TryResolve(default, out _));
        Assert.False(index.TryResolve(new PlacementKey(0, 2, 0, 0, 256, 0), out _));
    }

    [Fact]
    public void Initial_mismatch_disables_entire_facet_and_runtime_replacement_only_its_block()
    {
        var groups = Catalog(); var set = Set(groups);
        var bad = new RenderGroupIndex(groups, set, true, k => k.X == 1 ? null : Hash);
        Assert.False(bad.Admitted);
        Assert.Equal(0, bad.Members(12).Length);
        bad.LoadBlock(set.Records[0].Key.Block, Hash);
        Assert.False(bad.TryResolve(set.Records[0].Key, out _));
        var index = new RenderGroupIndex(groups, set, true, _ => Hash);
        var a = set.Records[0].Key; var b = set.Records[2].Key;
        index.LoadBlock(a.Block, Hash); index.LoadBlock(b.Block, Hash);
        uint before = index.BlockVersion(b.Block);
        index.ReplaceBlock(a.Block);
        Assert.False(index.TryResolve(a, out _));
        Assert.True(index.TryResolve(b, out _));
        Assert.Equal(before, index.BlockVersion(b.Block));
        index.UnloadBlock(a.Block); index.LoadBlock(a.Block, Hash);
        Assert.False(index.TryResolve(a, out _));
    }

    [Fact]
    public void Existing_multis_require_explicit_template_and_keep_instance_component_identity()
    {
        var groups = Catalog(); var index = new RenderGroupIndex(groups, Set(groups), true, _ => Hash);
        var m = groups.Find(7).Members[1];
        Assert.True(index.TryResolveMulti(100, 7, 1, m, out var a));
        Assert.True(index.TryResolveMulti(101, 7, 1, m, out var b));
        Assert.NotEqual(a.Group, b.Group);
        Assert.False(index.TryResolveMulti(100, 7, 1, m with { X = 9 }, out _));
        Assert.True(index.TryResolveMulti(100, 7, 1, m with { Role = RenderGroupRole.Component, Socket = 0 }, out var canonicalOnly));
        Assert.Equal(m, canonicalOnly.Facts);
        Assert.True(index.TryResolveMulti(100, 7, 1, new MultiComponent { Graphic = m.Graphic, X = m.X, Y = m.Y, Z = m.Z }, out var component));
        Assert.Equal(m, component.Facts);
        Assert.False(index.TryResolveMulti(100, 0, 1, m, out _));
        Assert.False(new RenderGroupIndex(groups, Set(groups), false, _ => Hash).TryResolveMulti(100, 7, 1, m, out _));
    }

    [Fact]
    public void Reached_member_lookup_and_unload_reload_have_zero_warm_allocation()
    {
        var groups = Catalog(); var set = Set(groups);
        var index = new RenderGroupIndex(groups, set, true, _ => Hash);
        var a = set.Records[0].Key;
        for (int i = 0; i < 10000; i++) { index.LoadBlock(a.Block, Hash); index.TryResolve(a, out _); index.UnloadBlock(a.Block); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) { index.LoadBlock(a.Block, Hash); index.TryResolve(a, out _); index.UnloadBlock(a.Block); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Settings_default_off_and_roundtrip_both_states()
    {
        var settings = new ClassicUO.Configuration.Settings();
        Assert.False(settings.RenderGroupMetadata);
        foreach (bool enabled in new[] { false, true })
        {
            string json = "{\"render_group_metadata\":" + (enabled ? "true" : "false") + "}";
            Assert.Equal(enabled, System.Text.Json.JsonSerializer.Deserialize<ClassicUO.Configuration.Settings>(json).RenderGroupMetadata);
        }
    }

    [Fact]
    public void Runtime_admission_rejects_missing_occurrence_even_with_valid_block_hash()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-group-admission", Guid.NewGuid().ToString("N"));
        try
        {
            var groups = Catalog();
            var block = new BlockData(new LandCell[64], new[] { new StaticCell { Graphic = 256 } });
            var key = new PlacementKey(0, 0, 0, 0, 256, 1);
            var set = new RenderPlacementSet(0, groups, new[] { new RenderPlacementRecord(key, 12, 7, 0, RenderPlacementSource.Hash(block)) });
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderGroupFile.FileName), RenderMetadataFile.Encode(RenderGroupFile.Table(groups)));
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderPlacementFile.FileName(0)), RenderMetadataFile.Encode(RenderPlacementFile.Table(set)));
            var index = RenderGroupIndex.Load(root, 0, true, _ => block, out string reason);
            Assert.NotNull(reason);
            Assert.Equal(0, index.Members(12).Length);
            index.LoadBlock(key.Block, RenderPlacementSource.Hash(block));
            Assert.False(index.TryResolve(key, out _));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Source_object_adapter_is_available_to_release_consumers()
    {
        Assert.NotNull(typeof(RenderGroupIndex).GetMethod("BindSourceObject"));
        Assert.NotNull(typeof(RenderGroupIndex).GetMethod("TryResolveObject"));
    }

    [Fact]
    public void Disabled_loading_ignores_malformed_tables_and_never_reads_source()
    {
        string root = Path.Combine(Path.GetTempPath(), "cuo-group-disabled", Guid.NewGuid().ToString("N"));
        try
        {
            ReplacingFile.WriteAllBytes(Path.Combine(root, RenderGroupFile.FileName), new byte[] { 1 });
            var index = RenderGroupIndex.Load(root, 0, false, _ => throw new InvalidOperationException("unexpected source read"), out string reason);
            Assert.Null(reason);
            Assert.False(index.TryResolve(new PlacementKey(0, 0, 0, 0, 256, 0), out _));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

#if CUO_DEVTOOLS
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Checker_detects_omission_wrong_group_and_wrong_socket_against_directory(bool enabled)
    {
        var groups = Catalog(); var set = Set(groups);
        var index = new RenderGroupIndex(groups, set, enabled, _ => Hash);
        var key = set.Records[0].Key; index.LoadBlock(key.Block, Hash);
        Assert.Equal(enabled, index.TryResolve(key, out _));
        var row = set.Records[0];
        var binding = new RenderGroupBinding(new(false, 0, row.Group), row.Template, row.Member, groups.Find(row.Template).Members[row.Member]);
        Assert.True(index.TryResolveCandidate(key, out var candidate));
        Assert.Equal(binding, candidate);
        Assert.True(ClassicUO.RenderDiagnostics.RenderGroupIndexCheck.Matches(index, key, true, binding));
        Assert.False(ClassicUO.RenderDiagnostics.RenderGroupIndexCheck.Matches(index, key, false, default));
        Assert.False(ClassicUO.RenderDiagnostics.RenderGroupIndexCheck.Matches(index, key, true, binding with { Group = new(false, 0, 999) }));
        Assert.False(ClassicUO.RenderDiagnostics.RenderGroupIndexCheck.Matches(index, key, true, binding with { Facts = binding.Facts with { Socket = 888 } }));
    }
#endif
}
