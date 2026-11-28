using ClassicUO.Configuration;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderRoofFactsTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void Cached_And_Uncached_Edge_Lights_Use_The_Same_Roof_Visibility(bool enabled, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.RoofComponent })], []));
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        data[42].Flags = TileFlag.LightSource;
        var savedEmitters = LightEmitters.OverrideForTests;
        LightEmitters.OverrideForTests = new bool[65536]; LightEmitters.OverrideForTests[42] = true;
        var saved = Chunk.StaticTileData; Chunk.StaticTileData = data;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        var chunk = map.LoadEmptyChunkForTest(0, 0);
        try
        {
            var s = Static.Create(world, 42, 0, 0); s.SetInWorldTile(1, 1, 0);
            var scene = new GameScene(world);
            typeof(GameScene).GetField("_maxZ", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scene, 127);
            typeof(GameScene).GetField("_noDrawRoofs", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scene, true);
            bool uncached = (bool)typeof(GameScene).GetMethod("EdgeVisible", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(scene, [s, data[42]]);
            using var cache = new ChunkLightCache();
            Assert.True(cache.Refresh(chunk, data)); Assert.Equal(1, cache.Count);
            bool cached = cache.EdgeCandidate(0, s, 1, 0, 0, 0, 0, 10, 10, 100, true, 127, 127, out _, out _);
            Assert.Equal(!enabled, uncached); Assert.Equal(!enabled, cached);
        }
        finally { chunk.Destroy(); Chunk.StaticTileData = saved; LightEmitters.OverrideForTests = savedEmitters; }
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(false, false, true)] [InlineData(false, true, false)] [InlineData(false, true, true)]
    [InlineData(true, false, false)] [InlineData(true, false, true)] [InlineData(true, true, false)] [InlineData(true, true, true)]
    public void Gpu_Chunk_Settling_Preserves_Semantic_Roof_Alpha_On_The_Next_Frame(bool enabled, bool canonicalRoof, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = canonicalRoof ? StaticRoofRole.None : StaticRoofRole.RoofComponent })], []));
        var tiles = session.Seam.Game.UO.FileManager.TileData.StaticData;
        tiles[42].Flags = canonicalRoof ? TileFlag.Roof : 0;
        var saved = Chunk.StaticTileData; Chunk.StaticTileData = tiles;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        var chunk = map.LoadEmptyChunkForTest(0, 0);
        try
        {
            var s = Static.Create(world, 42, 0, 0); s.SetInWorldTile(1, 1, 0); s.InChunkMesh = true;
            var scene = new GameScene(world);
            void Set(string field, object value) => typeof(GameScene).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scene, value);
            Set("_maxZ", 127); Set("_noDrawRoofs", true); Set("_alphaChanged", true);
            typeof(GameScene).GetMethod("SettleGpuChunk", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(scene, [chunk]);
            int expected = (enabled ? !canonicalRoof : canonicalRoof) ? 0 : 255;
            Assert.Equal(expected, s.AlphaHue);
            typeof(GameScene).GetMethod("ProcessAlpha", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(scene, [s, tiles[42], false]);
            Assert.Equal(expected, s.AlphaHue);
        }
        finally { chunk.Destroy(); Chunk.StaticTileData = saved; }
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(false, false, true)] [InlineData(false, true, false)] [InlineData(false, true, true)]
    [InlineData(true, false, false)] [InlineData(true, false, true)] [InlineData(true, true, false)] [InlineData(true, true, true)]
    public void Drawn_Season_Role_And_Clear_Win_Over_Original_Intent(bool enabled, bool clear, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        var original = new StaticVisualFacts { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.None };
        var drawn = clear ? new StaticVisualFacts { ClearFields = StaticVisualFields.RoofRole }
            : new StaticVisualFacts { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.CutoffCover };
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World, original), new(43, RenderContext.World, drawn)],
            [new(GraphicKind.Static, 42, 3, new(SeasonVisualFields.Replacement, 43, false))]));
        session.Seam.Game.UO.FileManager.TileData.StaticData[43].Flags = TileFlag.Roof;
        var world = new World();
        typeof(World).GetProperty(nameof(World.Season)).SetValue(world, ClassicUO.Game.Managers.Season.Winter);
        var s = Static.Create(world, 42, 0, 0);
        Assert.Equal(enabled ? 43 : 42, s.Graphic);
        Assert.Equal(enabled && clear, RenderRoofFacts.IsRoof(s, s.ItemData.IsRoof));
        Assert.Equal(!enabled || !clear, RenderRoofFacts.IsCutoffCover(s, s.ItemData));
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(false, false, true)] [InlineData(false, true, false)] [InlineData(false, true, true)]
    [InlineData(true, false, false)] [InlineData(true, false, true)] [InlineData(true, true, false)] [InlineData(true, true, true)]
    public void Missing_Diagonal_Chunk_Arrival_Recomputes_Without_Admitting_Invisible_Art(bool enabled, bool drawable, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.RoofComponent })], []));
        var arts = session.Seam.Game.UO.FileManager.Arts;
        var sprites = new SpriteEntry[0x14000];
        if (drawable) sprites[42 + 0x4000] = new() { Page = 1, W = 44, H = 44, OrigW = 44, OrigH = 44 };
        arts.SetTablesForTests(sprites);
        var tiles = session.Seam.Game.UO.FileManager.TileData.StaticData;
        var saved = Chunk.StaticTileData; Chunk.StaticTileData = tiles;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        var first = map.LoadEmptyChunkForTest(0, 0);
        Chunk next = null;
        try
        {
            var state = new MaxDrawZState();
            state.Update(map, tiles, 7, 7, 0, true, false, arts);
            Assert.Equal(127, state.MaxZ); Assert.True(state.Missing > 0);
            next = map.LoadEmptyChunkForTest(1, 1);
            var s = Static.Create(world, 42, 0, 0); s.SetInWorldTile(8, 8, 20);
            Assert.True(state.Update(map, tiles, 7, 7, 0, true, false, arts));
            Assert.Equal(enabled && drawable ? 20 : 127, state.MaxZ);
            Assert.False(state.Update(map, tiles, 7, 7, 0, true, false, arts));
        }
        finally { next?.Destroy(); first.Destroy(); Chunk.StaticTileData = saved; }
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(false, false, true)] [InlineData(true, false, false)] [InlineData(true, false, true)]
    [InlineData(false, true, false)] [InlineData(false, true, true)] [InlineData(true, true, false)] [InlineData(true, true, true)]
    public void Roof_Hide_And_Reveal_Use_The_Authored_Role_In_The_Existing_Fade(bool enabled, bool multi, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.RoofComponent })], []));
        var world = new World();
        GameObject s = multi ? Multi.Create(world, 42) : Static.Create(world, 42, 0, 0);
        s.AlphaHue = 255;
        var scene = new GameScene(world);
        void Set(string field, object value) => typeof(GameScene).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scene, value);
        Set("_maxZ", 127); Set("_noDrawRoofs", true); Set("_alphaChanged", true);
        var method = typeof(GameScene).GetMethod("ProcessAlpha", BindingFlags.NonPublic | BindingFlags.Instance);
        object[] args = [s, session.Seam.Game.UO.FileManager.TileData.StaticData[42], false];
        for (int i = 0; i < 12; i++) method.Invoke(scene, args);
        Assert.Equal(enabled ? 0 : 255, s.AlphaHue);
        Set("_noDrawRoofs", false);
        for (int i = 0; i < 12; i++) method.Invoke(scene, args);
        Assert.Equal(255, s.AlphaHue);
    }

    [Theory]
    [InlineData(false, false, 16, RenderGroupRole.Roof, false)] [InlineData(false, false, 16, RenderGroupRole.Roof, true)] [InlineData(false, true, 16, RenderGroupRole.Roof, false)] [InlineData(false, true, 16, RenderGroupRole.Roof, true)]
    [InlineData(true, false, 20, RenderGroupRole.Roof, false)] [InlineData(true, false, 20, RenderGroupRole.Roof, true)] [InlineData(true, true, 16, RenderGroupRole.Roof, false)] [InlineData(true, true, 16, RenderGroupRole.Roof, true)]
    [InlineData(true, false, 16, RenderGroupRole.Foliage, false)] [InlineData(true, false, 16, RenderGroupRole.Foliage, true)]
    public void Adjacent_Roofs_Only_Connect_When_Their_Explicit_Instance_Agrees(bool enabled, bool same, int expected, RenderGroupRole role, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(RenderMetadata.Empty);
        var tiles = session.Seam.Game.UO.FileManager.TileData.StaticData;
        tiles[42].Flags = TileFlag.Roof;
        var saved = Chunk.StaticTileData;
        Chunk.StaticTileData = tiles;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        var chunk = map.LoadEmptyChunkForTest(0, 0);
        try
        {
            var a = Static.Create(world, 42, 0, 0); a.SetInWorldTile(2, 2, 20);
            var b = Static.Create(world, 42, 0, 1); b.SetInWorldTile(3, 2, 15);
            const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var catalog = new RenderGroupCatalog([new(7, [new(42, 0, 0, 0, role, 0),
                new(42, 1, 0, -5, role, 0)])]);
            var ka = new PlacementKey(0, 2, 2, 20, 42, 0);
            var kb = new PlacementKey(0, 3, 2, 15, 42, 0);
            var set = new RenderPlacementSet(0, catalog, [new(ka, 12, 7, 0, hash), new(kb, same ? 12u : 13u, 7, same ? (ushort)1 : (ushort)0, hash)]);
            var sourceKeys = new System.Collections.Generic.Dictionary<(RenderMapBlockKey, int), PlacementKey>
                { [(ka.Block, 0)] = ka, [(kb.Block, 1)] = kb };
            var index = new RenderGroupIndex(catalog, set, groups, _ => hash, sourceKeys: sourceKeys);
            index.LoadBlock(ka.Block, hash);
            index.BindSourceObject(a, ka.Block, 0); index.BindSourceObject(b, kb.Block, 1);
            typeof(ClassicUO.Game.Map.Map).GetField("<RenderGroups>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(map, index);
            var state = new MaxDrawZState();
            state.Update(map, tiles, 1, 1, 0, true, false);
            Assert.Equal(enabled && groups ? expected : 16, state.MaxZ);
        }
        finally { chunk.Destroy(); Chunk.StaticTileData = saved; }
    }

    [Theory]
    [InlineData(false, 14, 127, false)] [InlineData(false, 14, 127, true)] [InlineData(true, 14, 127, false)] [InlineData(true, 14, 127, true)]
    [InlineData(false, 15, 127, false)] [InlineData(false, 15, 127, true)] [InlineData(true, 15, 16, false)] [InlineData(true, 15, 16, true)]
    [InlineData(false, 16, 127, false)] [InlineData(false, 16, 127, true)] [InlineData(true, 16, 16, false)] [InlineData(true, 16, 16, true)]
    [InlineData(false, 20, 127, false)] [InlineData(false, 20, 127, true)] [InlineData(true, 20, 20, false)] [InlineData(true, 20, 20, true)]
    public void Authored_Roof_Preserves_Player_Plus_14_And_16_Boundaries(bool enabled, sbyte z, int expected, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.RoofComponent })], []));
        var tiles = session.Seam.Game.UO.FileManager.TileData.StaticData;
        var saved = Chunk.StaticTileData;
        Chunk.StaticTileData = tiles;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        var chunk = map.LoadEmptyChunkForTest(0, 0);
        try
        {
            var s = Static.Create(world, 42, 0, 0);
            s.SetInWorldTile(2, 2, z);
            var state = new MaxDrawZState();
            state.Update(map, tiles, 1, 1, 0, true, false);
            Assert.Equal(expected, state.MaxZ);
        }
        finally { chunk.Destroy(); Chunk.StaticTileData = saved; }
    }

    [Theory]
    [InlineData(false, 20, false)] [InlineData(false, 20, true)]
    [InlineData(true, 127, false)] [InlineData(true, 127, true)]
    public void Explicit_None_Does_Not_Lower_The_Player_Cutoff(bool enabled, int expected, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.RoofRole, RoofRole = StaticRoofRole.None })], []));
        var tiles = session.Seam.Game.UO.FileManager.TileData.StaticData;
        var saved = Chunk.StaticTileData;
        Chunk.StaticTileData = tiles;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
        var chunk = map.LoadEmptyChunkForTest(0, 0);
        try
        {
            var s = Static.Create(world, 42, 0, 0);
            s.SetInWorldTile(1, 1, 20);
            var state = new MaxDrawZState();
            state.Update(map, tiles, 1, 1, 0, true, false);
            Assert.Equal(expected, state.MaxZ);
        }
        finally { chunk.Destroy(); Chunk.StaticTileData = saved; }
    }
}
