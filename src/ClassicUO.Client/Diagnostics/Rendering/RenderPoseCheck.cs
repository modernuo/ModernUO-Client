#if CUO_DEVTOOLS
// TEMPORARY: render_metadata migration oracle. Retire with the baseline strip path after acceptance.
using System;
using System.Diagnostics;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Uo.Buffers;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderPoseCheck
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_POSE_CHECK") == "1";
    private static DynamicSprite[] _actual = Array.Empty<DynamicSprite>();
    private static int _count, _expected;
    private static long _checks, _mismatches, _nextReport;
    private static bool _bad, _active, _bodySeatAuthored;
    private static int _chairGraphic = -1;

    [Conditional("CUO_DEVTOOLS")]
    internal static void SeatContext(int graphic)
    {
        if (On) _chairGraphic = graphic;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void BeginLayer(bool measure)
    {
        _active = On && !measure;
        if (!_active) return;
        _count = _expected = 0;
        _bad = false;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Record(in DynamicSprite sprite)
    {
        if (!_active) return;
        if (_count == _actual.Length)
        {
            var next = BufferPool.RentShared<DynamicSprite>(Math.Max(64, _count * 2));
            _actual.AsSpan(0, _count).CopyTo(next);
            if (_actual.Length != 0) BufferPool.ReturnShared(_actual);
            _actual = next;
        }
        _actual[_count++] = sprite;
    }

    private static bool Same(in DynamicSprite a, in DynamicSprite b) => a.X == b.X && a.Y == b.Y && a.SrcX == b.SrcX && a.SrcW == b.SrcW &&
        a.SrcY == b.SrcY && a.SrcH == b.SrcH && a.Depth == b.Depth && a.Flags == b.Flags && a.Rank == b.Rank &&
        ((int)a.Hue.Y == ShaderHueTranslator.SHADER_SHADOW) == ((int)b.Hue.Y == ShaderHueTranslator.SHADER_SHADOW) &&
        a.Body == b.Body && a.Group == b.Group && a.Dir == b.Dir && a.Frame == b.Frame && a.Id == b.Id;

    internal static bool Matches(DynamicSprite[] expected, DynamicSprite[] actual)
    {
        if (expected.Length != actual.Length) return false;
        for (int i = 0; i < expected.Length; i++) if (!Same(in expected[i], in actual[i])) return false;
        return true;
    }

    private static void Expect(DynamicSprite record)
    {
        if (_expected >= _count || !Same(in record, in _actual[_expected])) _bad = true;
        _expected++;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void EndLayer(AnimationsLoader anims, in RenderFactResolver resolver, ushort body, byte group, byte dir,
        byte frame, bool equip, bool shadow, int originX, int originY, bool flip, float depth, int offset, bool seated,
        byte facing, PoseKind kind, int anchorY, bool band, bool submerged, bool walls, ILegacySpriteSource atlas)
    {
        if (!_active || shadow) return; // Source parity has its own frozen sampling oracle.
        if (MobileSpriteExtract.TryGetFrames(anims, body, group, dir, equip, false, out uint first, out int count, out _))
        {
            frame = (byte)Math.Min(frame, count - 1);
            uint index = first + frame;
            ref readonly var fe = ref anims.PackFrames[index];
            int w = fe.Sprite.OrigW, h = fe.Sprite.OrigH;
            var key = new PoseKey(anims.ResolveBody(body, false, out _), group, (byte)(facing & 7), kind, frame);
            var facts = resolver.ResolvePose(in key).Facts;
            if (!equip) _bodySeatAuthored = seated && ((facts.Fields & PoseVisualFields.LandmarkProfile) != 0 ||
                _chairGraphic is >= 0 and <= ushort.MaxValue && resolver.ResolveStatic((ushort)_chairGraphic, (ushort)_chairGraphic, default).Facts.Has(StaticVisualFields.Chair));
            bool ready = w != 0 && h != 0 && !((facts.Fields & PoseVisualFields.Invisible) != 0 && facts.Invisible);
            if (ready && atlas != null)
            {
                var frames = atlas.Frames(body, group, dir, equip, false);
                ready = frame < frames.Length && frames[frame].Texture != null;
            }
            if (ready)
            {
                // Independent reference arithmetic: never call RenderProfileGeometry or MobilePose here.
                int gx = facts.Ground.X;
                if ((facts.Mirrored & PoseVisualFields.Ground) != 0) gx = w - 1 - gx;
                int x = originX - ((facts.Fields & PoseVisualFields.Ground) != 0 ? gx : flip ? w - fe.CenterX : fe.CenterX);
                int y = originY - ((facts.Fields & PoseVisualFields.Ground) != 0 ? facts.Ground.Y : h + fe.CenterY);
                var record = new DynamicSprite { Body = body, Group = group, Dir = dir, Frame = frame, Id = index, Rank = 7,
                    Flags = (flip ? DynamicSpriteFlags.Flip : 0) | (equip ? DynamicSpriteFlags.Equip : 0), X = x };
                if (walls) CheckCoverage(x, y, w, h, seated);
                else if (seated)
                {
                    record.Y = y; record.SrcH = h; record.Flags |= DynamicSpriteFlags.Sitted; record.Depth = depth + 1;
                    if (_bodySeatAuthored || (facts.Fields & PoseVisualFields.LandmarkProfile) != 0) record.Flags |= DynamicSpriteFlags.AuthoredSeat;
                    Expect(record);
                }
                else if ((facts.Fields & PoseVisualFields.SliceProfile) != 0)
                {
                    foreach (var slice in resolver.Metadata.Poses.Profiles.Find(facts.SliceProfile).Slices)
                    {
                        bool reflect = ((facts.Mirrored & PoseVisualFields.SliceProfile) != 0) != flip;
                        record.SrcX = reflect ? w - slice.Right : slice.Left;
                        record.SrcW = slice.Right - slice.Left;
                        record.Y = y + slice.Top; record.SrcY = slice.Top; record.SrcH = slice.Bottom - slice.Top;
                        record.Depth = depth + 1f + (submerged ? 0 : (slice.DepthOffset100 + slice.HeightZ) / 100f);
                        Expect(record);
                    }
                }
                else
                {
                    Span<(int Y, int H)> strips = stackalloc (int, int)[512];
                    int n = AnimationRules.Strips(h, fe.CenterY, offset, strips);
                    for (int i = 0; i < n; i++)
                    {
                        int top = strips[i].Y, height = strips[i].H;
                        if (height <= 0) continue;
                        int near = band && i != 0 && !submerged ? Math.Clamp(anchorY + 25 - y - top, 0, height) : 0;
                        if (near > 0) { record.Y = y + top; record.SrcY = top; record.SrcH = near; record.Depth = depth + 1f + .75f; Expect(record); }
                        if (height > near) { record.Y = y + top + near; record.SrcY = top + near; record.SrcH = height - near; record.Depth = depth + 1f + (submerged ? 0 : i * 2); Expect(record); }
                    }
                }
            }
        }
        _bad |= _expected != _count;
        _checks++;
        if (_bad && ++_mismatches <= 20) Log.Warn($"[render-pose-check] mismatch switch={resolver.Enabled} body={body} action={group} facing={facing} frame={frame} records={_count}/{_expected}");
        long now = Environment.TickCount64;
        if (now >= _nextReport) { _nextReport = now + 5000; Log.Info($"[render-pose-check] summary switch={Settings.GlobalSettings?.RenderMetadata ?? false} checks={_checks} mismatches={_mismatches}"); }
    }

    // Wall rules may split rows and cap depths. Check geometry conservation without imposing a new wall policy.
    private static void CheckCoverage(int x, int y, int width, int height, bool seated)
    {
        if (seated) { _expected = _count; return; }
        long area = 0;
        for (int i = 0; i < _count; i++)
        {
            ref readonly var a = ref _actual[i];
            int w = a.SrcW == 0 ? width : a.SrcW;
            _bad |= a.X != x || a.Y != y + a.SrcY || a.SrcX < 0 || a.SrcX + w > width || a.SrcY < 0 || a.SrcY + a.SrcH > height;
            area += (long)w * a.SrcH;
            for (int j = 0; j < i; j++)
            {
                ref readonly var b = ref _actual[j];
                int bw = b.SrcW == 0 ? width : b.SrcW;
                _bad |= a.SrcX < b.SrcX + bw && b.SrcX < a.SrcX + w && a.SrcY < b.SrcY + b.SrcH && b.SrcY < a.SrcY + a.SrcH;
            }
        }
        _bad |= area != (long)width * height;
        _expected = _count;
    }
}
#endif
