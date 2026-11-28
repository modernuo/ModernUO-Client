using System;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using Uo.Pack;

namespace ClassicUO.Game.Scenes;

internal readonly record struct ResolvedStaticClip(ClipVisualFacts Facts, RenderProfile Profile)
{
    public bool HasFaces => Facts.Has(ClipVisualFields.Faces);
    public bool Authored => Facts.Fields != 0;
    public int MinZ => Facts.Has(ClipVisualFields.Cover) ? Facts.Cover.MinZ : 0;
    public int MaxZ(int height) => Facts.Has(ClipVisualFields.Cover) ? Facts.Cover.MaxZ : height;
    public int FaceCount => Facts.Faces?.Segments.Length ?? 0;
    public int Face(int index, out int lo, out int hi)
    {
        var face = Facts.Faces.Segments[index];
        var a = face.Start; var b = face.End;
        int origin = Facts.Origin.X - Facts.Origin.Y;
        lo = Floor22(Math.Min(a.X-a.Y,b.X-b.Y)+origin);
        hi = Ceil22(Math.Max(a.X-a.Y,b.X-b.Y)+origin);
        return a.Y + Facts.Origin.Y == 256 && b.Y + Facts.Origin.Y == 256 ? 1 : 2;
    }
    public void Footprint(out int lo, out int hi)
    {
        int min = -256, max = 256;
        if (Profile != null)
        {
            min = int.MaxValue; max = int.MinValue;
            foreach (var p in Profile.Footprint) { min = Math.Min(min,p.X-p.Y); max = Math.Max(max,p.X-p.Y); }
        }
        int origin = Facts.Origin.X-Facts.Origin.Y;
        lo = Floor22(min+origin); hi = Ceil22(max+origin);
    }
    internal static int Floor22(int value) => (int)Math.Floor(value * (22.0/256));
    internal static int Ceil22(int value) => (int)Math.Ceiling(value * (22.0/256));
}

/// <summary>Visual-only map geometry consumed before either backend's key encoding.</summary>
internal static class StaticClipResolver
{
    internal static RenderFactResolver? ResolverForTests;
    internal static RenderFactResolver Current => ResolverForTests ?? RenderFactResolver.Current;
    internal static bool Enabled => Current.Enabled && !Current.Metadata.Clips.Records.IsEmpty;
    internal static ushort Original(GameObject o) => o is Static s ? s.OriginalGraphic : o is Multi m ? m.ClipOriginalGraphic : o.Graphic;
    internal static ResolvedStaticClip Resolve(GameObject o) => Resolve(Current, Original(o), o.Graphic);
    internal static ResolvedStaticClip Resolve(in RenderFactResolver resolver, ushort original, ushort drawn)
    {
        var facts = resolver.Enabled ? resolver.Metadata.ResolveClip(original, drawn) : default;
        var result = new ResolvedStaticClip(facts, facts.Has(ClipVisualFields.Profile) ? resolver.Metadata.Clips.Profiles.Find(facts.Profile) : null);
#if CUO_DEVTOOLS
        global::ClassicUO.Rendering.Diagnostics.RenderClipCheck.Observe(resolver, original, drawn, result);
#endif
        return result;
    }
}
