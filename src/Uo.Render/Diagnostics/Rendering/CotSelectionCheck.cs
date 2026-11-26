#if MUOC_DEVTOOLS
// Checks submission and visible selection independently of the old walk; MUOC_COT_GRADIENT_SHADER_CHECK.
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
    public static bool Visible(in SpriteInstance i, bool submitted, double cx, double cy, float zoom, int width, int height)
    {
        double x = (i.X - cx) * zoom + width * 0.5;
        double y = (i.Y - cy) * zoom + height * 0.5;
        return submitted && i.Width > 0 && i.Height > 0 && x < width && y < height
            && x + i.Width * zoom > 0 && y + i.Height * zoom > 0;
    }
    public static bool VisibleSelection(bool intrinsic, bool visible, byte probePasses, byte submittedPasses, out byte passes)
    {
        passes = visible ? (byte)(probePasses & submittedPasses) : (byte)0;
        return intrinsic && passes != 0;
    }
    public static byte ReferencePassMask(bool selected, bool gradient, bool disk, byte alpha, bool opacityOverride, bool spectral, bool circleEligible = false)
    {
        if (!selected || alpha == 0 && !gradient) return 0;
        if (spectral || opacityOverride || !gradient && alpha < 255) return 2;
        return (gradient || circleEligible) && disk ? (byte)3 : (byte)1;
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
