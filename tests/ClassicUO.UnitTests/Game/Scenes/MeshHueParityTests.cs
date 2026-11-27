// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    [Collection("SpanBuffersCollection")]
    public sealed class MeshHueParityTests : IDisposable
    {
        private delegate void MeshHue(GameObject obj, int hue, out float x, out float y);
        private delegate void StaticHue(out ushort hue, out bool partial);
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly GameSeam _seam = new();
        private readonly World _world = new();
        private readonly GameScene _scene;
        private readonly MeshHue _meshHue;

        public MeshHueParityTests()
        {
            _world.CreatePlayer(1, Array.Empty<SkillEntry>());
            _scene = new GameScene(_world);
            _meshHue = typeof(GameScene).GetMethod("MeshHueOf", Private).CreateDelegate<MeshHue>(_scene);
            ProfileManager.CurrentProfile.NoColorObjectsOutOfRange = false;
            ProfileManager.CurrentProfile.EnableBlackWhiteEffect = false;
            ProfileManager.CurrentProfile.HighlightGameObjects = false;
        }

        public void Dispose() => _seam.Dispose();

        private Func<Vector3> Classic(GameObject obj)
        {
            if (obj is Static s)
            {
                var drawHue = typeof(Static).GetMethod("GetDrawHue", Private).CreateDelegate<StaticHue>(s);
                return () =>
                {
                    drawHue(out ushort hue, out bool partial);
                    return ShaderHueTranslator.GetHueVector(hue, partial, 1f);
                };
            }

            return typeof(Multi).GetMethod("GetDrawHue", Private).CreateDelegate<Func<Vector3>>(obj);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void Every_static_and_multi_hue_matches_the_classic_draw(bool multi, bool partial)
        {
            Client.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles
            {
                Flags = partial ? TileFlag.PartialHue : 0
            };
            TileListObject obj = multi ? new Multi(_world) { Graphic = 1 } : new Static(_world) { Graphic = 1 };
            Func<Vector3> classic = Classic(obj);

            for (int hue = 0; hue <= ushort.MaxValue; hue++)
            {
                obj.Hue = (ushort)hue;
                Vector3 expected = classic();
                _meshHue(obj, hue, out float x, out float y);
                Assert.True(x == expected.X && y == expected.Y,
                    $"hue=0x{hue:X4} multi={multi} partial={partial}: expected={expected.X},{expected.Y} actual={x},{y}");
            }
        }

        [Theory]
        [InlineData(0, false, 0, 0)]
        [InlineData(0, true, 0, 0)]
        [InlineData(1, false, 0, 1)]
        [InlineData(1, true, 0, 2)]
        [InlineData(0x4000, false, 0x4000, 7)]
        [InlineData(0x4001, true, 0x4001, 7)]
        [InlineData(0x8000, true, 0, 0)]
        [InlineData(0x8001, false, 0, 2)]
        [InlineData(0xC001, false, 0x4001, 7)]
        [InlineData(0xFFFF, true, 0x7FFF, 7)]
        public void Special_hue_flags_keep_their_shader_semantics(int hue, bool partial, float expectedX, float expectedY)
        {
            Client.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles
            {
                Flags = partial ? TileFlag.PartialHue : 0
            };
            var obj = new Static(_world) { Graphic = 1 };
            _meshHue(obj, hue, out float x, out float y);
            Assert.Equal(expectedX, x);
            Assert.Equal(expectedY, y);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Range_and_death_replace_special_hues_and_clear_tile_partial(bool multi)
        {
            Client.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles { Flags = TileFlag.PartialHue };
            TileListObject obj = multi ? new Multi(_world) { Graphic = 1 } : new Static(_world) { Graphic = 1 };
            obj.X = 30;
            Func<Vector3> classic = Classic(obj);
            ProfileManager.CurrentProfile.EnableBlackWhiteEffect = true;

            foreach (bool dead in new[] { false, true })
            foreach (bool range in new[] { false, true })
            {
                _world.Player.IsDead = dead;
                ProfileManager.CurrentProfile.NoColorObjectsOutOfRange = range;
                for (int hue = 0; hue <= ushort.MaxValue; hue++)
                {
                    obj.Hue = (ushort)hue;
                    Vector3 expected = classic();
                    _meshHue(obj, hue, out float x, out float y);
                    Assert.Equal(expected.X, x);
                    Assert.Equal(expected.Y, y);
                    if (range || dead)
                    {
                        Assert.Equal(range ? 0x38A : 0x38D, x);
                        Assert.Equal(1f, y);
                    }
                }
            }
        }

        [Theory]
        [InlineData(false, 0, 0, 0)]
        [InlineData(true, 0, 0, 5)]
        [InlineData(false, 1, 0, 1)]
        [InlineData(true, 1, 0, 6)]
        [InlineData(false, 0x4001, 0x4000, 1)]
        [InlineData(true, 0x4001, 0x4000, 6)]
        [InlineData(false, 0x8000, 0x7FFF, 1)]
        [InlineData(true, 0x8000, 0x7FFF, 6)]
        [InlineData(true, 0x38B, 0x38A, 6)]
        [InlineData(true, 0x38E, 0x38D, 6)]
        public void Land_keeps_the_classic_land_draw_translation(bool stretched, int hue, float expectedX, float expectedY)
        {
            var land = Land.NewForRecycler(_world);
            land.IsStretched = stretched;
            _meshHue(land, hue, out float x, out float y);
            Assert.Equal(expectedX, x);
            Assert.Equal(expectedY, y);
        }

        [Fact]
        public void Translating_every_hue_allocates_nothing()
        {
            var obj = new Static(_world) { Graphic = 1 };
            for (int hue = 0; hue <= ushort.MaxValue; hue++)
                _meshHue(obj, hue, out _, out _);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int hue = 0; hue <= ushort.MaxValue; hue++)
                _meshHue(obj, hue, out _, out _);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0, allocated);
        }

        [Fact]
        public void Epoch_changes_and_highlight_restoration_preserve_special_hues()
        {
            var obj = new Static(_world) { Graphic = 1, Hue = 0x4001, MeshSpriteIndex = 0, X = 30 };
            var layer = new MeshLayer();
            layer.EnsureCapacity(1);
            layer.Count = 1;
            var begin = typeof(GameScene).GetMethod("BeginMeshHueFrame", Private).CreateDelegate<Action>(_scene);
            var apply = typeof(GameScene).GetMethod("ApplyMeshHue", Private).CreateDelegate<Action<GameObject, MeshLayer>>(_scene);

            void Check(float expectedX, float expectedY)
            {
                begin();
                apply(obj, layer);
                layer.GetHue(0, out float x, out float y);
                Assert.Equal(expectedX, x);
                Assert.Equal(expectedY, y);
            }

            Check(0x4001, 7);
            long key = layer.HueKeyAt(0);
            Check(0x4001, 7);
            Assert.Equal(key, layer.HueKeyAt(0));
            layer.SetHue(0, 19, 1);
            Check(0x4001, 7);
            ProfileManager.CurrentProfile.NoColorObjectsOutOfRange = true;
            Check(0x38A, 1);
            ProfileManager.CurrentProfile.NoColorObjectsOutOfRange = false;
            ProfileManager.CurrentProfile.EnableBlackWhiteEffect = true;
            _world.Player.IsDead = true;
            Check(0x38D, 1);
            _world.Player.IsDead = false;
            Check(0x4001, 7);
            obj.Hue = 0x8001;
            Check(0, 2);
            obj.Hue = 0x8000;
            Check(0, 0);
        }
    }
}
