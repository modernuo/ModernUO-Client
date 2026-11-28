using Microsoft.Xna.Framework;
using Uo.Pack;

namespace ClassicUO.Renderer;

/// <summary>Metadata coordinates enter draw space here, before either renderer or picking consumes them.</summary>
public static class RenderProfileGeometry
{
    public static bool EnclosureContains(in RenderEnclosureRegion region, int x256, int y256, int z)
        => x256 >= region.Left && x256 < region.Right && y256 >= region.Top && y256 < region.Bottom &&
            z >= region.MinZ && z < region.MaxZ;

    public static bool EnclosureFaceOverlaps(in RenderEnclosureRegion region, int x256, int y256, int z)
        => z >= region.MinZ && z < region.MaxZ && (long)x256 - y256 > (long)region.Left - region.Bottom &&
            (long)x256 - y256 < (long)region.Right - region.Top;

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

    public static bool CastsClassicShadow(StaticShadowCaster policy, bool canonical) => policy switch
    {
        StaticShadowCaster.Never => false,
        StaticShadowCaster.ClassicSilhouette => true,
        _ => canonical
    };

    // An independent pivot for the unprojected silhouette. Projection and source sampling remain engine policy.
    public static RenderPoint ShadowTopLeft(in AnimFrameEntry frame, RenderPoint anchor, bool flip, in PoseVisualFacts facts)
    {
        if ((facts.Fields & PoseVisualFields.ShadowOrigin) == 0) return TopLeft(in frame, anchor, flip, in facts);
        var pivot = Point(facts.ShadowOrigin, frame.Sprite.OrigW, (facts.Mirrored & PoseVisualFields.ShadowOrigin) != 0, 0, 0);
        return new RenderPoint(checked(anchor.X - pivot.X), checked(anchor.Y - pivot.Y));
    }

    public static RenderPoint StaticShadowTopLeft(RenderPoint tile, int width, int height, in StaticVisualFacts facts) =>
        facts.Has(StaticVisualFields.ShadowOrigin)
            ? new RenderPoint(checked(tile.X + 22 - facts.ShadowOrigin.X), checked(tile.Y + 44 - facts.ShadowOrigin.Y))
            : new RenderPoint(checked(tile.X + 22 - (width >> 1)), checked(tile.Y + 44 - height));

    public static Rectangle StaticShadowBounds(RenderPoint tile, int width, int height, in StaticVisualFacts facts)
    {
        var top = StaticShadowTopLeft(tile, width, height, in facts);
        // Conservative integer envelope of the existing half-height quad, including its -10 translation.
        return new Rectangle(top.X, top.Y + height / 2 - 10, width + (height + 1) / 2, (height + 1) / 2);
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

    /// <summary>Place the untrimmed effect, rotate about its independent pivot, then align contact at arrival.</summary>
    public static RenderPoint EffectTopLeft(RenderPoint anchor, int width, int height, float rotation,
        in StaticVisualFacts facts, float contactWeight = 0, RenderPoint? canonicalOrigin = null)
    {
        var origin = facts.Has(StaticVisualFields.EffectOrigin) ? new RenderPoint(facts.EffectOrigin.X, facts.EffectOrigin.Y) : (canonicalOrigin ?? new RenderPoint(width >> 1, height - 22));
        if ((facts.Fields & (StaticVisualFields.EffectOrigin | StaticVisualFields.EffectPivot | StaticVisualFields.ContactAlignment)) == 0)
            return new RenderPoint(checked(anchor.X - origin.X), checked(anchor.Y - origin.Y));
        var pivot = facts.Has(StaticVisualFields.EffectPivot) ? facts.EffectPivot : default;
        float sn = System.MathF.Sin(rotation), cs = System.MathF.Cos(rotation);
        float px = facts.Has(StaticVisualFields.EffectPivot) ? pivot.X + .5f : 0;
        float py = facts.Has(StaticVisualFields.EffectPivot) ? pivot.Y + .5f : 0;
        float dx = -origin.X + px - (cs * px - sn * py);
        float dy = -origin.Y + py - (sn * px + cs * py);
        if (facts.Has(StaticVisualFields.ContactAlignment) && contactWeight > 0)
        {
            var contact = facts.ContactAlignment;
            float t = System.Math.Clamp(contactWeight, 0, 1);
            dx -= t * (dx + cs * (contact.X + .5f) - sn * (contact.Y + .5f) - .5f);
            dy -= t * (dy + sn * (contact.X + .5f) + cs * (contact.Y + .5f) - .5f);
        }
        return new RenderPoint(checked(anchor.X + (int)System.MathF.Round(dx)), checked(anchor.Y + (int)System.MathF.Round(dy)));
    }

    public static RenderPoint EffectTrimTopLeft(in SpriteEntry sprite, RenderPoint top, float rotation)
    {
        float sin = System.MathF.Sin(rotation), cos = System.MathF.Cos(rotation);
        return new RenderPoint(top.X + (int)System.MathF.Round(cos * sprite.TrimX - sin * sprite.TrimY),
            top.Y + (int)System.MathF.Round(sin * sprite.TrimX + cos * sprite.TrimY));
    }

    public static Rectangle EffectVisibleBounds(in SpriteEntry sprite, RenderPoint top, float rotation)
    {
        if (!sprite.Present) return Rectangle.Empty;
        var trim = EffectTrimTopLeft(in sprite, top, rotation);
        float sin = System.MathF.Sin(rotation), cos = System.MathF.Cos(rotation);
        float ax = cos * sprite.W, ay = sin * sprite.W, bx = -sin * sprite.H, by = cos * sprite.H;
        int left = (int)System.MathF.Floor(System.MathF.Min(System.MathF.Min(0, ax), System.MathF.Min(bx, ax + bx)));
        int right = (int)System.MathF.Ceiling(System.MathF.Max(System.MathF.Max(0, ax), System.MathF.Max(bx, ax + bx)));
        int y0 = (int)System.MathF.Floor(System.MathF.Min(System.MathF.Min(0, ay), System.MathF.Min(by, ay + by)));
        int y1 = (int)System.MathF.Ceiling(System.MathF.Max(System.MathF.Max(0, ay), System.MathF.Max(by, ay + by)));
        return new Rectangle(trim.X + left, trim.Y + y0, right - left, y1 - y0);
    }

    /// <summary>Forward mapping of the existing seated sections, in logical draw-space pixels.</summary>
    public static RenderPoint SeatedPoint(RenderPoint point, int height, bool flip, Vector3 mod)
    {
        float waist = height * mod.X, knees = height * mod.Y, feet = height * mod.Z;
        float y = point.Y + .5f;
        float shift = flip ? -8 : 8;
        // Later sections overwrite earlier source coverage in the original deformation.
        if (mod.Z > 0 && y >= knees && y < knees + (height - knees) * mod.Z)
            y = knees + (y - knees) * (feet - knees) / ((height - knees) * mod.Z);
        else if (mod.Y > 0 && y >= waist && y < waist + (height - waist) * mod.Y)
        {
            float t = (y - waist) / ((height - waist) * mod.Y);
            y = waist + t * (knees - waist);
            shift *= 1 - t;
        }
        else if (y < waist) { }
        else return point;
        if (point.Y + .5f >= knees) shift = 0;
        return new RenderPoint((int)System.MathF.Floor(point.X + .5f + shift), (int)System.MathF.Floor(y));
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
