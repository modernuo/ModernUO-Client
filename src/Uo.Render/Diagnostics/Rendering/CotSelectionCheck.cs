#if CUO_DEVTOOLS
// Checks submission and visible selection independently of the old walk; CUO_COT_GRADIENT_SHADER_CHECK.
// TEMPORARY: remove with the CPU Gradient path and switch checker.
using System;
namespace Uo.Render;
public static class CotSelectionCheck
{
    public static bool Submitted(uint index, ReadOnlySpan<ChunkDraw> table, int instances)
    {
        for (int n = 0; n < table.Length; n++)
        {
            uint count = (n + 1 < table.Length ? table[n + 1].Prefix : (uint)instances) - table[n].Prefix;
            if (index >= table[n].First && index - table[n].First < count) return true;
        }
        return false;
    }
    // Keep this reference projection separate from WorldRenderer's cached camera and submission rectangle.
    private static double ReferenceCenter(double center, int viewport, float zoom)
    {
        double half = Math.Max(1, viewport) / 2.0;
        return (half - Math.Round(half - center * zoom)) / zoom;
    }

    public readonly struct ReferenceBounds
    {
        public readonly double Left, Top, Right, Bottom, CenterX, CenterY;
        public readonly int CircleLeft, CircleTop, CircleRight, CircleBottom;
        public readonly bool Visible, SubmissionRectangle;

        public ReferenceBounds(double x, double y, int width, int height, in WorldCamera camera, in FrameUniforms uniforms)
        {
            CenterX = ReferenceCenter(camera.CenterX, camera.ViewportWidth, camera.Zoom);
            CenterY = ReferenceCenter(camera.CenterY, camera.ViewportHeight, camera.Zoom);
            double ox = camera.ViewportX + Math.Max(1, camera.ViewportWidth) / 2.0;
            double oy = camera.ViewportY + Math.Max(1, camera.ViewportHeight) / 2.0;
            Left = ox + (x - CenterX) * camera.Zoom;
            Top = oy + (y - CenterY) * camera.Zoom;
            Right = Left + width * camera.Zoom;
            Bottom = Top + height * camera.Zoom;
            Visible = width > 0 && height > 0
                && CoversPixel(Left - camera.ViewportX, Right - camera.ViewportX, camera.ViewportWidth)
                && CoversPixel(Top - camera.ViewportY, Bottom - camera.ViewportY, camera.ViewportHeight);
            double circleX = CenterX + (uniforms.CotCenterX - ox) / camera.Zoom;
            double circleY = CenterY + (uniforms.CotCenterY - oy) / camera.Zoom;
            double radius = uniforms.CotRadius / camera.Zoom;
            CircleLeft = (int)Math.Floor(circleX - radius) - 1;
            CircleTop = (int)Math.Floor(circleY - radius) - 1;
            CircleRight = (int)Math.Ceiling(circleX + radius) + 1;
            CircleBottom = (int)Math.Ceiling(circleY + radius) + 1;
            SubmissionRectangle = uniforms.CotRadius > 0 && x <= CircleRight && x + width >= CircleLeft
                && y <= CircleBottom && y + height >= CircleTop;
        }
    }

    // Old centre fading and GPU opacity have different histories, even for the same admitted geometry.
    public struct OpacityHistory
    {
        public byte OldAlpha, FadeAlpha, Opacity;
        private byte _scalar;
        private bool _shader, _hidden, _eligible;

        public void Advance(byte target, bool step, bool snap, int delta, bool hidden, bool candidate, bool shader, byte scalar, bool refresh = false, bool seedHidden = true)
        {
            if (seedHidden && _shader && !_hidden && hidden && _eligible) FadeAlpha = _scalar;
            if (refresh && !hidden) FadeAlpha = target;
            if (step)
            {
                OldAlpha = Fade(OldAlpha, target, snap, delta);
                FadeAlpha = Fade(FadeAlpha, target, snap, delta);
            }
            if (candidate) OldAlpha = scalar;
            if (candidate && !shader) FadeAlpha = scalar;
            Opacity = candidate && shader ? (byte)255 : FadeAlpha;
            _scalar = scalar;
            _shader = shader;
            _hidden = hidden;
            _eligible = candidate;
        }

        public void FadeFoliage(byte target, bool snap, int delta, bool shaderEligible)
        {
            OldAlpha = Fade(OldAlpha, target, snap, delta);
            FadeAlpha = Fade(FadeAlpha, target, snap, delta);
            Opacity = shaderEligible ? (byte)255 : FadeAlpha;
        }

        private static byte Fade(byte alpha, byte target, bool snap, int delta)
            => snap ? target : alpha < target ? (byte)Math.Min(target, alpha + delta) : (byte)Math.Max(target, alpha - delta);
    }

    public static bool ReferenceOpaqueSprite(byte opacity, bool spectral, bool tree, bool foliage, bool transparent)
        => opacity == 255 && !spectral && (tree || foliage || !transparent);

    public static bool Visible(in SpriteInstance i, bool submitted, double cx, double cy, float zoom, int width, int height)
    {
        double x = (i.X - ReferenceCenter(cx, width, zoom)) * zoom + width * 0.5;
        double y = (i.Y - ReferenceCenter(cy, height, zoom)) * zoom + height * 0.5;
        return submitted && i.Width > 0 && i.Height > 0
            && CoversPixel(x, x + i.Width * zoom, width) && CoversPixel(y, y + i.Height * zoom, height);
    }

    // The world target is single-sampled. A continuous intersection smaller than half a pixel
    // at its edge can cover no fragment. Honour the rasterizer's inclusive start/exclusive end.
    private static bool CoversPixel(double start, double end, int extent)
    {
        double first = Math.Max(0, Math.Ceiling(start - 0.5));
        return first < extent && first + 0.5 < end;
    }
    public static bool VisibleSelection(bool intrinsic, bool visible, byte probePasses, byte submittedPasses, out byte passes)
    {
        passes = visible ? (byte)(probePasses & submittedPasses) : (byte)0;
        return intrinsic && passes != 0;
    }
    public static byte ReferencePassMask(bool selected, bool gradient, bool submissionRectangle, byte alpha, bool opacityOverride, bool spectral, bool circleEligible = false, bool translucentSubmission = false)
    {
        if (!selected || alpha == 0 && !gradient) return 0;
        if (spectral || opacityOverride || !gradient && alpha < 255) return 2;
        // The bake's ordinary translucent list remains submitted after shader opacity normalization,
        // even when its geometry misses the conservative circle rectangle.
        return (gradient || circleEligible) && (submissionRectangle || translucentSubmission) ? (byte)3 : (byte)1;
    }
    public sealed class Counts
    {
        public int Missing, Extra, Pass, Fragment;
        private int _missingLogs, _extraLogs, _passLogs, _fragmentLogs;
        public void Observe(bool expected, bool actual, byte expectedPass, byte actualPass, bool fragmentFailure)
        {
            if (expected && !actual) Missing++;
            if (actual && !expected) Extra++;
            if (expectedPass != actualPass) Pass++;
            if (fragmentFailure) Fragment++;
        }
        public bool TakeMissingLog() => _missingLogs++ < 20;
        public bool TakeExtraLog() => _extraLogs++ < 20;
        public bool TakePassLog() => _passLogs++ < 20;
        public bool TakeFragmentLog() => _fragmentLogs++ < 20;
        public void Reset() => Missing = Extra = Pass = Fragment = _missingLogs = _extraLogs = _passLogs = _fragmentLogs = 0;
    }
}
#endif
