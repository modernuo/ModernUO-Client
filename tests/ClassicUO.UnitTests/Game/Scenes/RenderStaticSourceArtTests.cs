using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderStaticSourceArtTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void No_Facts_Emitter_Point_Uses_Source_Art_With_Either_Stump_Policy(bool enabled, bool stumps)
    {
        using var fixture = new SourceArtFixture(enabled, stumps);
        object[] args = [fixture.Source, 100, 200, 0, 0];
        Assert.True((bool)typeof(GameScene).GetMethod("EmitterLightPoint", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args));
        Assert.Equal(112, args[3]);
        Assert.Equal(114, args[4]);
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void No_Facts_Stumped_Emitter_Retains_Covering_Occluder(bool enabled, bool stumps)
    {
        using var fixture = new SourceArtFixture(enabled, stumps);
        var scene = new GameScene(fixture.Source.World);
        Set(scene, "_offset", new Point(-122, -222));
        Set(scene, "_maxZ", 127);
        var chunk = Chunk.Create(fixture.Source.World, 0, 0);
        try
        {
            var cover = Static.Create(fixture.Source.World, 42, 0, 1);
            cover.SetInWorldTile(1, 0, 20);
            cover.AlphaHue = 255;
            chunk.AddGameObject(cover, 1, 0);
            ((List<Chunk>)typeof(GameScene).GetField("_visibleChunks", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(scene)).Add(chunk);
            var light = new FrameLights.Entry { Source = fixture.Source, ID = 2, DrawX = 122, DrawY = 222 };
            object[] args = [light, -1000, -1000, 2000, 2000, false, 0u, null];
            var collect = typeof(GameScene).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
                .Single(m => m.Name == "CollectOccluders" && m.GetParameters().Length == 8);
            Assert.Equal(1, (int)collect.Invoke(scene, args));
            Assert.Equal(447937815u, args[6]);
        }
        finally { chunk.Destroy(); }
    }

    private static void Set(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

    // Reviewer 0x0C95 repro: a raw 100x200 source and 30x40 stump have different visible centres.
    private sealed class SourceArtFixture : IDisposable
    {
        private readonly GameSeam _seam = new();
        private readonly Settings _settings = Settings.GlobalSettings;
        private readonly StaticTiles[] _chunkData = Chunk.StaticTileData;
        internal readonly Static Source;

        internal SourceArtFixture(bool enabled, bool stumps)
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
            ProfileManager.CurrentProfile.TreeToStumps = stumps;
            var files = _seam.Game.UO.FileManager;
            const ushort tree = 0x0C95;
            ushort stump = Constants.TREE_REPLACE_GRAPHIC;
            files.TileData.StaticData[tree] = new StaticTiles { Height = 30, Layer = 2,
                Flags = TileFlag.Impassable | TileFlag.LightSource | TileFlag.Wall };
            files.TileData.StaticData[42] = new StaticTiles { Height = 10 };
            StaticFilters.Load(files.TileData);
            var sprites = new SpriteEntry[0x14000];
            sprites[tree + 0x4000] = new() { OrigW = 100, OrigH = 200, W = 100, H = 200 };
            sprites[stump + 0x4000] = new() { OrigW = 30, OrigH = 40, W = 30, H = 40 };
            sprites[42 + 0x4000] = new() { OrigW = 88, OrigH = 160, W = 88, H = 160 };
            files.Arts.SetTablesForTests(sprites);
            _seam.ResidentArt(tree, 100, 200);
            _seam.ResidentArt(stump, 30, 40);
            _seam.ResidentArt(42, 88, 160);
            var bounds = (Rectangle[])typeof(ClassicUO.Renderer.Arts.Art)
                .GetField("_realArtBounds", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_seam.Game.UO.Arts);
            bounds[tree] = new Rectangle(20, 30, 40, 80);
            bounds[stump] = new Rectangle(0, 0, 30, 40);
            bounds[42] = new Rectangle(0, 0, 88, 160);
            var picker = (ClassicUO.Renderer.PixelPicker)typeof(ClassicUO.Renderer.Arts.Art)
                .GetField("_picker", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_seam.Game.UO.Arts);
            var pixels = new uint[88 * 160];
            Array.Fill(pixels, 0xFFFFFFFFu);
            picker.Set(42, 88, 160, pixels);
            Chunk.StaticTileData = files.TileData.StaticData;
            Source = Static.Create(new World(), tree, 0, 0);
            Assert.True(StaticFilters.IsTree(tree, out _));
            Assert.Equal(default, StaticRenderFacts.For(Source));
        }

        public void Dispose()
        {
            Source.Destroy();
            Chunk.StaticTileData = _chunkData;
            Settings.GlobalSettings = _settings;
            _seam.Dispose();
        }
    }
}
