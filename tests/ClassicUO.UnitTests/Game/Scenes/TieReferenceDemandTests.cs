using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Uo.Render;
using Xunit;
using MapT = ClassicUO.Game.Map.Map;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public sealed class TieReferenceDemandTests
{
    // GPU draw-table chunks can extend beyond the CPU walk: a read-only lookup used to
    // reject every subsequent explicit frame without ever asking the loader for its source.
    [Fact]
    public void MissingBakedReferenceQueuesItsSourceAndResolvesAfterPublicationWithoutAllocations()
    {
        var world = new World();
        var map = new MapT(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map))!.SetValue(world, map);
        var scene = new GameScene(world);
        var data = new BakedTieData(2527, 8, 16, 0, 0);
        Assert.False(scene.TryBakedTieKey(in data, 0, out _));
        Assert.Equal(1, map.QueuedChunks);
        Assert.True(map.IsQueuedForTest(1, 2));
        Assert.Equal(1, map.DrawPending);
        Assert.Null(map.GetChunk(8, 16, false)); // no synchronous population during draw submission
        for (int i = 0; i < 8; i++) Assert.False(scene.TryBakedTieKey(in data, 0, out _));
        Assert.Equal(1, map.QueuedChunks);

        var chunk = map.LoadEmptyChunkForTest(1, 2);
        var land = (Land)RuntimeHelpers.GetUninitializedObject(typeof(Land));
        land.X = 8; land.Y = 16;
        chunk.AddGameObject(land, 0, 0);
        chunk.Mesh.IsDirty = false; // loader's completed mesh publication, with no native window needed
        land.InChunkMesh = true; land.MeshSpriteIndex = 3;
        Assert.True(scene.TryBakedTieKey(in data, 0, out var key));
        Assert.Equal(new LegacyTieKey(LegacyTieStage.MeshLand, 1, 2, 3), key);
        Assert.Equal(0, map.QueuedChunks);
        AllocationAssert.Zero(() =>
        {
            if (!scene.TryBakedTieKey(in data, 0, out _)) throw new System.InvalidOperationException();
        });

        chunk.ArtPending = true;
        Assert.False(scene.TryBakedTieKey(in data, 0, out _));
        Assert.True(map.IsQueuedForTest(1, 2));
        chunk.ArtPending = false;
        chunk.Mesh.IsDirty = true;
        Assert.False(scene.TryBakedTieKey(in data, 0, out _));
        chunk.Mesh.IsDirty = false;
        var missingOrdinal = data with { MatchOrdinal = 1 };
        Assert.False(scene.TryBakedTieKey(in missingOrdinal, 0, out _));
    }
}
