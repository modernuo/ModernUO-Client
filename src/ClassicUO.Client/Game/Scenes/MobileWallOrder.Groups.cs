using System;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Data;
using ClassicUO.Game.Map;

namespace ClassicUO.Game.Scenes;

internal static partial class MobileWallOrder
{
    // Stack-only description of the direct tiles owned by this scan, including both step origins.
    private readonly struct DirectTiles
    {
        internal readonly bool Enabled;
        private readonly int _x, _y, _otherX, _otherY;

        internal DirectTiles(int x, int y, int otherX, int otherY)
        {
            Enabled = true;
            _x = x; _y = y; _otherX = otherX; _otherY = otherY;
        }

        internal bool Contains(int x, int y)
        {
            for (int t = 0; t < s_dx.Length; t++)
                if (x == _x + s_dx[t] && y == _y + s_dy[t] ||
                    _otherX >= 0 && x == _otherX + s_dx[t] && y == _otherY + s_dy[t]) return true;
            return false;
        }
    }

    private static void AddContinuity(Map.Map map, StaticTiles[] data, Uo.Pack.SpriteEntry[] sprites,
        in RenderGroupBinding seed, in DirectTiles direct, int tx, int ty, int c, int rowC, int minBottom, int mz, int standTop, int shift, ref Scan scan)
    {
        var index=map.RenderGroups;
        foreach(var row in index.Members(seed.Group.Id))
        {
            int dx=row.Key.X-tx,dy=row.Key.Y-ty;
            // Direct walks own their intervals, including stacked/rejected seeds and the other end of a step.
            if(direct.Contains(row.Key.X,row.Key.Y)) continue;
            if(Math.Abs(dx)>SegmentReach || Math.Abs(dy)>SegmentReach || !index.IsBlockValid(row.Key.Block)) continue;
            // Remember unloaded reached chunks too, so their arrival invalidates a kept mobile scan.
            Visit(row.Key.X,row.Key.Y);
            if(!RenderGroupFactResolver.TryResolve(index,row.Key,out var member) || !RenderGroupRelations.Continuous(true,seed,member) || member.Member==seed.Member) continue;
            if(map.GetChunk(row.Key.X,row.Key.Y,false)==null || !index.TryGetObject(row.Key,out var source) || source is not GameObject obj) continue;
            int column=c+(dx-dy)*22;
            AddPiece(map,data,sprites,obj,row.Key.X,row.Key.Y,column,rowC+(dx+dy)*22,minBottom,mz,standTop,1,
                shift,column-22,column+22,LineAny,ref scan);
        }
    }
}
