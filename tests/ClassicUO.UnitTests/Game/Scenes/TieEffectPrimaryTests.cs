using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public sealed class TieEffectPrimaryTests
{
    [Fact]
    public void FrameSnapshotsEncodingAndRestoresNestedScopesWithoutAllocating()
    {
        var prior = Settings.GlobalSettings;
        var priorGeo = DepthModel.OverrideForTests;
        var priorLand = LandSurfaceClip.OverrideForTests;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = true };
            DepthModel.OverrideForTests = false; LandSurfaceClip.OverrideForTests = false;
            using (GpuDepthKey.Frame(false))
            {
                Settings.GlobalSettings.GpuTieOrderExplicit = false;
                Assert.True(GpuDepthKey.Configured);
                Assert.True(GpuDepthKey.On);
                using (GpuDepthKey.Frame(false)) Assert.False(GpuDepthKey.On);
                Assert.True(GpuDepthKey.On);
            }
            Assert.False(GpuDepthKey.On);
            ClassicUO.UnitTests.TestSupport.AllocationAssert.AtMost(0, () =>
            {
                for (int i = 0; i < 1024; i++)
                {
                    using var frame = GpuDepthKey.Frame(false);
                    _ = GpuDepthKey.On;
                }
            });
        }
        finally { Settings.GlobalSettings = prior; DepthModel.OverrideForTests = priorGeo; LandSurfaceClip.OverrideForTests = priorLand; }
    }
    [Theory]
    [InlineData(0.49f, 0f, 0.3f, 0.50f)]
    [InlineData(0.50f, 1f, 0.75f, 0.49f)]
    [InlineData(200f, 199f, 199.5f, 200.01f)]
    [InlineData(200f, 202f, 201f, 199.99f)]
    public void ExplicitEffectClampKeepsOnePrimaryStepAcrossZero(float stripDepth, float anchor, float depth, float expected)
    {
        var prior = Settings.GlobalSettings;
        var priorGeo = DepthModel.OverrideForTests;
        var priorLand = LandSurfaceClip.OverrideForTests;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = true };
            DepthModel.OverrideForTests = false; LandSurfaceClip.OverrideForTests = false;
            var bounds = new Rectangle(0, 0, 100, 100);
            EffectOrderPiece[] strips = [new(bounds, stripDepth, 95, 9, 1, anchor)];
            uint camera = GpuDepthKey.Camera(0);
            var result = EffectMobileOrder.Resolve(bounds, depth, 96, strips, [], true, true, camera);
            Assert.Equal(EffectOrderDecision.Adjusted, result.Decision);
            Assert.Equal(expected, result.Depth, 4);
            Assert.Equal((int)System.MathF.Round(expected * 100) - 50, GpuDepthKey.Primary(result.Key));
        }
        finally { Settings.GlobalSettings = prior; DepthModel.OverrideForTests = priorGeo; LandSurfaceClip.OverrideForTests = priorLand; }
    }
}
