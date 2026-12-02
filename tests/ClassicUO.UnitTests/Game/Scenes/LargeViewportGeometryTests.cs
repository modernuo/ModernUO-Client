using System;
using System.Collections.Generic;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class LargeViewportGeometryTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public static IEnumerable<object[]> Views()
    {
        foreach (var (width, height) in new[] { (2560, 1440), (3840, 2160), (7680, 4320) })
        foreach (float zoom in new[] { 1f, 1.5f, 2f, 2.5f })
            yield return [width, height, zoom];
        yield return [3840, 2054, .7f];
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void ProductionFillAndGpuCameraCoverTheSameViewport(int width, int height, float zoom)
    {
        using var seam = new GameSeam();
        var world = new World();
        world.CreatePlayer(1);
        world.Player.X = 1430; world.Player.Y = 1690;
        var scene = new GameScene(world);
        scene.Camera.Bounds = new Rectangle(0, 0, width, height);
        scene.Camera.Zoom = zoom;
        bool margin = Settings.GlobalSettings.ViewMargin;
        try
        {
            Settings.GlobalSettings.ViewMargin = false;
            typeof(GameScene).GetMethod("GetViewPort", Private)!.Invoke(scene, null);
            Point offset = Field<Point>("_offset");
            Point minTile = Field<Point>("_minTile"), maxTile = Field<Point>("_maxTile");
            Vector2 minPixel = Field<Vector2>("_minPixel"), maxPixel = Field<Vector2>("_maxPixel");
            var bands = FillDiamond.Compute(offset.X, offset.Y, minPixel, maxPixel, false, default, 0);
            var center = scene.Camera.GpuCenter(width, height);
            Assert.InRange(center.X, (1430 - 1690) * 22 - 1, (1430 - 1690) * 22 + 1);
            Assert.InRange(center.Y, (1430 + 1690) * 22 - 1, (1430 + 1690) * 22 + 1);
            Assert.Equal(1f / zoom, center.Scale);

            foreach (int sx in new[] { 0, width - 1 })
            foreach (int sy in new[] { 0, height - 1 })
            {
                Point p = scene.Camera.ScreenToWorld(new Point(sx, sy));
                int tx = (int)Math.Floor((p.X + offset.X + p.Y + offset.Y + 44) / 44.0);
                int ty = (int)Math.Floor((p.Y + offset.Y - p.X - offset.X) / 44.0);
                Assert.InRange(tx, minTile.X, maxTile.X);
                Assert.InRange(ty, minTile.Y, maxTile.Y);
                Assert.True(bands.Contains(tx, ty));
                ulong mask = FillDiamond.ChunkMasks(false, tx >> 3, ty >> 3,
                    new FillDiamond.Bands { Walk = bands, Hidden = bands }, 0, 0, out _);
                Assert.NotEqual(0UL, mask & (1UL << ((tx & 7) * 8 + (ty & 7))));

                double gpuX = width * .5 + (p.X + offset.X - WorldRenderer.SnapCenter(center.X, width, center.Scale)) * center.Scale;
                double gpuY = height * .5 + (p.Y + offset.Y - WorldRenderer.SnapCenter(center.Y, height, center.Scale)) * center.Scale;
                Point legacy = scene.Camera.WorldToScreen(p);
                Assert.InRange(Math.Abs(gpuX - legacy.X), 0, 1.01);
                Assert.InRange(Math.Abs(gpuY - legacy.Y), 0, 1.01);
            }

            T Field<T>(string name) => (T)typeof(GameScene).GetField(name, Private)!.GetValue(scene)!;
        }
        finally { Settings.GlobalSettings.ViewMargin = margin; }
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void CompatibilityDepthDoesNotSaturateVisibleLandOrMergeRanks(int width, int height, float zoom)
    {
        float cameraSum = 1430 + 1690;
        uint camera = BakeJob.CameraDepthKey(cameraSum);
        int radius = (int)Math.Ceiling(height * zoom / 44.0) + 26;
        foreach (int sum in new[] { (int)cameraSum - radius, (int)cameraSum, (int)cameraSum + radius })
        foreach (int z in new[] { -128, 0, 127 })
        foreach (int x in new[] { 1430 - (int)Math.Ceiling(width * zoom / 88.0), 1430 + (int)Math.Ceiling(width * zoom / 88.0) })
        {
            float previous = float.PositiveInfinity;
            for (int rank = 0; rank < 8; rank++)
            {
                uint key = BakeJob.DepthKeyD(sum * 100 + 127 + z, x, rank);
                float depth = .5f - unchecked((int)(key - camera)) * global::Uo.Render.Renderer.DepthScale;
                Assert.InRange(depth, float.Epsilon, 1f - float.Epsilon);
                Assert.True(depth < previous);
                previous = depth;
            }
        }
    }
}
