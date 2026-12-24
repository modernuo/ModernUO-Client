using System;
using System.IO;
using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Ecs;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests
{
    // window_size: saved at logout, asked for at the next login (GameScene).
    public class WindowSizingTests
    {
        private static readonly Rectangle Display = new(0, 0, 3840, 2160);
        private static readonly Rectangle Usable = new(0, 0, 3840, 2100);
        private const int Borders = 16, Caption = 39;

        private static readonly Point Limit = new(3840 - Borders, 2100 - Caption);

        // what GameScene.Load asks for and GameController.ClampToWindowDisplay leaves of it, in back-buffer pixels
        private static Point Login(string settings, float scale)
        {
            Point saved = JsonSerializer.Deserialize(settings, SettingsJsonContext.RealDefault.Settings).WindowSize.Value;
            int minWidth = (int)Math.Round(640 * scale), minHeight = (int)Math.Round(480 * scale);
            Point size = WindowSizing.ToOpen(saved, minWidth, minHeight);
            Point limit = DisplaySizeLimit.Limit(Display, Usable, false, Borders, Caption, 1f, minWidth, minHeight);
            DisplaySizeLimit.Clamp(ref size.X, ref size.Y, limit);

            return size;
        }

        // GameScene.Unload; density: back-buffer pixels per window unit (2 on a Retina display with -highdpi)
        private static string Logout(Point backBuffer, float scale, int density = 1)
        {
            RenderGeometry geometry = RenderGeometry.Compute(backBuffer.X / density, backBuffer.Y / density, backBuffer.X, backBuffer.Y,
                scale, new Rectangle(0, 0, 640, 480));

            return JsonSerializer.Serialize(new Settings { WindowSize = WindowSizing.ToSave(geometry) }, SettingsJsonContext.RealDefault.Settings);
        }

        [Theory]
        [InlineData(1f, 1)]
        [InlineData(1.25f, 1)]
        [InlineData(1.5f, 1)]
        [InlineData(2f, 1)]
        [InlineData(2f, 2)]
        public void A_Size_Survives_Every_Logout_And_Login(float scale, int density)
        {
            foreach (Point size in new[] { new Point(1800, 1200), new Point(1802, 1206), new Point(3022, 1998), Limit - new Point(0, 1) })
            {
                Point window = size;

                for (int i = 0; i < 20; i++)
                {
                    window = Login(Logout(window, scale, density), scale);
                    Assert.Equal(size, window);
                }
            }
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(1.25f)]
        [InlineData(1.5f)]
        [InlineData(2f)]
        public void An_Odd_Size_Survives_Too(float scale)
        {
            for (int d = 0; d < 12; d++)
            {
                var size = new Point(1801 + d, 1199 + d);
                Assert.Equal(size, Login(Logout(size, scale), scale));
            }
        }

        // files of older versions hold UI units, or anything the player wrote
        [Theory]
        [InlineData("1200, 800")]
        [InlineData("640, 480")]
        [InlineData("1, 1")]
        [InlineData("-5, 0")]
        [InlineData("20000, 20000")]
        public void An_Old_File_Opens_Between_The_Minimum_And_The_Display(string value)
        {
            string[] xy = value.Split(',');
            string file = JsonSerializer.Serialize(new Settings { WindowSize = new Point(int.Parse(xy[0]), int.Parse(xy[1])) },
                SettingsJsonContext.RealDefault.Settings);

            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
            {
                Point size = Login(file, scale);
                Assert.InRange(size.X, (int)Math.Round(640 * scale), Limit.X);
                Assert.InRange(size.Y, (int)Math.Round(480 * scale), Limit.Y);
                Assert.Equal(size, Login(Logout(size, scale), scale)); // and stays
            }
        }

        // the tests above rebuild what the scene does; this one holds the scene to the helpers
        [Fact]
        public void The_Game_Scene_Uses_Them()
        {
            string source = WriteSiteScanner.StripCommentsAndStrings(File.ReadAllText(Path.Combine(WriteSiteScanner.FindRepoRoot(),
                "src", "ClassicUO.Client", "Game", "Scenes", "GameScene.cs")));

            Assert.Contains("GlobalSettings.WindowSize = WindowSizing.ToSave(Client.Game.Geometry)", source);
            Assert.Contains("WindowSizing.ToOpen(Settings.GlobalSettings.WindowSize.Value,", source);
        }
    }
}
