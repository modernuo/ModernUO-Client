using System.Reflection;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Ecs;
using MUOC.Game;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Map;
using MUOC.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace MUOC.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderStaticOffPathSweepTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_Graphic_And_Season_Preserves_Legacy_Transitions_And_Item_Cache_Admission(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(RenderMetadata.Empty);
        var files = fixture.Seam.Game.UO.FileManager;
        void Absent(string property) => typeof(PackAssets).GetField("<" + property + ">k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic).SetValue(files.Pack, false);
        Absent("RenderStaticsPresent"); Absent("RenderSeasonsPresent");
        var data = files.TileData.StaticData;
        for (int g = 0; g < data.Length; g++)
            data[g] = new StaticTiles { Height = (byte)(g % 32), Layer = (byte)g,
                Flags = (g % 2 == 0 ? TileFlag.Impassable : 0) | (g % 3 == 0 ? TileFlag.Foliage : 0) |
                    (g % 5 == 0 ? TileFlag.LightSource : 0) | (g % 7 == 0 ? TileFlag.Wall : 0) };
        typeof(LightsLoader).GetField("_lights", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(files.Lights,
            Enumerable.Range(0, 256).Select(i => new LightEntry { Width = (ushort)(i % 3 == 0 ? 1 : 0), Height = 1 }).ToArray());
        var world = new World();
        var item = world.GetOrCreateItem(0x40001000);
        var saved = Chunk.StaticTileData;
        Chunk.StaticTileData = data;
        var chunk = Chunk.Create(world, 0, 0);
        chunk.AddGameObject(item, 1, 1);
        using var cache = new ChunkLightCache();
        int transitions = 0, cacheMembership = 0, admission = 0;
        try
        {
            for (int gi = 0; gi <= ushort.MaxValue; gi++)
            {
                ushort g = (ushort)gi;
                typeof(World).GetProperty(nameof(World.Season)).SetValue(world, Season.Summer);
                var s = Static.Create(world, g, 0, 0); var m = Multi.Create(world, g);
                s.Z = m.Z = 30;
                ushort initial = SeasonManager.LegacyGetSeasonGraphic(Season.Summer, g);
                ref var td = ref data[initial];
                bool creationCot = td.Height > 5 || td.Height == 0 || td.IsRoof || td.IsSurface && td.IsBackground ||
                    td.IsWall || td.Height == 5 && td.IsSurface && !td.IsBackground;
                bool multiCot = m.TransparentTest(5);
                world.Ecs.CommitItem(item, new ItemState { Serial = item.Serial, Graphic = g, Container = 0xFFFFFFFF });
                world.Ecs.CommitLightId(item, (byte)g);
                for (int season = 0; season < 5; season++)
                {
                    typeof(World).GetProperty(nameof(World.Season)).SetValue(world, (Season)season);
                    s.UpdateGraphicBySeason(); m.UpdateGraphicBySeason();
                    ushort drawn = SeasonManager.LegacyGetSeasonGraphic((Season)season, g);
                    bool cot = 30 > 5 - data[drawn].Height && creationCot;
                    if (s.Graphic != drawn || s.TransparentTest(5) != cot) transitions++;
                    if (m.Graphic != g || m.TransparentTest(5) != multiCot) transitions++; // a house keeps its graphics
                    ushort displayed = item.DisplayedGraphicOf(g);
                    bool field = displayed is >= 0x3E02 and <= 0x3E0B or >= 0x3914 and <= 0x3929;
                    bool canonical = data[g].IsLight || field;
                    bool retained = canonical && !item.IsMulti && !item.IsCorpse;
                    LightEmitters.InvalidateRows();
                    Assert.True(cache.Refresh(chunk, data));
                    if (cache.Count != (retained ? 1 : 0)) cacheMembership++;
                    for (int colored = 0; colored < 2; colored++)
                    {
                        ProfileManager.CurrentProfile.UseColoredLights = colored != 0;
                        bool expected = data[g].IsLight && LightEmitters.ItemDrawsNow(item.LightID) || field;
                        if (LightEmitters.DrawsNow(item, item.LightID, canonical) != expected) admission++;
                        if (retained && cache.Count == 1 && cache.DrawsNow(0) != expected) admission++;
                    }
                }
                s.Destroy(); m.Destroy();
            }
        }
        finally { chunk.Destroy(); Chunk.StaticTileData = saved; }
        Assert.Equal(0, transitions);
        Assert.Equal(0, cacheMembership);
        Assert.Equal(0, admission);
    }
}
