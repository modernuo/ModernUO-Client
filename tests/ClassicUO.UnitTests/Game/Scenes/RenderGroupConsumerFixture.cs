using ClassicUO.Game.Map;
using Uo.Pack;

namespace ClassicUO.UnitTests.Game.Scenes;

internal sealed class RenderGroupConsumerFixture
{
    internal const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    internal readonly RenderGroupIndex Index;
    internal readonly PlacementKey[] Keys;
    internal readonly object[] Objects;

    internal void BindObjects(System.Func<PlacementKey,object> create)
    {
        foreach(var key in Keys) Index.UnloadBlock(key.Block);
        for(int i=0;i<Keys.Length;i++)
        {
            Objects[i]=create(Keys[i]);
            Index.LoadBlock(Keys[i].Block,Hash);
            Index.BindSourceObject(Objects[i],Keys[i].Block,i);
        }
    }

    internal RenderGroupConsumerFixture(bool enabled, params RenderGroupMember[] members)
    {
        var catalog = new RenderGroupCatalog([new RenderGroupTemplate(7,members)]);
        Keys = members.Select((m,i) => new PlacementKey(0,(ushort)(20+m.X),(ushort)(20+m.Y),(sbyte)m.Z,m.Graphic,(uint)i)).ToArray();
        var rows = Keys.Select((key,i) => new RenderPlacementRecord(key,1,7,(ushort)i,Hash)).ToArray();
        var ordinals = Keys.Select((key,i) => (key,i)).ToDictionary(p => (p.key.Block,p.i),p => p.key);
        Index = new(catalog,new RenderPlacementSet(0,catalog,rows),enabled,_ => Hash,sourceKeys:ordinals);
        Objects = members.Select(_ => new object()).ToArray();
        for (int i=0;i<Keys.Length;i++)
        {
            Index.LoadBlock(Keys[i].Block,Hash);
            Index.BindSourceObject(Objects[i],Keys[i].Block,i);
        }
    }
}
