using System;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;
using TileMap = ClassicUO.Game.Map.Map;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed partial class MobileWallOrderTests
{
    private static readonly float[] ProbeAdds = { 0f,2f,8f };
    private static readonly bool[] ProbeUpper = { false,true };
    private static readonly RenderMetadata InferredFaces = new(RenderMetadata.Empty, new RenderClips([
        new(South, RenderContext.World, new() { Fields=ClipVisualFields.Faces,
            Faces=new([new(new(0,256),new(256,256))]) }),
        new(East, RenderContext.World, new() { Fields=ClipVisualFields.Faces,
            Faces=new([new(new(256,0),new(256,256))]) }),
        new(Corner, RenderContext.World, new() { Fields=ClipVisualFields.Faces,
            Faces=new([new(new(0,256),new(256,256)),new(new(256,0),new(256,256))]) })
    ]));

    private static readonly System.Collections.Generic.Dictionary<TileMap,System.Collections.Generic.HashSet<(int X,int Y)>> PostsByMap = new();

    private static void NotePost(TileMap map, ushort graphic, int x, int y)
    {
        if (graphic!=Corner) return;
        if (!PostsByMap.TryGetValue(map,out var posts)) PostsByMap[map]=posts=new();
        posts.Add((x,y));
    }

    private static MobileWallOrder.Scan CopyScan(MobileWallOrder.Scan source)
    {
        var copy = new MobileWallOrder.Scan { Active=source.Active, Count=source.Count, Dropped=source.Dropped,
            Du=source.Du, Dv=source.Dv, MinAdd=source.MinAdd };
        source.Walls.AsSpan(0,source.Count).CopyTo(copy.Walls);
        return copy;
    }

    // Replay each fixture's real scan inputs, including Z, steps, shadows and cache reference scans.
    // Full south/east faces intentionally omit the heuristic's six-pixel vertex margins. Endpoints
    // inside the common face interiors make both narrow and wide strips geometrically equivalent.
    private static void ReplayFaces(TileMap map, MobileWallOrder.Scan heuristic, Action<MobileWallOrder.Scan> scan, int x, int y, int z)
    {
        var saved = StaticClipResolver.ResolverForTests;
        var authored = CopyScan(heuristic);
        // Legacy Holds retains a post's first visited half; authored posts deliberately retain both
        // distinct axes. Query endpoints outside the physical post footprint have equivalent overlap
        // whichever half was visited first. Choose these from input placements, before either scan.
        int[] boundaries = Enumerable.Range(-6,13).SelectMany(k=>new[] { 22*k+8,22*k+11,22*k+14 })
            .Concat(new[] { -512,512 }).Where(column=>!PostsByMap.TryGetValue(map,out var posts) ||
                posts.All(p=>Math.Abs(column-22*((p.X-p.Y)-(x-y)))>=22)).ToArray();
        try
        {
            StaticClipResolver.ResolverForTests = new RenderFactResolver(InferredFaces,false);
            scan(heuristic);
            StaticClipResolver.ResolverForTests = new RenderFactResolver(InferredFaces,true);
            scan(authored);
            static (ushort,ushort,sbyte,ushort,bool,bool,bool,bool)[] Pieces(MobileWallOrder.Scan s) => s.Walls.Take(s.Count)
                .Select(w=>(w.X,w.Y,w.Z,w.Graphic,w.Floor,w.Overhead,w.ShadowOnly,w.Side)).Distinct().OrderBy(w=>w).ToArray();
            Assert.Equal(Pieces(heuristic),Pieces(authored));
            Assert.Equal(heuristic.MinAdd,authored.MinAdd);
            Assert.Equal(heuristic.Du,authored.Du);
            Assert.Equal(heuristic.Dv,authored.Dv);
            float depth = MobileDepth(x,y,z);
            Assert.True(boundaries.Length>=2);
            foreach (int lo in boundaries)
            foreach (int hi in boundaries)
            {
                if (lo>=hi) continue;
                foreach (float add in ProbeAdds)
                foreach (bool upper in ProbeUpper)
                {
                    float expected = MobileWallOrder.CapAdd(add,heuristic,lo,hi,depth,upper,out int ew);
                    float actual = MobileWallOrder.CapAdd(add,authored,lo,hi,depth,upper,out int aw);
                    if (expected!=actual) Assert.Fail($"at {x},{y},{z} strip [{lo},{hi}) add {add} upper {upper}: {expected} != {actual}; heuristic {string.Join(",",heuristic.Walls.Take(heuristic.Count).Select(w=>$"({w.X},{w.Y},{w.Z} g{w.Graphic} [{w.Lo},{w.Hi}) D{w.D} O{w.Overhead})"))}; authored {string.Join(",",authored.Walls.Take(authored.Count).Select(w=>$"({w.X},{w.Y},{w.Z} g{w.Graphic} [{w.Lo},{w.Hi}) D{w.D} O{w.Overhead})"))}");
                    if (ew>=0 && aw>=0) Assert.Equal(heuristic.Walls[ew].D,authored.Walls[aw].D);
                }
            }
        }
        finally { StaticClipResolver.ResolverForTests=saved; }
    }

    private static void ScanAtDifferential(TileMap map, int x, int y, int z, ref MobileWallOrder.Scan scan) =>
        ReplayFaces(map,scan,s=>MobileWallOrder.ScanAt(map,x,y,z,ref s),x,y,z);

    private static void ScanStepDifferential(TileMap map, int x, int y, int z, Vector3 offset, int bx, int by, ref MobileWallOrder.Scan scan) =>
        ReplayFaces(map,scan,s=>MobileWallOrder.ScanStep(map,x,y,z,offset,bx,by,ref s),bx,by,z);

    private static void ScanBehindDifferential(TileMap map, int x, int y, int z, int shift, int rowShift, ref MobileWallOrder.Scan scan) =>
        ReplayFaces(map,scan,s=>MobileWallOrder.ScanBehind(map,x,y,z,shift,rowShift,ref s),x,y,z);

    private static void ScanOverheadDifferential(TileMap map, int x, int y, int z, int shift, int rowShift, ref MobileWallOrder.Scan scan) =>
        ReplayFaces(map,scan,s=>MobileWallOrder.ScanOverhead(map,x,y,z,shift,rowShift,ref s),x,y,z);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Generated_high_low_rows_gaps_and_posts_match_inferred_faces(bool transpose)
    {
        RenderClipSupport.Validate(InferredFaces.Clips);
        // Exhaust all five-cell rows over low wall, high wall, gap and two-axis post.
        // Both axes include low endpoints beyond high pieces and genuine gaps within the bounded reach.
        for (int row=0; row<1024; row++)
        {
            var map = Studio(false,false,false);
            int cells=row;
            for (int k=0; k<5; k++,cells>>=2)
            {
                int kind=cells&3;
                if (kind==2) continue;
                int x=MX+k-1, y=MY+1;
                if (transpose) (x,y)=(MX+y-MY,MY+x-MX);
                Add(map,kind==3?Corner:transpose?East:South,x,y,kind==1?Z+50:Z);
                var scan = new MobileWallOrder.Scan();
                ScanAtDifferential(map,MX,MY,Z,ref scan);
            }
            PostsByMap.Remove(map);
        }
    }
}
