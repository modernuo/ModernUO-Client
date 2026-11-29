using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.UI;

[Collection("SpanBuffersCollection")]
public sealed class WorldViewportSizeTests
{
    [Theory]
    [InlineData(9000, 6000, 7680, 4320)]
    [InlineData(8000, 1080, 7680, 1080)]
    [InlineData(1920, 5000, 1920, 4320)]
    [InlineData(1920, 1080, 1920, 1080)]
    [InlineData(7680, 4320, 7680, 4320)]
    [InlineData(-1, 0, 640, 480)]
    [InlineData(int.MaxValue, int.MinValue, 7680, 480)]
    public void ResizeAndDriverClampLogicalSize(int width, int height, int expectedWidth, int expectedHeight)
    {
        using var seam = new GameSeam();
        var world = new World();
        var scene = new GameScene(world);
        scene.Camera.Bounds = new Rectangle(20, 30, 800, 600);
        var previousChat = UIManager.SystemChat;
        var viewport = new WorldViewportGump(world, scene);
        try
        {
            var requested = new Point(width, height);
            var expected = new Point(expectedWidth, expectedHeight);

            Assert.Equal(expected, viewport.ResizeViewport(requested));
            Assert.Equal(expectedWidth, scene.Camera.Bounds.Width);
            Assert.Equal(expectedHeight, scene.Camera.Bounds.Height);
            Assert.Equal(20, scene.Camera.Bounds.X);
            Assert.Equal(30, scene.Camera.Bounds.Y);

            viewport.SetViewportSize(new Point(1024, 768));
            viewport.SetViewportSize(requested);
            Assert.Equal(expectedWidth, scene.Camera.Bounds.Width);
            Assert.Equal(expectedHeight, scene.Camera.Bounds.Height);
            Assert.Equal(expectedWidth + WorldViewportGump.BORDER_WIDTH * 2, viewport.Width);
            Assert.Equal(expectedHeight + WorldViewportGump.BORDER_WIDTH * 2, viewport.Height);
        }
        finally
        {
            viewport.Dispose();
            UIManager.SystemChat = previousChat;
        }
    }
}
