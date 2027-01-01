using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using MUOC.Assets;
using MUOC.Game;
using MUOC.Game.GameObjects;
using MUOC.Game.Scenes;
using Uo.Render;
using Xunit;

namespace MUOC.UnitTests.Game.Scenes;

// stable_tie_order: an effect in the view must not change how the other objects are ordered, in either renderer
public sealed partial class GpuLegacyDepthParityTests
{
    private static bool GpuTieRule(bool effect)
    {
        var lists = new RenderLists();
        if (effect) lists.Add(TestEffect(), false);
        var gpu = (GpuWorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        lists.CaptureRenderLists<OrdinarySubmission>(TestBatcher(), sbyte.MinValue, gpu);
        return gpu.LateOpaqueFirst;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuSeeThroughItemOverAFloorDoesNotDependOnAnEffectInTheView(bool stable)
    {
        using var seam = EffectSeam();
        StableTieOrder.OverrideForTests = stable;
        try
        {
            var floor = Item("floor", 100, 100);
            var symbol = Item("symbol", 100, 100);
            var instance = symbol.Gpu;
            instance.Alpha = 128;
            Assert.True(instance.Translucent);
            Assert.Equal(floor.Gpu.Depth, instance.Depth);

            bool Shows(bool effect)
            {
                bool rule = GpuTieRule(effect);
                return GpuAccepts(GpuWindow(symbol with { Gpu = instance }, 200, rule), GpuWindow(floor, 200), true,
                    RunBlend(instance, rule) == InstanceBlend.NormalOrdered);
            }

            Assert.True(Shows(effect: true));
            Assert.Equal(stable, Shows(effect: false)); // off: the symbol blinked with the effects around it
        }
        finally
        {
            StableTieOrder.OverrideForTests = null;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompatibilityTransparentListKeepsItsOrderWithAndWithoutAnEffect(bool stable)
    {
        using var seam = EffectSeam(profile: true);
        StableTieOrder.OverrideForTests = stable;
        try
        {
            var world = new World();
            world.CreatePlayer(0x100, Array.Empty<SkillEntry>());

            List<float> Depths(bool withEffect)
            {
                var batcher = TestBatcher();
                var capture = new DepthCapture(batcher);
                batcher.Capture = capture;
                var faded = new DepthMarker(capture) { PriorityZ = 90, AlphaHue = 178 };
                var tree = new Static(world) { Graphic = 0x0E75, PriorityZ = 4, AlphaHue = byte.MaxValue };
                var effects = new List<GameObject>();
                if (withEffect) effects.Add(TestEffect(world: world));
                RenderLists.DrawWorldEffectsAndTransparency(batcher, effects, new() { faded, tree }, sbyte.MaxValue);
                return capture.Depths.Where((_, i) => capture.States[i].DepthBufferWriteEnable).ToList();
            }

            List<float> without = Depths(false), with = Depths(true);
            Assert.Equal(2, without.Count);

            if (stable) Assert.Equal(with, without);
            else Assert.NotEqual(with, without);
        }
        finally
        {
            StableTieOrder.OverrideForTests = null;
        }
    }
}
