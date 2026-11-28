using System;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.Map;

namespace ClassicUO.Game.Scenes;

internal static partial class MobileWallOrder
{
    private static void AddContinuity(Map.Map map, StaticTiles[] data, Uo.Pack.SpriteEntry[] sprites,
        in RenderGroupBinding seed, int tx, int ty, int c, int rowC, int minBottom, int mz, int standTop, int shift, ref Scan scan)
    {
        var index=map.RenderGroups;
        foreach(var row in index.Members(seed.Group.Id))
        {
            int dx=row.Key.X-tx,dy=row.Key.Y-ty;
            // The current tile walk visits every co-located seed with its own cap geometry.
            if(dx==0 && dy==0) continue;
            if(Math.Abs(dx)>SegmentReach || Math.Abs(dy)>SegmentReach || !index.IsBlockValid(row.Key.Block)) continue;
            // Remember unloaded reached chunks too, so their arrival invalidates a kept mobile scan.
            Visit(row.Key.X,row.Key.Y);
            if(!RenderGroupFactResolver.TryResolve(index,row.Key,out var member) || !RenderGroupRelations.Continuous(true,seed,member) || member.Member==seed.Member) continue;
            int column=c+(dx-dy)*22;
            AddPieces(map,data,sprites,row.Key.X,row.Key.Y,column,rowC+(dx+dy)*22,minBottom,mz,standTop,1,
                shift,column-22,column+22,LineAny,ref scan,seed);
        }
    }
}
