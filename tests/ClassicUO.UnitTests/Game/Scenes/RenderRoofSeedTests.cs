// Regression probes ported from the T12 review.
using System;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderRoofSeedTests
{
    public static IEnumerable<object[]> Seeds()
    {
        foreach (bool enabled in new[] { false, true })
        foreach (bool groups in new[] { false, true })
        foreach (bool multi in new[] { false, true })
        foreach (TileFlag flags in new[] { TileFlag.Surface, TileFlag.Background, TileFlag.Transparent,
                     TileFlag.Roof | TileFlag.Surface, TileFlag.Roof | TileFlag.Transparent, TileFlag.Roof })
        // authored component, absent, cleared, none, cutoff, unrelated admitted facts
        for (int mode = 0; mode < 6; mode++)
            yield return new object[] { enabled, groups, multi, flags, mode };
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void AuthoredRoofComponentEntersDiagonalSearch(bool enabled, bool groups, bool multi, TileFlag flags, int mode)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        var facts = mode switch
        {
            0 => new StaticVisualFacts { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.RoofComponent },
            2 => new StaticVisualFacts { ClearFields = StaticVisualFields.RoofRole },
            3 => new StaticVisualFacts { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.None },
            4 => new StaticVisualFacts { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.CutoffCover },
            5 => new StaticVisualFacts { Fields = StaticVisualFields.CotExtent, CotExtent = new(-3, 30) },
            _ => default
        };
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World, facts)], []));
        var data=session.Seam.Game.UO.FileManager.TileData.StaticData;data[42].Flags=flags;
        var arts=session.Seam.Game.UO.FileManager.Arts;
        var sprites=new SpriteEntry[0x14000];
        sprites[42+0x4000]=new(){Page=1,W=44,H=44,OrigW=44,OrigH=44};
        arts.SetTablesForTests(sprites);
        var saved=Chunk.StaticTileData;Chunk.StaticTileData=data;
        var world=new World();var map=new ClassicUO.Game.Map.Map(world,0,4,4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world,map);
        var chunk=map.LoadEmptyChunkForTest(0,0);
        try
        {
            GameObject source = multi ? Multi.Create(world, 42) : Static.Create(world, 42, 0, 0);
            source.SetInWorldTile(2, 2, 20);
            bool canonical = (flags & TileFlag.Roof) != 0;
            bool resolvedRoof = enabled && mode is 0 or 3 or 4 ? mode == 0 : canonical;
            Assert.Equal(resolvedRoof, RenderRoofFacts.IsRoof(source, canonical));
            Assert.Equal(resolvedRoof ? source : null, ClassicUO.Game.Map.Map.FindNearRoof(chunk,2,2,20,data));
            var state=new MaxDrawZState();state.Update(map,data,1,1,0,true,false,arts);
            bool seed = enabled && mode is 0 or 3 or 4 ? mode == 0
                : canonical && (flags & (TileFlag.Surface | TileFlag.Transparent)) == 0;
            Assert.Equal(seed ? 20 : 127, state.MaxZ);
        }
        finally{chunk.Destroy();Chunk.StaticTileData=saved;}
    }
}
