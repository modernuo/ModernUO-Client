using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Uo.Render;
using Xunit;
using MapT = ClassicUO.Game.Map.Map;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public sealed class TieCheckerIsolationTests
{
    private delegate void Build(ref global::Uo.Render.Renderer.FrameInput frame);

    // Calling the real checker frame builder avoids native submission while retaining its
    // production ILegacyTieSource -> GameScene -> Map lookup and admission side effects.
    [Theory]
    [InlineData("missing", 0)]
    [InlineData("dirty", 0)]
    [InlineData("ready", 0)]
    [InlineData("art-pending", 0)]
    [InlineData("missing", 2)]
    [InlineData("dirty", 2)]
    [InlineData("ready", 2)]
    [InlineData("art-pending", 2)]
    public unsafe void OffCheckerReferencesPreserveLoadingAndFrameAdmission(string source, int pending)
    {
        var previousSettings = Settings.GlobalSettings;
        var previousPack = BakeJob.Pack;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = false };
            var host = new World();
            var map = new MapT(host, 0, 4, 4);
            typeof(World).GetProperty(nameof(World.Map))!.SetValue(host, map);
            if (source != "missing")
            {
                var chunk = map.LoadEmptyChunkForTest(1, 2);
                var land = (Land)RuntimeHelpers.GetUninitializedObject(typeof(Land));
                land.X = 8; land.Y = 16;
                chunk.AddGameObject(land, 0, 0);
                chunk.Mesh.IsDirty = source == "dirty";
                chunk.ArtPending = source == "art-pending";
            }
            map.DrawPending = pending;
            var scene = new GameScene(host);
            var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
            typeof(GpuWorldRenderer).GetField("_scene", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(gpu, scene);
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            var chunks = new ChunkStore(pack, null, 256);
            chunks.SetTieMetadataEnabled(true);
            chunks.InjectDebugChunk([new SpriteInstance { Whf = 88u | 88u << 12, Depth = BakeJob.DepthKeyD(2527, 8, 0) }],
                1, [new BakedTieData(2527, 8, 16, 0, 0)]);
            byte* mapped = stackalloc byte[4096]; uint offset = 0;
            Assert.Equal(1, chunks.StageUploads(mapped, ref offset, 4096, 1));
            Assert.True(chunks.SetTieMetadataEnabled(true));
            var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            void Set(string name, object value) => typeof(WorldRenderer).GetField(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(world, value);
            Set("Chunks", chunks); Set("_dynamic", Array.Empty<SpriteInstance>());
            Set("_table", new ChunkDraw[] { new() { First = 0, Prefix = 0 } });
            Set("_chunkCount", 1); Set("_instances", 1);
            Set("_tieDynamics", Array.Empty<TiePrimitive>());
            world.LegacyTieSource = gpu;
            var build = typeof(WorldRenderer).GetMethod("BuildExplicitTieFrame", BindingFlags.NonPublic | BindingFlags.Instance)!
                .CreateDelegate<Build>(world);
            var frame = new global::Uo.Render.Renderer.FrameInput
            {
                Uniforms = new() { CamDepth = BakeJob.DepthKeyD(2527, 8, 0) }
            };
            void Frame() => build(ref frame);
            Frame();
            Assert.Equal(source is "missing" or "dirty" ? 1 : 0, world.TieFrameMissingReference);
            Assert.False(frame.StreamOnly);
            Assert.Equal(pending, map.DrawPending);
            Assert.Equal(0, map.QueuedChunks);
            Assert.False(map.IsQueuedForTest(1, 2));
            Assert.Equal(pending == 0, map.DrawPending == 0); // GameScene's visibleReady map condition
            Assert.Equal(source == "dirty", map.GetChunk(8, 16, false)?.Mesh.IsDirty ?? false);
            AllocationAssert.Zero(Frame);
            Assert.Equal(pending, map.DrawPending);
            Assert.Equal(0, map.QueuedChunks);
        }
        finally { Settings.GlobalSettings = previousSettings; BakeJob.Pack = previousPack; }
    }
}
