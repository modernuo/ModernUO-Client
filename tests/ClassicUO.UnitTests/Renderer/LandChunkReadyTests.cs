using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public sealed class LandChunkReadyTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private delegate void Fill(GameObject first, bool handles, Chunk chunk, bool full, bool zForce, bool merge);

    // A recorded run: draw 799 drops chunk (171,224), draw 868 drops (171,223).
    // Restoring skipBaked: !full || zForce reproduces the empty land layer with all 64 objects still resident.
    [Theory]
    [InlineData(224, true)]
    [InlineData(223, true)]
    [InlineData(224, false)]
    public void FullWalkPublishesEveryLandSpriteWhenTheChunkZBandChanges(int chunkY, bool zForce)
    {
        using var fixture = new Fixture(chunkY);
        fixture.Draw(zForce);
        Assert.Equal(64, fixture.Chunk.Mesh.Land.VisibleSpriteCount);
        foreach (Land land in fixture.Lands)
        {
            Assert.Equal(799u, land.DrawnFrame);
            Assert.Equal(2, land.ScreenPositionGen);
        }
    }

    [Fact]
    public void WarmedFullLandWalkAllocatesNothing()
    {
        using var fixture = new Fixture(224);
        fixture.Draw(true);
        AllocationAssert.Zero(() => fixture.Draw(true));
        Assert.Equal(64, fixture.Chunk.Mesh.Land.VisibleSpriteCount);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly Network.Packets.GameSeam _seam = new();
        private readonly GameScene _scene;
        private readonly Fill _fill;
        public readonly Chunk Chunk;
        public readonly Land[] Lands = new Land[64];

        public Fixture(int chunkY)
        {
            var world = new World();
            world.CreatePlayer(1);
            ProfileManager.CurrentProfile.UseCircleOfTransparency = false;
            Chunk = Chunk.Create(world, 171, chunkY);
            Chunk.Mesh.Land.Count = 64;
            for (int x = 0; x < 8; x++)
            for (int y = 0; y < 8; y++)
            {
                int i = x * 8 + y;
                var land = Lands[i] = Land.Create(world, 197);
                land.X = (ushort)(1368 + x);
                land.Y = (ushort)(chunkY * 8 + y);
                land.Z = 8;
                land.AllowedToDraw = true;
                land.UpdateScreenPosition();
                Chunk.AddGameObject(land, x, y);
                land.InChunkMesh = true;
                land.MeshSpriteIndex = i;
                land.ScreenPositionGen = 1;
                land.DrawnFrame = 798;
            }
            _scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            Set("_world", world);
            Set("_drawFrame", 799u);
            Set("_screenPositionGen", 2);
            Set("_offset", new Point((1368 - chunkY * 8) * 22, (1368 + chunkY * 8) * 22 - 32));
            Set("_minPixel", new Vector2(-1000, -1000));
            Set("_maxPixel", new Vector2(1000, 1000));
            Set("_maxZ", 127);
            Set("_maxGroundZ", (sbyte)127);
            Set("_meshHueEpoch", new MeshHueEpoch());
            typeof(GameScene).GetMethod("BeginMeshHueFrame", Fields)!.Invoke(_scene, null);
            _fill = typeof(GameScene).GetMethod("AddFillTileToRenderList", Fields)!
                .MakeGenericMethod(typeof(NormalTraversal)).CreateDelegate<Fill>(_scene);
        }

        public void Draw(bool zForce)
        {
            Chunk.Mesh.Land.ResetVisibility();
            foreach (Land land in Lands)
                _fill(land, false, Chunk, true, zForce, false);
            Chunk.Mesh.Land.BuildVisibleIndices();
        }

        private void Set(string name, object value) => typeof(GameScene).GetField(name, Fields)!.SetValue(_scene, value);
        public void Dispose() => _seam.Dispose();
    }
}
