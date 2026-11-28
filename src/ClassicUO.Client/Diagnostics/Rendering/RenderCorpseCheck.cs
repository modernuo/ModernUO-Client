#if CUO_DEVTOOLS
// TEMPORARY: corpse geometry migration; render_metadata / CUO_RENDER_CORPSE_CHECK=1.
// Retire with the fallback corpse strips after the switch's acceptance period.
using System;
using System.Diagnostics;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Utility.Logging;
using Uo.Buffers;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderCorpseCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_CORPSE_CHECK") == "1";
    private static DynamicSprite[] _records = Array.Empty<DynamicSprite>();
    private static int _count;
    private static long _checks, _mismatches, _nextReport;

    [Conditional("CUO_DEVTOOLS")]
    internal static void Begin()
    {
        if (On) _count = 0;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Record(in DynamicSprite sprite)
    {
        if (!On) return;
        if (_count == _records.Length)
        {
            var next = BufferPool.RentShared<DynamicSprite>(Math.Max(8, _count * 2));
            _records.AsSpan(0, _count).CopyTo(next);
            if (_records.Length != 0) BufferPool.ReturnShared(_records);
            _records = next;
        }
        _records[_count++] = sprite;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void End(uint serial, RenderFactResolver resolver, PoseKey key, AnimFrameEntry frame,
        RenderPoint origin, bool flip, float depth)
    {
        if (!On) return;
        _checks++;
        bool matches = MatchRecords(resolver, key, frame, origin, flip, depth, _records.AsSpan(0, _count));
        if (!matches && ++_mismatches <= 8)
            Log.Warn($"[render-corpse] serial=0x{serial:X8} enabled={resolver.Enabled} key={key} actual={_count} reference mismatch");
        long now = Environment.TickCount64;
        if (now >= _nextReport)
        {
            _nextReport = now + 10000;
            Log.Info($"[render-corpse] enabled={resolver.Enabled} checks={_checks} mismatches={_mismatches}");
        }
    }

    internal static bool Matches(RenderFactResolver resolver, PoseKey key, AnimFrameEntry frame,
        RenderPoint origin, bool flip, float depth, DynamicSprite[] actual) =>
        MatchRecords(resolver, key, frame, origin, flip, depth, actual);

    // Reference arithmetic deliberately does not call RenderProfileGeometry or the extractor.
    private static bool MatchRecords(RenderFactResolver resolver, PoseKey key, AnimFrameEntry frame,
        RenderPoint origin, bool flip, float depth, ReadOnlySpan<DynamicSprite> actual)
    {
        if (key.Pose != PoseKind.Corpse) return false;
        var facts = resolver.ResolvePose(in key).Facts;
        if ((facts.Fields & PoseVisualFields.Invisible) != 0 && facts.Invisible) return actual.IsEmpty;
        int width = frame.Sprite.OrigW, height = frame.Sprite.OrigH;
        bool ground = (facts.Fields & PoseVisualFields.Ground) != 0;
        int gx = (facts.Mirrored & PoseVisualFields.Ground) != 0 ? width - 1 - facts.Ground.X : facts.Ground.X;
        int x = origin.X - (ground ? gx : flip ? width - frame.CenterX : frame.CenterX);
        int y = origin.Y - (ground ? facts.Ground.Y : height + frame.CenterY);
        var profile = (facts.Fields & PoseVisualFields.SliceProfile) != 0 ? resolver.Metadata.Poses.Profiles.Find(facts.SliceProfile) : null;
        int value = Math.Max(1, height + frame.CenterY);
        int count = profile != null ? profile.Slices.Length : Math.Max(height / value + 1, 2);
        if (count != actual.Length) return false;
        for (int i = 0; i < count; i++)
        {
            int sx = 0, sy = i == 0 ? 0 : height, sw = 0, sh = 0;
            float add = i * 2;
            if (profile != null)
            {
                var slice = profile.Slices[i];
                bool reflect = ((facts.Mirrored & PoseVisualFields.SliceProfile) != 0) != flip;
                sx = reflect ? width - slice.Right : slice.Left;
                sy = slice.Top; sw = slice.Right - slice.Left; sh = slice.Bottom - slice.Top;
                add = (slice.DepthOffset100 + slice.HeightZ) / 100f;
            }
            else if (i == 0) sh = Math.Min(value, height);
            else if (i == 1) { sy = Math.Min(value, height); sh = height - sy; }
            ref readonly var a = ref actual[i];
            if (a.X != x || a.Y != y + sy || a.SrcX != sx || a.SrcW != sw || a.SrcY != sy || a.SrcH != sh ||
                a.Depth != depth + 1f + add || a.Flipped != flip || a.Group != key.Action ||
                a.Frame != key.Frame || a.Dir != AnimConst.MapDirection(key.Direction).Stored) return false;
        }
        return true;
    }
}
#endif
