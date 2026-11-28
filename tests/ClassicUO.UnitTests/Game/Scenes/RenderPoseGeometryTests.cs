using System;
using ClassicUO.Renderer;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public class RenderPoseGeometryTests
{
    [Theory]
    [InlineData(false, 103)]
    [InlineData(true, 101)]
    public void Odd_width_pixel_centers_reflect_before_translation(bool mirrored, int expected)
    {
        var type = typeof(RenderGeometry).Assembly.GetType("ClassicUO.Renderer.RenderProfileGeometry");
        Assert.NotNull(type);
        var method = type.GetMethod("Point");
        Assert.NotNull(method);
        var point = (RenderPoint)method.Invoke(null, new object[] { new RenderPoint(3, 7), 5, mirrored, 100, 200 });
        Assert.Equal(new RenderPoint(expected, 207), point);
    }

    [Fact]
    public void Height_uses_UO_priority_Z_without_changing_pixel_regions()
    {
        var slice = new RenderSlice(0, 0, 5, 4, -125, 7);
        Assert.Equal(-1.18f, RenderProfileGeometry.DepthAdd(in slice));
        Assert.Equal(4, slice.Bottom);
    }

    [Fact]
    public void Half_open_regions_and_map_axes_have_distinct_mirror_rules()
    {
        var type = typeof(RenderGeometry).Assembly.GetType("ClassicUO.Renderer.RenderProfileGeometry");
        Assert.NotNull(type);
        var slice = new RenderSlice(0, 2, 2, 9, -125, 7);
        var reflected = (RenderSlice)type.GetMethod("Slice").Invoke(null, new object[] { slice, 5, true });
        Assert.Equal(new RenderSlice(3, 2, 5, 9, -125, 7), reflected);
        Assert.Equal(new RenderPoint(17, -256), (RenderPoint)type.GetMethod("Footprint").Invoke(null,
            new object[] { new RenderPoint(-256, 17), true }));
    }
}

public class RenderPoseSeatedPickingTests
{
    [Theory]
    [InlineData(false, 108, 0)]
    [InlineData(true, 92, 4)]
    public void Seated_upper_section_inverts_the_eight_pixel_shift(bool flip, int mouseX, int expectedX)
    {
        var type = typeof(RenderGeometry).Assembly.GetType("ClassicUO.Renderer.RenderProfileGeometry");
        Assert.NotNull(type);
        var method = type.GetMethod("TrySeatedPixel");
        Assert.NotNull(method);
        object[] args = { 5, 100, 100, 200, flip, new Microsoft.Xna.Framework.Vector3(.35f, .6f, .94f), 0,
            new RenderPoint(mouseX, 200), default(RenderPoint) };
        Assert.True((bool)method.Invoke(null, args));
        Assert.Equal(new RenderPoint(expectedX, 0), (RenderPoint)args[8]);
    }
}
