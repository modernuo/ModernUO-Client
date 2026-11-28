#if CUO_DEVTOOLS
// TEMPORARY: checks clip overlay/context and projection against independent arithmetic.
// Controls: render_metadata, CUO_RENDER_CLIP_CHECK=1. Retire with the legacy cap fallback after acceptance.
using System;
using System.Diagnostics;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderClipCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_CLIP_CHECK") == "1";
    internal static bool? EnabledForTests;
    private static long _checks, _mismatches, _next;
    internal static long Mismatches => _mismatches;

    internal static bool MatchesAxis(in RenderWallFace face, in RenderPoint origin, int axis)
    {
        bool south=face.Start.Y+origin.Y==256 && face.End.Y+origin.Y==256;
        return axis==(south ? 1 : 2);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(in RenderFactResolver resolver, ushort original, ushort drawn, in ResolvedStaticClip actual)
    {
        if (!(EnabledForTests ?? On)) return;
        var rows = resolver.Metadata.Clips.Records;
        ClipVisualFacts a=default, b=default;
        static ClipVisualFacts Find(ReadOnlySpan<RenderClipRecord> rows, ushort graphic)
        {
            int lo=0,hi=rows.Length;
            int key=graphic*2;
            while(lo<hi)
            {
                int mid=lo+(hi-lo)/2;
                int candidate=rows[mid].Graphic*2+(int)rows[mid].Context;
                if(candidate<key)lo=mid+1;else hi=mid;
            }
            return lo<rows.Length && rows[lo].Graphic==graphic && rows[lo].Context==RenderContext.World ? rows[lo].Facts : default;
        }
        a=Find(rows, original); b=Find(rows, drawn);
        bool bad=false;
        for (uint bit=1;bit<=8;bit<<=1)
        {
            var field=(ClipVisualFields)bit;
            var expected=((b.Fields|b.ClearFields)&field)!=0?b:a;
            bool present=resolver.Enabled && expected.Has(field);
            bad |= actual.Facts.Has(field)!=present;
            if (!present) continue;
            bad |= field switch
            {
                ClipVisualFields.Profile=>actual.Facts.Profile!=expected.Profile,
                ClipVisualFields.Faces=>!ReferenceEquals(actual.Facts.Faces,expected.Faces),
                ClipVisualFields.Origin=>actual.Facts.Origin!=expected.Origin,
                ClipVisualFields.Cover=>actual.Facts.Cover!=expected.Cover,
                _=>false
            };
        }
        if (actual.HasFaces)
            for (int i=0;i<actual.FaceCount;i++)
            {
                var f=actual.Facts.Faces.Segments[i]; var origin=actual.Facts.Origin;
                int axis=actual.Face(i,out int lo,out int hi);
                double x1=(f.Start.X+origin.X-f.Start.Y-origin.Y)*22.0/256;
                double x2=(f.End.X+origin.X-f.End.Y-origin.Y)*22.0/256;
                bad |= !MatchesAxis(in f,in origin,axis);
                bad |= lo!=(int)Math.Floor(Math.Min(x1,x2)) || hi!=(int)Math.Ceiling(Math.Max(x1,x2));
            }
        _checks++;
        if (bad && ++_mismatches<=16) Log.Warn($"render-clip mismatch original={original:X4} drawn={drawn:X4} enabled={resolver.Enabled} fields={actual.Facts.Fields}");
        long now=Environment.TickCount64;
        if (now<_next) return;
        _next=now+5000;
        Log.Info($"render-clip enabled={resolver.Enabled} checks={_checks} mismatches={_mismatches}");
    }
}
#endif
