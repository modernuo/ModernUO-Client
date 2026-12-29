#if CUO_DEVTOOLS
using System.Reflection;
using System.Runtime.InteropServices;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("SpanBuffersCollection")]
public class RenderDiagnosticsReviewTests
{
    const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Missing_Light_Layer_Drops_The_Log_Comparison_Base(bool observed)
    {
        using var seam = new GameSeam();
        using var device = new RecordingGfxDevice();
        typeof(ClassicUO.GameController).GetProperty("Gfx", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(seam.Game, device);
        using var targets = new RenderTargets();
        targets.EnsureSizes(device, RenderGeometry.Compute(4, 4, 4, 4, 1f, new Rectangle(0, 0, 4, 4)));
        LightFrameLog.Start(4);
        try
        {
            targets.HasLightLayer = true;
            LightFrameLog.OnLightPass(true, true, false, 1f, 1, 1, 0, 0);
            LightFrameLog.AfterComposite(targets, 4, 4);
            targets.HasLightLayer = false;
            if (observed) LightFrameLog.OnHeld();
            LightFrameLog.AfterComposite(targets, 4, 4);
            targets.HasLightLayer = true;
            var pixels = Enumerable.Repeat(Color.White, 16).ToArray();
            device.Update(targets.LightLayer, targets.LightLayer.Bounds, MemoryMarshal.AsBytes<Color>(pixels));
            LightFrameLog.OnLightPass(true, true, false, 1f, 1, 2, 0, 0);
            LightFrameLog.AfterComposite(targets, 4, 4);
            foreach (string field in new[] { "_jumps", "_listChanges", "_targetOnlyChanges", "_orangeFrames" })
                Assert.Equal(0, typeof(LightFrameLog).GetField(field, Static)!.GetValue(null));
        }
        finally { LightFrameLog.Stop(); }
    }

    [Fact]
    public void No_Overlay_Reports_The_Current_Device_Viewport_And_No_Projection()
    {
        using var device = new RecordingGfxDevice();
        var batcher = new UltimaBatcher2D(device);
        var texture = device.CreateTexture(4, 4, GfxFormat.Rgba8);
        batcher.Begin(); batcher.Draw(texture, Vector2.Zero, Vector3.UnitZ, 0f); batcher.End();
        var target = device.CreateTarget(400, 300, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
        var method = typeof(GeometryProbe).GetMethod("OnWorldPass");
        object[] args = { batcher, target, Matrix.Identity, true, 0d, 0d, 400, 300, 0, 0 };
        if (method.GetParameters().Length == 11) args = args.Append((object)false).ToArray();
        method.Invoke(null, args);
        Assert.Equal(new Point(400, 300), typeof(GeometryProbe).GetField("_worldVp", Static)!.GetValue(null));
        Assert.Equal(Point.Zero, typeof(GeometryProbe).GetField("_worldProj", Static)!.GetValue(null));
    }
}
#endif
