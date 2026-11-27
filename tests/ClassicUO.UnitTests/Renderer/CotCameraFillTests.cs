using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class CotCameraFillTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HiddenPassUsesTheCameraOffsetOfTheCurrentFill(bool shader)
    {
        using var seam = new Network.Packets.GameSeam();
        bool previous = Settings.GlobalSettings.CotGradientShader;
        try
        {
            Settings.GlobalSettings.CotGradientShader = shader;
            ProfileManager.CurrentProfile.UseCircleOfTransparency = true;
            ProfileManager.CurrentProfile.CircleOfTransparencyType = 1;
            var world = new World(); world.CreatePlayer(1);
            // Britain bench1672:2477,3520: 0CE7 at1517,1648,20, instance(-2949,69409,135,133),
            // camera(-2946,68690), zoom.5, viewport1280x720, top719.5. Its top covers the last pixel row.
            seam.Game.UO.FileManager.TileData.StaticData[0xCE7] = new StaticTiles { Height = 2 };
            var obj = Static.Create(world, 0xCE7, 0, 0);
            obj.X = 1517; obj.Y = 1648; obj.Z = 20;
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            var camera = new Camera(.5f, 2.5f) { Bounds = new Rectangle(0, 0, 1280, 720), Zoom = 2 };
            typeof(Scene).GetField("<Camera>k__BackingField", Fields)!.SetValue(scene, camera);
            var art = new SpriteEntry[0x4000 + 0xCE8];
            art[0x4000 + 0xCE7] = new SpriteEntry { OrigW = 135, OrigH = 163, W = 135, H = 133 };
            Set("_world", world); Set("_gpuArt", art);
            Set("_gpuWorld", RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer)));
            Set("_maxZ", 127);
            // DrawWorldGpu used to capture this rectangle before the fill updated the offset.
            camera.SetWorldOffset(-3586, 68329);
            var min = camera.ScreenToWorld(Point.Zero);
            var max = camera.ScreenToWorld(new Point(1280, 720));
            Set("_gpuView", new Rectangle(min.X, min.Y, max.X - min.X, max.Y - min.Y));
            Assert.Equal(1079, max.Y);
            // GetViewPort changes the snapped translation by half a target pixel.
            camera.SetWorldOffset(-3586, 68330);
            Set("_offset", new Point(-3586, 68330));
            var center = camera.GpuCenter(1280, 720);
            Assert.Equal(-2946, center.X); Assert.Equal(68690, center.Y); Assert.Equal(.5f, center.Scale);
            typeof(GameScene).GetMethod("BeginCotGradient", Fields)!.Invoke(scene, null);
            Assert.Equal(shader, scene.GpuGradientActive);
            typeof(GameScene).GetMethod("GpuPrepareBegin", Fields)!.Invoke(scene, null);
            Assert.True((bool)typeof(GameScene).GetMethod("GpuStaticVisible", Fields)!.Invoke(scene, [obj])!);
            Assert.Equal(1080, ((Rectangle)typeof(GameScene).GetField("_gpuView", Fields)!.GetValue(scene)!).Bottom);
            void Set(string name, object value) => typeof(GameScene).GetField(name, Fields)!.SetValue(scene, value);
        }
        finally { Settings.GlobalSettings.CotGradientShader = previous; }
    }
}
