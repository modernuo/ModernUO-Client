using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework.Graphics;
using Uo.Render;
using Xunit;
using MapT = ClassicUO.Game.Map.Map;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public sealed class TieReferenceDemandTests : System.IDisposable
{
    private readonly Settings _previousSettings = Settings.GlobalSettings;

    public TieReferenceDemandTests() => Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = true };

    public void Dispose() => Settings.GlobalSettings = _previousSettings;

    sealed class DeviceService(GraphicsDevice device) : IGraphicsDeviceService
    {
        public GraphicsDevice GraphicsDevice => device;
        public event System.EventHandler<System.EventArgs> DeviceCreated { add { } remove { } }
        public event System.EventHandler<System.EventArgs> DeviceDisposing { add { } remove { } }
        public event System.EventHandler<System.EventArgs> DeviceReset { add { } remove { } }
        public event System.EventHandler<System.EventArgs> DeviceResetting { add { } remove { } }
    }

    static void DeviceWithoutWindow(GameSeam seam)
    {
        var device = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        System.GC.SuppressFinalize(device);
        typeof(Microsoft.Xna.Framework.Game).GetField("graphicsDeviceService", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(seam.Game, new DeviceService(device));
    }

    [Fact]
    public void ResidentDirtySourceDemandsMeshPublicationInsteadOfWaitingForTheCpuWalk()
    {
        using var seam = new GameSeam(profile: false);
        DeviceWithoutWindow(seam);
        var world = new World();
        var map = new MapT(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map))!.SetValue(world, map);
        var chunk = map.LoadEmptyChunkForTest(1, 2);
        var land = (Land)RuntimeHelpers.GetUninitializedObject(typeof(Land));
        land.X = 8; land.Y = 16;
        chunk.AddGameObject(land, 0, 0);
        var scene = new GameScene(world);
        var data = new BakedTieData(2527, 8, 16, 0, 0);
        bool resolved = scene.TryBakedTieKey(in data, 0, out _);
        if (MapT.Incremental)
        {
            Assert.False(resolved);
            Assert.True(chunk.Mesh.IsDirty);
            Assert.True(map.IsQueuedForTest(1, 2));
            var load = typeof(MapT).GetMethod("TryLoadQueued", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<System.Func<int, int, ChunkLoadResult>>(map);
            Assert.Equal(ChunkLoadResult.Loaded, load(1, 2));
        }
        else Assert.True(resolved); // synchronous mode has no UpdateLoading: the same demand must build immediately
        Assert.False(chunk.Mesh.IsDirty);
        Assert.True(scene.TryBakedTieKey(in data, 0, out _));
        AllocationAssert.Zero(() =>
        {
            if (!scene.TryBakedTieKey(in data, 0, out _)) throw new System.InvalidOperationException();
        });
    }

    [Fact]
    public void QueuedResidentDirtyMeshConsumesLoaderBudgetAndPublishesItsRevision()
    {
        using var seam = new GameSeam(profile: false);
        DeviceWithoutWindow(seam);
        var world = new World();
        var map = new MapT(world, 0, 4, 4);
        var chunk = map.LoadEmptyChunkForTest(1, 2);
        long before = chunk.Mesh.TieRevision;
        var load = typeof(MapT).GetMethod("TryLoadQueued", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<System.Func<int, int, ChunkLoadResult>>(map);
        Assert.Equal(ChunkLoadResult.Loaded, load(1, 2));
        Assert.False(chunk.Mesh.IsDirty);
        Assert.True(chunk.Mesh.TieRevision > before);
        Assert.Equal(ChunkLoadResult.Done, load(1, 2));
    }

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
