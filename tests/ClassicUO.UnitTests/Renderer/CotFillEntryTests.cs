using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class CotFillEntryTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    // Entry coordinates from bench 1669 art-check-1 and bench 1676 mount-048.
    // This invokes the same fill-to-walk call used by FillGameObjectListCore, not a copy of its arguments.
    [Theory]
    [InlineData(false, 1491, 1621, 10)]
    [InlineData(true, 1491, 1621, 10)]
    [InlineData(false, 1223, 1749, 0)]
    [InlineData(true, 1223, 1749, 0)]
    public void ZBandEntryRefreshesPositionWithoutSkippingRequiredFade(bool shader, int x, int y, sbyte z)
    {
        using var seam = new Network.Packets.GameSeam();
        bool prior = Settings.GlobalSettings.CotGradientShader;
        var snap = typeof(GameScene).GetField("_snapAlphas", BindingFlags.Static | BindingFlags.NonPublic)!;
        var step = typeof(GameScene).GetField("_alphaStepSize", BindingFlags.Static | BindingFlags.NonPublic)!;
        object oldSnap = snap.GetValue(null)!, oldStep = step.GetValue(null)!;
        try
        {
            Settings.GlobalSettings.CotGradientShader = shader;
            ProfileManager.CurrentProfile.UseObjectsFading = true;
            ProfileManager.CurrentProfile.UseCircleOfTransparency = false;
            snap.SetValue(null, false);
            step.SetValue(null, 25);
            var world = new World(); world.CreatePlayer(1);
            seam.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles { Height = 1 };
            var obj = Static.Create(world, 1, 0, 0);
            obj.X = (ushort)x; obj.Y = (ushort)y; obj.Z = z;
            obj.UpdateScreenPosition();
            var chunk = Chunk.Create(world, x >> 3, y >> 3);
            var previousTiles = Chunk.StaticTileData;
            try { Chunk.StaticTileData = seam.Game.UO.FileManager.TileData.StaticData; chunk.AddGameObject(obj, x & 7, y & 7); }
            finally { Chunk.StaticTileData = previousTiles; }
            obj.InChunkMesh = true;
            obj.MeshSpriteIndex = 0;
            obj.AlphaHue = 0;
            obj.UpdateRealScreenPosition(0, 0);
            obj.ScreenPositionGen = 1;
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            Set("_world", world);
            Set("_drawFrame", 532u);
            Set("_screenPositionGen", 2);
            Set("_offset", new Point((x - y) * 22, (x + y) * 22 - z * 4));
            Set("_minPixel", new Vector2(-100, -100));
            Set("_maxPixel", new Vector2(100, 100));
            Set("_maxZ", 127);
            Set("_alphaChanged", true);
            Set("_meshHueEpoch", new MeshHueEpoch());
            typeof(GameScene).GetMethod("BeginMeshHueFrame", Fields)!.Invoke(scene, null);
            typeof(GameScene).GetMethod("AddFillTileToRenderList", Fields)!.MakeGenericMethod(typeof(NormalTraversal))
                .Invoke(scene, [obj, false, chunk, true, true, false]);
            Assert.Equal(25, obj.AlphaHue);
            Assert.Equal(new Point(-22, -22), obj.RealScreenPosition);
            Assert.Equal(2, obj.ScreenPositionGen);
            Assert.Equal(532u, obj.DrawnFrame);
            void Set(string name, object value) => typeof(GameScene).GetField(name, Fields)!.SetValue(scene, value);
        }
        finally
        {
            Settings.GlobalSettings.CotGradientShader = prior;
            snap.SetValue(null, oldSnap);
            step.SetValue(null, oldStep);
        }
    }
}
