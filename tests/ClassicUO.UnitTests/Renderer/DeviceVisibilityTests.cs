// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System.Reflection;
using System.Runtime.CompilerServices;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public sealed class DeviceVisibilityTests
{
    private static void Set(object target, string name, object value) => target.GetType().GetField(name,
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(target, value);

    [Fact]
    public void BakedVisibilityUsesActualDrawRangesAndExcludesTheDynamicRange()
    {
        var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        Set(world, "_table", new ChunkDraw[] { new() { First = 10, Prefix = 0 }, new() { First = 100, Prefix = 3 }, new() { First = 200, Prefix = 5 } });
        Set(world, "_chunkCount", 2);
        Set(world, "_instances", 5);
        Assert.True(world.DeviceBakedInstanceVisible(10));
        Assert.True(world.DeviceBakedInstanceVisible(12));
        Assert.True(world.DeviceBakedInstanceVisible(100));
        Assert.True(world.DeviceBakedInstanceVisible(101));
        Assert.False(world.DeviceBakedInstanceVisible(9));
        Assert.False(world.DeviceBakedInstanceVisible(13));
        Assert.False(world.DeviceBakedInstanceVisible(102));
        Assert.False(world.DeviceBakedInstanceVisible(200));
    }

    [Theory]
    [InlineData(99, 99, 2, 2, true)]
    [InlineData(100, 50, 2, 2, false)]
    [InlineData(50, 100, 2, 2, false)]
    [InlineData(-2, 50, 2, 2, false)]
    [InlineData(-1, 50, 2, 2, true)]
    [InlineData(50, 50, 0, 2, false)]
    public void BodyMustActuallyIntersectTheCameraView(int x, int y, int width, int height, bool expected)
    {
        var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        Set(world, "_view", new RectI(0, 0, 100, 100));
        var instance = new SpriteInstance { X = x, Y = y, Whf = SpriteInstance.PackWhf(width, height, 0) };
        Assert.Equal(expected, world.DeviceIntersectsView(instance));
    }
}
#endif
