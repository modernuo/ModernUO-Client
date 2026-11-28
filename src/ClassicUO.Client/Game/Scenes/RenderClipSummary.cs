using System;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;

namespace ClassicUO.Game.Scenes;

// Embedded summaries avoid first-frame rentals or allocations when render_metadata is toggled.
internal struct RenderClipSummary
{
    private struct Cell { internal short Top, Base; }
    [InlineArray(64)] private struct Cells { private Cell _cell; }
    private Cells _cells;
    private object _owner;
    private uint _version, _flat;

    internal bool Capped(Chunk chunk, int cell, int z, bool overhead)
    {
        var resolver = StaticClipResolver.Current;
        if (!resolver.Enabled || resolver.Metadata.Clips.Records.IsEmpty)
            return chunk.CapTop[cell] > z || overhead && chunk.CapZ[cell] >= z + MobileWallOrder.PersonHeight;
        if (!ReferenceEquals(_owner,resolver.Identity) || _version!=chunk.CapVersion || _flat!=chunk.CapFlatVersion)
        {
            for (int i=0;i<64;i++)
            {
                int top=chunk.CapTop[i], maxBase=chunk.CapZ[i];
                for (GameObject o=TileWalk.Begin(chunk,i,out TileWalk walk);o!=null;o=walk.Next())
                {
                    if (o is not Static && o is not Multi && o is not Item { IsMulti:false, IsCorpse:false, IsDestroyed:false, OnGround:true }) continue;
                    var clip=StaticClipResolver.Resolve(in resolver,StaticRenderFacts.Original(o),o.Graphic);
                    if (!clip.Authored) continue;
                    int h=o.Graphic<Chunk.StaticTileData.Length?Chunk.StaticTileData[o.Graphic].Height:0;
                    top=Math.Max(top,o.Z+clip.MaxZ(h));
                    maxBase=Math.Max(maxBase,o.Z+clip.MinZ);
                }
                _cells[i]=new(){Top=(short)top,Base=(short)maxBase};
            }
            _owner=resolver.Identity; _version=chunk.CapVersion; _flat=chunk.CapFlatVersion;
        }
        return _cells[cell].Top>z || overhead && _cells[cell].Base>=z+MobileWallOrder.PersonHeight;
    }
}
