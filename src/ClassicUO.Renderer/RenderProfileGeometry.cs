using Microsoft.Xna.Framework;
using Uo.Pack;

namespace ClassicUO.Renderer;

/// <summary>Metadata coordinates enter draw space here, before either renderer or picking consumes them.</summary>
public static class RenderProfileGeometry
{
    public static RenderPoint Point(RenderPoint point, int width, bool mirrored, int left, int top)
    {
        if (mirrored) point = point.ReflectPixel(width);
        return new RenderPoint(checked(left + point.X), checked(top + point.Y));
    }

    public static RenderSlice Slice(RenderSlice slice, int width, bool mirrored) => mirrored ? slice.Reflect(width) : slice;
    public static RenderPoint Footprint(RenderPoint point, bool mirrored) => mirrored ? point.ReflectMap() : point;

    public static RenderPoint TopLeft(in AnimFrameEntry frame, RenderPoint origin, bool flip, in PoseVisualFacts facts)
    {
        int width = frame.Sprite.OrigW;
        if ((facts.Fields & PoseVisualFields.Ground) != 0)
        {
            var ground = Point(facts.Ground, width, (facts.Mirrored & PoseVisualFields.Ground) != 0, 0, 0);
            return new RenderPoint(checked(origin.X - ground.X), checked(origin.Y - ground.Y));
        }
        return new RenderPoint(checked(origin.X - (flip ? width - frame.CenterX : frame.CenterX)),
            checked(origin.Y - frame.Sprite.OrigH - frame.CenterY));
    }

    public static RenderPoint RiderOrigin(in AnimFrameEntry mount, RenderPoint ground, bool flip, in PoseVisualFacts facts, int offset)
    {
        if ((facts.Fields & PoseVisualFields.RiderSeat) == 0) return new RenderPoint(ground.X, checked(ground.Y + offset));
        var top = TopLeft(in mount, ground, flip, in facts);
        return Point(facts.RiderSeat, mount.Sprite.OrigW, (facts.Mirrored & PoseVisualFields.RiderSeat) != 0, top.X, top.Y);
    }

    /// <summary>Authored rectangles are in logical direction space; sampling still names canonical unflipped texels.</summary>
    public static RenderSlice SourceSlice(RenderSlice slice, int width, bool reusedMirror, bool flip) =>
        Slice(slice, width, reusedMirror != flip);

    public static float DepthAdd(in RenderSlice slice) => (slice.DepthOffset100 + slice.HeightZ) / 100f;

    public static Rectangle VisibleBounds(in SpriteEntry sprite, int left, int top, bool flip, int srcX, int srcY, int srcW, int srcH)
    {
        int x0 = System.Math.Max(srcX, sprite.TrimX), x1 = System.Math.Min(srcX + srcW, sprite.TrimX + sprite.W);
        int y0 = System.Math.Max(srcY, sprite.TrimY), y1 = System.Math.Min(srcY + srcH, sprite.TrimY + sprite.H);
        return x1 <= x0 || y1 <= y0 ? Rectangle.Empty :
            new Rectangle(left + (flip ? sprite.OrigW - x1 : x0), top + y0, x1 - x0, y1 - y0);
    }

    public static RenderPoint Pixel(int width, bool flip, int left, int top, RenderPoint mouse) =>
        new(flip ? width - 1 - (mouse.X - left) : mouse.X - left, mouse.Y - top);

    public static bool TrySeatedPixel(int width, int height, int left, int top, bool flip, Vector3 mod,
        int section, RenderPoint mouse, out RenderPoint pixel)
    {
        float waist = height * mod.X, knees = height * mod.Y, bottom = height * mod.Z;
        float a, b, c, d, shiftTop, shiftBottom;
        float shift = flip ? -8 : 8;
        switch (section)
        {
            case 0: a = c = 0; b = d = waist; shiftTop = shiftBottom = shift; break;
            case 1: a = c = waist; b = waist + (height - waist) * mod.Y; d = knees; shiftTop = shift; shiftBottom = 0; break;
            default: a = c = knees; b = knees + (height - knees) * mod.Z; d = bottom; shiftTop = shiftBottom = 0; break;
        }
        pixel = default;
        float row = mouse.Y + .5f - top;
        if (b <= a || d <= c || row < c || row >= d) return false;
        float fraction = (row - c) / (d - c);
        int x = (int)System.MathF.Floor(mouse.X + .5f - left - shiftTop - (shiftBottom - shiftTop) * fraction);
        if (x < 0 || x >= width) return false;
        pixel = new RenderPoint(flip ? width - 1 - x : x, (int)System.MathF.Floor(a + fraction * (b - a)));
        return true;
    }
}
