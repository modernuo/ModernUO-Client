using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class ProfileViewportSizeTests
{
    [Theory]
    [InlineData(12000, 7000, 7680, 4320)]
    [InlineData(8000, 1080, 7680, 1080)]
    [InlineData(1920, 5000, 1920, 4320)]
    [InlineData(0, -100, 640, 480)]
    [InlineData(1920, 1080, 1920, 1080)]
    public void LoadedProfileUsesAdmittedLogicalViewport(int width, int height, int expectedWidth, int expectedHeight)
    {
        using var seam = new GameSeam();
        var saved = new Profile { GameWindowSize = new Point(width, height), GameWindowPosition = new Point(-7, 31) };
        string json = JsonSerializer.Serialize(saved, ProfileJsonContext.DefaultToUse.Profile);
        var loaded = JsonSerializer.Deserialize(json, ProfileJsonContext.DefaultToUse.Profile);
        var scene = new GameScene(new World());
        scene.ApplyProfileViewport(loaded);
        Assert.Equal(new Rectangle(0, 31, expectedWidth, expectedHeight), scene.Camera.Bounds);
    }
}
