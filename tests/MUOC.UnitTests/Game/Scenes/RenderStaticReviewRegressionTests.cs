using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Ecs;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Map;
using MUOC.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace MUOC.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderStaticReviewRegressionTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
    private static void Set(object target, string property, object value) => target.GetType()
        .GetField("<" + property + ">k__BackingField", Private).SetValue(target, value);
    private static void SeasonOf(World world, Season season) => typeof(World).GetProperty(nameof(World.Season)).SetValue(world, season);
    private static PackAssets Pack(RenderStaticIntegrationTests.Session fixture) => fixture.Seam.Game.UO.FileManager.Pack;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Loose_Season_Transition_Retains_Creation_Time_Cot(bool enabled, bool admitted)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(RenderMetadata.Empty);
        Set(Pack(fixture), "RenderStaticsPresent", admitted);
        Set(Pack(fixture), "RenderSeasonsPresent", false);
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        data[42] = new StaticTiles { Height = 1 };
        data[43] = new StaticTiles { Height = 20, Flags = TileFlag.Wall };
        var winter = (ushort[])typeof(SeasonManager).GetField("_winterGraphic", Private).GetValue(null);
        ushort old = winter[42];
        try
        {
            winter[42] = 43;
            var world = new World();
            var s = Static.Create(world, 42, 0, 0);
            var m = Multi.Create(world, 42);
            s.Z = m.Z = 30;
            SeasonOf(world, Season.Winter);
            s.UpdateGraphicBySeason(); m.UpdateGraphicBySeason();
            Assert.Equal((ushort)43, s.Graphic);
            Assert.Equal((ushort)42, m.Graphic); // a house keeps its graphics
            Assert.False(s.TransparentTest(5));
            Assert.False(m.TransparentTest(5));
            // Objects created in winter still compute from their initial replacement.
            Assert.True(Static.Create(world, 42, 0, 0).TransparentTest(-5));
            Assert.False(Multi.Create(world, 42).TransparentTest(-5));
        }
        finally { winter[42] = old; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Absent_Facts_Use_Item_Shape_Admission_In_Edge_Cache(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(RenderMetadata.Empty);
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        data[0x0B1D] = new StaticTiles { Flags = TileFlag.LightSource, Layer = 43 };
        typeof(LightsLoader).GetField("_lights", Private).SetValue(fixture.Seam.Game.UO.FileManager.Lights,
            Enumerable.Range(0, 44).Select(i => new LightEntry { Width = (ushort)(i == 2 ? 1 : 0), Height = (ushort)(i == 2 ? 1 : 0) }).ToArray());
        var world = new World();
        var item = world.GetOrCreateItem(0x40001000);
        world.Ecs.CommitItem(item, new ItemState { Serial = item.Serial, Graphic = 0x0B1D, Container = 0xFFFFFFFF });
        world.Ecs.CommitLightId(item, 43);
        var saved = Chunk.StaticTileData;
        var chunk = Chunk.Create(world, 0, 0);
        try
        {
            Chunk.StaticTileData = data;
            chunk.AddGameObject(item, 1, 1);
            using var cache = new ChunkLightCache();
            Assert.True(cache.Refresh(chunk, data));
            Assert.Equal(1, cache.Count);
            Assert.False(cache.DrawsNow(0));
            Assert.False(LightEmitters.DrawsNow(item, 43, true));
            fixture.Metadata(new RenderMetadata([], [new(0x0B1D, RenderContext.World,
                new() { Fields = StaticVisualFields.LightShape, LightShape = 2 })], []));
            Assert.Equal(enabled, LightEmitters.DrawsNow(item, 43, true));
        }
        finally { chunk.Destroy(); Chunk.StaticTileData = saved; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Compatibility_Seed_Classifies_All_Seasonal_Replacements_Like_Old_Lists(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        for (int g = 0; g < data.Length; g++)
            data[g] = new StaticTiles { Height = (byte)(g % 32), Flags = (g % 2 == 0 ? TileFlag.Impassable : 0) |
                (g % 3 == 0 ? TileFlag.Foliage : 0) | (g % 5 == 0 ? TileFlag.LightSource : 0) | (g % 7 == 0 ? TileFlag.Wall : 0), Layer = (byte)(g % 256) };
        using var filters = new SyntheticFilterSession(data);
        fixture.Metadata(new RenderMetadata([], Uo.Converter.RenderStaticSeed.Statics().Rows.ToArray(),
            Uo.Converter.RenderSeasonSeed.Seasons().Rows.ToArray()));
        var world = new World();
        int vegetationDifferences = 0, treeDifferences = 0;
        for (int season = 0; season < 5; season++)
        {
            SeasonOf(world, (Season)season);
            for (int gi = 0; gi <= ushort.MaxValue; gi++)
            {
                ushort g = (ushort)gi, drawn = SeasonManager.GetSeasonGraphic(new((Season)season), g);
                var s = Static.Create(world, g, 0, 0); var m = Multi.Create(world, g);
                bool vegetation = StaticFilters.LegacyIsVegetation(drawn);
                if (s.IsVegetation != vegetation) vegetationDifferences++;
                if (m.IsVegetation != StaticFilters.LegacyIsVegetation(g)) vegetationDifferences++; // a house keeps its graphics
                bool tree = StaticFilters.LegacyIsTree(drawn, out int stump);
                bool actualTree = StaticFilters.IsTree(g, drawn, out int actualStump);
                if (tree != actualTree || tree && stump != actualStump) treeDifferences++;
                s.Destroy(); m.Destroy();
            }
        }
        Assert.Equal(0, vegetationDifferences);
        Assert.Equal(0, treeDifferences);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Light_Point_Uses_Actual_Animated_Frame_Size(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.LightPoint, LightPoint = new(7, 13) })], []));
        var sprites = new SpriteEntry[0x14000];
        sprites[42 + 0x4000] = new SpriteEntry { OrigW = 100, OrigH = 150 };
        sprites[43 + 0x4000] = new SpriteEntry { OrigW = 80, OrigH = 120 };
        fixture.Seam.Game.UO.FileManager.Arts.SetTablesForTests(sprites);
        fixture.Seam.Game.UO.FileManager.Arts.GetEntry(42 + 0x4000).AnimOffset = 1;
        var s = Static.Create(new World(), 42, 0, 0);
        byte shape = 9; ushort color = 0; bool hue = false; int x = 122, y = 222;
        Assert.True(StaticLightAdapter.Apply(s, true, ref shape, ref color, ref hue, ref x, ref y));
        Assert.Equal(enabled ? 89 : 122, x);
        Assert.Equal(enabled ? 137 : 222, y);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ground_Item_Light_Point_Uses_Actual_Animated_Frame_Size(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.LightPoint, LightPoint = new(7, 13) })], []));
        var sprites = new SpriteEntry[0x14000];
        sprites[42 + 0x4000] = new SpriteEntry { OrigW = 100, OrigH = 150 };
        sprites[43 + 0x4000] = new SpriteEntry { OrigW = 80, OrigH = 120 };
        fixture.Seam.Game.UO.FileManager.Arts.SetTablesForTests(sprites);
        fixture.Seam.Game.UO.FileManager.Arts.GetEntry(42 + 0x4000).AnimOffset = 1;
        var world = new World();
        var item = world.GetOrCreateItem(0x40001000);
        world.Ecs.CommitItem(item, new ItemState { Serial = item.Serial, Graphic = 42, Container = 0xFFFFFFFF });
        byte shape = 9; ushort color = 0; bool hue = false; int x = 122, y = 222;
        Assert.True(StaticLightAdapter.Apply(item, true, ref shape, ref color, ref hue, ref x, ref y));
        Assert.Equal(enabled ? 89 : 122, x);
        Assert.Equal(enabled ? 137 : 222, y);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 100)]
    [InlineData(true, 100)]
    public void Authored_Light_Enabled_Reaches_Equipment_Extraction_Without_Changing_Tiledata(bool enabled, int animId)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.LightEnabled | StaticVisualFields.LightShape, LightEnabled = true, LightShape = 2 })], []));
        var data = fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        data[42] = new StaticTiles { Height = 1, AnimID = (ushort)animId };
        var world = new World(); var mobile = world.GetOrCreateMobile(0x1234);
        world.Writer.SetMobileBody(mobile, 400, 0, MUOC.Game.Data.Flags.None, true, true, Direction.South);
        var held = world.Writer.Equip(0x40001234, 42, Layer.OneHanded, mobile.Serial, 0, out _, out _);
        world.Ecs.Mirror.TryGetEntity(mobile.Serial, out var me);
        world.Ecs.Animation.Rebuild(me, default(AnimationState), mobile, data, new Dictionary<ushort, Dictionary<ushort, EquipConvData>>(), true);
        RenderEmitterInput.Gather(held, out var ground);
        Assert.Equal(enabled, ground.TileLight);
        ref var eq = ref Records.GetCold<EquipmentSlots>(me);
        if (animId == 0) Assert.Equal(enabled ? 1 : 0, eq.LightCount);
        else { Assert.Equal(1, eq.Count); Assert.Equal(enabled, (eq.Slots[0].Bits & EquipSlotBits.Light) != 0); }
        Assert.False(data[42].IsLight);
        Assert.Equal((ushort)42, held.Graphic);
        Assert.Equal(Layer.OneHanded, held.Layer);
    }

    private sealed class SyntheticFilterSession : IDisposable
    {
        private readonly STATIC_TILES_FILTER_FLAGS[] _active = (STATIC_TILES_FILTER_FLAGS[])typeof(StaticFilters)
            .GetField("_filteredTiles", Private).GetValue(null);
        private readonly STATIC_TILES_FILTER_FLAGS[] _saved;

        internal SyntheticFilterSession(StaticTiles[] data)
        {
            string root = Path.Combine(Path.GetTempPath(), "t04-filter-" + Guid.NewGuid().ToString("N"));
            var synthetic = new STATIC_TILES_FILTER_FLAGS[_active.Length];
            try
            {
                StaticFilters.EnsureDefaultFiles(root, g => data[g].IsImpassable);
                foreach (string row in File.ReadLines(Path.Combine(root, "cave.txt")))
                    synthetic[ushort.Parse(row)] |= STATIC_TILES_FILTER_FLAGS.STFF_CAVE;
                foreach (string row in File.ReadLines(Path.Combine(root, "vegetation.txt")))
                    synthetic[ushort.Parse(row)] |= STATIC_TILES_FILTER_FLAGS.STFF_VEGETATION;
                foreach (string row in File.ReadLines(Path.Combine(root, "tree.txt")))
                {
                    string[] parts = row.Split('=');
                    synthetic[ushort.Parse(parts[0])] |= STATIC_TILES_FILTER_FLAGS.STFF_STUMP |
                        (parts[1] == "0" ? 0 : STATIC_TILES_FILTER_FLAGS.STFF_STUMP_HATCHED);
                }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            _saved = (STATIC_TILES_FILTER_FLAGS[])_active.Clone();
            synthetic.CopyTo(_active, 0);
        }

        public void Dispose() => _saved.CopyTo(_active, 0);
    }
}
