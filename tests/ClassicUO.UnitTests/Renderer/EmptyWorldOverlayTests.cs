using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("SpanBuffersCollection")]
public class EmptyWorldOverlayTests
{
    static Action<UltimaBatcher2D, GfxTarget, GpuWorldRenderer> Submission(GameScene scene, bool land)
    {
        using var module = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
        var methods = module.Types.Single(t => t.Name == "GameScene").Methods;
        var body = methods.SingleOrDefault(m => m.Name == "SubmitWorldOverlay")
            ?? methods.Single(m => m.Name == "DrawWorldGpu" && m.HasGenericParameters);
        // Check the production pass path first, including versions that still submit it inline.
        Assert.Contains(body.Body.Instructions, i => i.Operand is MethodReference m && m.Name == "get_HasRecordedSprites");
        return typeof(GameScene).GetMethod("SubmitWorldOverlay", BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(land ? typeof(Uo.Render.LandSubmission) : typeof(Uo.Render.OrdinarySubmission))
            .CreateDelegate<Action<UltimaBatcher2D, GfxTarget, GpuWorldRenderer>>(scene);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Only_Geometry_Opens_An_Overlay_Pass(bool geometry, bool land)
    {
        using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
        using var device = new RecordingGfxDevice();
        var batcher = new UltimaBatcher2D(device);
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        var pass = new RecordedPass();
        typeof(GameScene).GetField("_worldOverlay", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, pass);
        var target = device.CreateTarget(400, 300, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
        var texture = device.CreateTexture(4, 4, GfxFormat.Rgba8);
        batcher.BeginDeferredWorld(pass, target.Bounds);
        batcher.Begin();
        if (geometry) batcher.Draw(texture, Vector2.Zero, Vector3.UnitZ, 0f);
        batcher.End();
        Assert.Equal(RecordingResult.Changed, batcher.StopRecording());
        device.Take();
        Submission(scene, land)(batcher, target, null);
        var calls = device.Take();
        Assert.Equal(geometry ? 1 : 0, calls.Count(c => c.StartsWith("pass:")));
        Assert.Equal(geometry ? 1 : 0, device.Draws);
        Assert.Equal(geometry, pass.Valid);
        Assert.Equal(device.Viewport, batcher.Viewport);
        var next = new RecordedPass();
        batcher.BeginDeferredWorld(next, target.Bounds);
        batcher.Begin(); batcher.End();
        Assert.Equal(RecordingResult.Changed, batcher.StopRecording());
        batcher.DropRecording(next);
    }

    [Fact]
    public void Empty_Overlays_Allocate_Nothing_And_Keep_The_Previous_Pass()
    {
        using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
        using var device = new RecordingGfxDevice { Record = false };
        var batcher = new UltimaBatcher2D(device);
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        var pass = new RecordedPass();
        typeof(GameScene).GetField("_worldOverlay", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, pass);
        var target = device.CreateTarget(400, 300, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
        var texture = device.CreateTexture(4, 4, GfxFormat.Rgba8);
        batcher.BeginDeferredWorld(pass, target.Bounds);
        batcher.Begin(); batcher.Draw(texture, Vector2.Zero, Vector3.UnitZ, 0f); batcher.End();
        batcher.StopRecording(); batcher.SubmitRecording(pass);
        var vertices = pass.Vertices;
        var submit = Submission(scene, false);
        int draws = device.Draws, forgets = device.Forgets;
        ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
        {
            batcher.BeginDeferredWorld(pass, target.Bounds);
            batcher.Begin(); batcher.End(); batcher.StopRecording();
            submit(batcher, target, null);
        });
        Assert.Equal(draws, device.Draws);
        Assert.Equal(forgets, device.Forgets);
        Assert.Same(vertices, pass.Vertices);
        Assert.True(pass.Valid);
        Assert.Equal(1, pass.SpriteCount);
        Assert.Single(pass.Segments);
    }
}
