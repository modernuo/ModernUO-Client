using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;

namespace ClassicUO.Game.Scenes;

internal static partial class MobileWallOrder
{
    private static int AddClipFaces(in ResolvedStaticClip clip, GameObject o, int tx, int ty, int c, int bottom,
        int minBottom, int shift, int lo0, int hi0, int line, ref Scan s)
    {
        int allowed=line==LineAny ? (lo0>c?LineY:hi0<c?LineX:LineX|LineY) : line;
        int lines=0, pieceLines=0;
        for (int i=0;i<clip.FaceCount;i++)
        {
            int axis=clip.Face(i,out int lo,out int hi);
            pieceLines|=axis;
            if ((allowed&axis)==0) continue;
            lines|=axis;
            // High pieces continue the segment even when their art cannot cap the mobile.
            if (bottom < minBottom) continue;
            int faceLo=c+lo+shift, faceHi=c+hi+shift;
            bool kept=false;
            for (int j=0;j<s.Count;j++)
            {
                ref readonly Wall previous=ref s.Walls[j];
                if (previous.X==tx && previous.Y==ty && previous.Z==o.Z && previous.Graphic==o.Graphic &&
                    (previous.Overhead || previous.Floor || previous.ShadowOnly || previous.Side ||
                     previous.Lo==faceLo && previous.Hi==faceHi))
                { kept=true; break; }
            }
            // Preserve an earlier scan role, while allowing a later axis to add a distinct post face.
            // Already-kept faces still continue their line.
            if (kept) continue;
            int d=100*(tx+ty)+127+o.PriorityZ;
            int slot=Slot(ref s,d);
            if (slot<0) continue;
            s.Walls[slot]=new Wall { D=d,Lo=(short)faceLo,Hi=(short)faceHi,
                Graphic=o.Graphic,X=(ushort)tx,Y=(ushort)ty,Z=o.Z,
                Height=o.Graphic<ChunkHeightData.Length?ChunkHeightData[o.Graphic].Height:(byte)0 };
        }
        // Like the heuristic, a qualifying front half starts every axis of the piece.
        return lines!=0 && line==LineAny ? pieceLines : lines;
    }
    private static StaticTiles[] ChunkHeightData => global::ClassicUO.Game.Map.Chunk.StaticTileData;
    private static void AddClipSpans(in ResolvedStaticClip clip, GameObject o, int tx, int ty, int c, int bottom,
        int shift, bool overhead, int fallbackLo, int fallbackHi, ref Scan s)
    {
        int count = clip.HasFaces ? clip.FaceCount : 1;
        for (int i = 0; i < count; i++)
        {
            int lo, hi;
            if (clip.HasFaces) clip.Face(i, out lo, out hi);
            else if (clip.Profile != null) clip.Footprint(out lo, out hi);
            else { lo = fallbackLo; hi = fallbackHi; }
            if (lo >= hi) continue;
            int d = 100 * (tx + ty) + 127 + o.PriorityZ;
            int slot = Slot(ref s, d, !overhead);
            if (slot < 0) continue;
            s.Walls[slot] = new Wall { D = d, Lo = (short)(c + lo + shift), Hi = (short)(c + hi + shift),
                Graphic = o.Graphic, X = (ushort)tx, Y = (ushort)ty, Z = o.Z,
                Height = o.Graphic < ChunkHeightData.Length ? ChunkHeightData[o.Graphic].Height : (byte)0,
                Overhead = overhead, ShadowOnly = !overhead, Bottom = (short)bottom };
        }
    }
}
