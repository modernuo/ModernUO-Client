namespace Uo.Pack;

/// <summary>Current key-mode cap policy supports tile-bounded south faces and rectangular footprints.
/// Validate the overlay closure too: an authored origin can be inherited by a different drawn profile.</summary>
public static class RenderClipSupport
{
    public static void Validate(RenderClips clips)
    {
        for (int context=0;context<2;context++)
        {
            int minX=0,minY=0,maxX=0,maxY=0;
            foreach (var row in clips.Records)
            {
                if ((int)row.Context!=context) continue;
                var f=row.Facts;
                minX=Math.Min(minX,f.Origin.X); maxX=Math.Max(maxX,f.Origin.X);
                minY=Math.Min(minY,f.Origin.Y); maxY=Math.Max(maxY,f.Origin.Y);
                if (f.Origin!=default && !f.Has(ClipVisualFields.Profile)) Refuse();
            }
            bool shifted=minX!=0 || minY!=0 || maxX!=0 || maxY!=0;
            foreach (var row in clips.Records)
            {
                if ((int)row.Context!=context) continue;
                var f=row.Facts;
                if (f.Cover.MinZ < -1024 || f.Cover.MaxZ > 1024) Refuse();
                // A cleared profile must also reset an inherited shifted origin.
                if (shifted && (f.ClearFields&ClipVisualFields.Profile)!=0 &&
                    (f.ClearFields&ClipVisualFields.Origin)==0 && !(f.Has(ClipVisualFields.Origin) && f.Origin==default)) Refuse();
                if (f.Faces!=null)
                {
                    if (f.Faces.Segments.Length>2) Refuse();
                    foreach (var face in f.Faces.Segments)
                    {
                        var a=face.Start; var b=face.End;
                        if (shifted || !Tile(a) || !Tile(b) || !(a.X==256 && b.X==256 || a.Y==256 && b.Y==256)) Refuse();
                    }
                }
                if (!f.Has(ClipVisualFields.Profile)) continue;
                var p=clips.Profiles.Find(f.Profile)!;
                if (!p.Slices.IsEmpty || !p.Landmarks.IsEmpty || p.Footprint.Length!=4) Refuse();
                int x0=int.MaxValue,y0=int.MaxValue,x1=int.MinValue,y1=int.MinValue;
                foreach (var point in p.Footprint)
                {
                    if (!Tile(new(point.X+minX,point.Y+minY)) || !Tile(new(point.X+maxX,point.Y+maxY))) Refuse();
                    x0=Math.Min(x0,point.X); x1=Math.Max(x1,point.X); y0=Math.Min(y0,point.Y); y1=Math.Max(y1,point.Y);
                }
                foreach (var point in p.Footprint)
                    if ((point.X!=x0 && point.X!=x1) || (point.Y!=y0 && point.Y!=y1)) Refuse();
            }
        }
    }
    private static bool Tile(RenderPoint p) => p.X is >= 0 and <= 256 && p.Y is >= 0 and <= 256;
    private static void Refuse() => throw new InvalidDataException("render clips: unsupported key-mode geometry (tile-bounded south faces/rectangular footprints; static slices require a later consumer)");
}
