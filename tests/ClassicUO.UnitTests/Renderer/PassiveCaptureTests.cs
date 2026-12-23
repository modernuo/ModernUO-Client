using ClassicUO.Graphics;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class PassiveCaptureTests
{
    class Capture : ISpriteCapture
    {
        public bool Draw(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, bool scaled, float depth, SpriteCaptureMode mode) => true;
        public bool DrawRotated(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, float rotation, float depth) => true;
        public bool DrawSitted(GfxTexture texture, Vector2 position, Rectangle source, Vector3 mod, Vector3 hue, bool flip, float depth) => true;
    }
    class Observer : Capture, IReadOnlySpriteCapture { }

    [Fact]
    public void ReadOnlyDemandObserverDoesNotDisableLegacyInstancing()
    {
        Assert.False(UltimaBatcher2D.CaptureRequiresQuads(null));
        Assert.False(UltimaBatcher2D.CaptureRequiresQuads(new Observer()));
        Assert.True(UltimaBatcher2D.CaptureRequiresQuads(new Capture()));
    }
}
