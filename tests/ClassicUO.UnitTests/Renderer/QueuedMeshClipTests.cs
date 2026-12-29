using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.Map;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.Graphics;
using Microsoft.Xna.Framework;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.Network.Packets;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("SpanBuffersCollection")]
public class QueuedMeshClipTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Queued_Land_And_Statics_Match_The_Synchronous_Vertices(bool active, bool stretched)
    {
        using var seam = new GameSeam();
        using var device = new RecordingGfxDevice { Record = false };
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        typeof(ClassicUO.GameController).GetProperty("Gfx", fields)!.SetValue(seam.Game, device);
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        typeof(GameScene).GetField("_landClipActive", fields)!.SetValue(scene, active);
        seam.Game.SetSceneForTests(scene);
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        var chunk = map.LoadEmptyChunkForTest(0, 0);
        var texture = device.CreateTexture(64, 64, GfxFormat.Rgba8);
        var art = seam.Game.UO.Arts;
        art.SetResidentForTests(1, texture, 44, 60);
        ((SpriteInfo[])art.GetType().GetField("_spriteInfos", fields)!.GetValue(art)!)[1] = new SpriteInfo { Texture = texture, UV = new Rectangle(0, 0, 44, 44) };
        var texmaps = (ClassicUO.Renderer.Texmaps.Texmap)RuntimeHelpers.GetUninitializedObject(typeof(ClassicUO.Renderer.Texmaps.Texmap));
        texmaps.GetType().GetField("_spriteInfos", fields)!.SetValue(texmaps, new[] { new SpriteInfo { Texture = texture, UV = new Rectangle(0, 0, 64, 64) } });
        typeof(ClassicUO.UltimaOnline).GetProperty("Texmaps")!.SetValue(seam.Game.UO, texmaps);
        var tiles = Chunk.StaticTileData;
        var depth = DepthModel.OverrideForTests;
        try
        {
            DepthModel.OverrideForTests = false;
            Chunk.StaticTileData = seam.Game.UO.FileManager.TileData.StaticData;
            var land = Land.Create(world, 1);
            land.X = 2; land.Y = 3; land.Z = 4; land.AllowedToDraw = true; land.IsStretched = stretched;
            land.YOffsets = new UltimaBatcher2D.YOffsets { Top = 16, Right = 20, Left = 24, Bottom = 28 };
            chunk.AddGameObject(land, 2, 3);
            var st = Static.Create(world, 1, 0, 5);
            st.X = 2; st.Y = 3; st.AllowedToDraw = true;
            chunk.AddGameObject(st, 2, 3);
            typeof(ClassicUO.Game.Map.Map).GetMethod("BuildMeshQueued", fields)!.Invoke(map, new object[] { chunk });
            Assert.Equal(1, chunk.Mesh.Land.Count);
            Assert.Equal(1, chunk.Mesh.Statics.Count);
            var queuedLand = chunk.Mesh.Land.Vertices[0];
            var queuedStatic = chunk.Mesh.Statics.Vertices[0];
            Assert.Equal(active, queuedLand.TextureCoordinate0.Z < 0);
            Assert.Equal(active, queuedStatic.TextureCoordinate0.Z < 0);
            if (active) chunk.Mesh.Build<Uo.Render.LandSubmission>(chunk, world, device);
            else chunk.Mesh.Build<Uo.Render.OrdinarySubmission>(chunk, world, device);
            Assert.Equal(queuedLand, chunk.Mesh.Land.Vertices[0]);
            Assert.Equal(queuedStatic, chunk.Mesh.Statics.Vertices[0]);
            var batcher = new UltimaBatcher2D(device);
            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Discard, default);
            batcher.Begin();
            var draw = typeof(RenderLists).GetMethods(fields | BindingFlags.Static)
                .Single(m => m.Name == "DrawMeshLayer" && m.IsGenericMethodDefinition)
                .MakeGenericMethod(active ? typeof(Uo.Render.LandSubmission) : typeof(Uo.Render.OrdinarySubmission));
            int before = device.Draws;
            foreach (var layer in new[] { chunk.Mesh.Land, chunk.Mesh.Statics })
            {
                layer.SetVisible(0, 255); layer.BuildVisibleIndices();
                batcher.MeshIndices.Reserve(6);
                Assert.Equal(1, draw.Invoke(null, new object[] { batcher, layer }));
            }
            batcher.End();
            Assert.Equal(before + 2, device.Draws);
            typeof(GameScene).GetField("_landClipActive", fields)!.SetValue(scene, !active);
            chunk.Mesh.IsDirty = true;
            typeof(ClassicUO.Game.Map.Map).GetMethod("BuildMeshQueued", fields)!.Invoke(map, new object[] { chunk });
            Assert.Equal(!active, chunk.Mesh.BuiltLandClip);
            Assert.Equal(!active, chunk.Mesh.Land.Vertices[0].TextureCoordinate0.Z < 0);
            Assert.Equal(!active, chunk.Mesh.Statics.Vertices[0].TextureCoordinate0.Z < 0);
        }
        finally { Chunk.StaticTileData = tiles; DepthModel.OverrideForTests = depth; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Queue_Uses_The_Draw_Walks_Effective_Submission(bool active)
    {
        using var seam = new GameSeam(profile: false);
        using var device = new RecordingGfxDevice { Record = false };
        typeof(ClassicUO.GameController).GetProperty("Gfx", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(seam.Game, device);
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        typeof(GameScene).GetField("_landClipActive", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, active);
        seam.Game.SetSceneForTests(scene);
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        var chunk = map.LoadEmptyChunkForTest(0, 0);
        typeof(ClassicUO.Game.Map.Map).GetMethod("BuildMeshQueued", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(map, new object[] { chunk });
        Assert.False(chunk.Mesh.IsDirty);
        Assert.Equal(active, chunk.Mesh.BuiltLandClip);
        Assert.False(chunk.Mesh.BuiltForOtherOptions(chunk.Mesh.BuiltGeo, chunk.Mesh.BuiltWet, chunk.Mesh.BuiltHidesVegetation, active));
        Assert.True(chunk.Mesh.BuiltForOtherOptions(chunk.Mesh.BuiltGeo, chunk.Mesh.BuiltWet, chunk.Mesh.BuiltHidesVegetation, !active));
        long revision = chunk.Mesh.TieRevision;
        var previous = LandSurfaceClip.OverrideForTests;
        try
        {
            LandSurfaceClip.OverrideForTests = true;
            var targets = new RenderTargets();
            targets.EnsureSizes(device, RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(0, 0, 640, 480)));
            var batcher = new UltimaBatcher2D(device);
            var prepare = typeof(GameScene).GetMethod("PrepareLandClip", BindingFlags.Instance | BindingFlags.NonPublic)!;
            prepare.Invoke(scene, new object[] { targets, batcher, true, false, true, "test refusal" });
            Assert.False(scene.LandClipActive);
            Assert.NotNull(typeof(GameScene).GetField("_landClipInactiveReason", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));
            chunk.Mesh.IsDirty = true;
            typeof(ClassicUO.Game.Map.Map).GetMethod("BuildMeshQueued", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(map, new object[] { chunk });
            Assert.False(chunk.Mesh.BuiltLandClip);
            revision = chunk.Mesh.TieRevision;
            for (int i = 0; i < 16; i++)
            {
                prepare.Invoke(scene, new object[] { targets, batcher, true, false, true, "test refusal" });
                typeof(ClassicUO.Game.Map.Map).GetMethod("BuildMeshQueued", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(map, new object[] { chunk });
            }
            Assert.Equal(revision, chunk.Mesh.TieRevision);
        }
        finally { LandSurfaceClip.OverrideForTests = previous; }
    }
}
