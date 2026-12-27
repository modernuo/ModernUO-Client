// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Animations;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Game.Scenes;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Xunit;
using MapT = ClassicUO.Game.Map.Map;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// How often the retained meshes make a buffer and write one: once when they are built, once when something changed, never in
    /// a standing frame. The numbers are those of the code before the buffers went through GfxDevice, where each write was one
    /// SetDataPointerEXT. With CUO_FRAMESTATS=1 the counters of FrameStats must agree.
    /// </summary>
    [Collection(nameof(ChunkStaticTileDataCollection))]
    public sealed class RetainedMeshUploadTests : IDisposable
    {
        private const int Sprite = 4 * 48; // the vertices of one sprite
        private readonly StaticTiles[] _tiles = Chunk.StaticTileData;
        private readonly int _freedEpoch = AtlasPageClock.FreedEpoch;
        private readonly RecordingGfxDevice _gfx = new();

        public RetainedMeshUploadTests() => UltimaBatcher2D.ResetFrameCounters();

        public void Dispose()
        {
            Chunk.StaticTileData = _tiles;
            AtlasPageClock.FreedEpoch = _freedEpoch;
        }

        // the buffers made and written since the last call: "+vertices 384", "vertices 384"
        private void Expect(params string[] expected)
        {
            var seen = new List<string>();

            foreach (string call in _gfx.Take())
            {
                if (call.StartsWith("buffer:"))
                {
                    string[] p = call.Substring(7).Split(',');
                    Assert.Equal("dynamic", p[2]);
                    seen.Add($"+{p[0]} {p[1]}");
                }
                else if (call.StartsWith("write:"))
                {
                    Assert.EndsWith(",Discard", call);
                    seen.Add("write " + call.Substring(call.IndexOf('+') + 1).Split(',')[0]);
                }
            }

            Assert.Equal(expected, seen);
        }

        // name, bytes since the last look
        private static void Counted(ref int counter, int bytes)
        {
            Assert.Equal(UltimaBatcher2D.CollectFrameStats ? bytes : 0, counter);
            counter = 0;
        }

        // ---- a mesh layer ----

        private static void Fill(MeshLayer layer, int count, GfxTexture a, GfxTexture b)
        {
            layer.Reset();
            layer.EnsureCapacity(count);
            layer.Count = count;

            for (int i = 0; i < count; i++)
            {
                layer.WriteQuadAt(i, i < count / 2 ? a : b, new Rectangle(0, 0, 8, 8), i, i, new Vector3(0, 0, 1), 0);
            }
        }

        private int Frame(UltimaBatcher2D batcher, MeshLayer layer, int visible, byte firstAlpha = 255)
        {
            layer.ResetVisibility();
            layer.ResetAlpha();

            for (int i = 0; i < visible; i++)
            {
                layer.SetVisible(i, i == 0 ? firstAlpha : (byte)255);
            }

            layer.BuildVisibleIndices();
            batcher.Begin();
            batcher.SetWorldOffset(3, 4);
            int before = _gfx.Draws;
            typeof(RenderLists).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(m => m.Name == "DrawMeshLayer" && !m.IsGenericMethod).Invoke(null, new object[] { batcher, layer });
            batcher.ResetWorldOffset();
            batcher.End();

            return _gfx.Draws - before;
        }

        [Fact]
        public void A_Mesh_Layer_Is_Written_When_It_Is_Built_And_When_It_Changed()
        {
            var batcher = new UltimaBatcher2D(_gfx);
            GfxTexture a = _gfx.CreateTexture(64, 64, GfxFormat.Rgba8), b = _gfx.CreateTexture(64, 64, GfxFormat.Rgba8);
            batcher.SetHueTables(a, a);
            _gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            var layer = new MeshLayer();
            _gfx.Take();

            Fill(layer, 100, a, b);
            layer.UploadVertexBuffer(_gfx);
            Expect($"+QuadVertices {100 * Sprite}", $"write {100 * Sprite}");
            Counted(ref UltimaBatcher2D.FrameMeshBuildBytes, 100 * Sprite);

            // the indices of the visible sprites go to the shared buffer in every frame, also in a standing one
            Assert.Equal(2, Frame(batcher, layer, 80));
            Expect("+Indices16 2048", "write 960");
            Assert.Equal(1, Frame(batcher, layer, 40));
            Expect("write 480");
            Frame(batcher, layer, 40);
            Expect("write 480");
            Counted(ref UltimaBatcher2D.FrameMeshIndexBytes, 960 + 480 + 480);

            // nothing visible
            Assert.Equal(0, Frame(batcher, layer, 0));
            Expect();
            Counted(ref UltimaBatcher2D.FrameMeshAlphaBytes, 0);

            // a fade: once per step, once back, all vertices
            Frame(batcher, layer, 40, 100);
            Expect($"write {100 * Sprite}", "write 480");
            Frame(batcher, layer, 40, 100);
            Expect("write 480");
            Frame(batcher, layer, 40);
            Expect($"write {100 * Sprite}", "write 480");
            layer.SetHue(5, 7, 1);
            layer.SetHue(6, 7, 1);
            Frame(batcher, layer, 40);
            Expect($"write {100 * Sprite}", "write 480");
            layer.SetHue(5, 7, 1);
            Frame(batcher, layer, 40);
            Expect("write 480");
            Counted(ref UltimaBatcher2D.FrameMeshAlphaBytes, 3 * 100 * Sprite);

            // a buffer is made again only for more sprites; more indices than the shared one holds
            Fill(layer, 90, a, b);
            layer.UploadVertexBuffer(_gfx);
            Expect($"write {90 * Sprite}");
            Fill(layer, 400, a, b);
            layer.UploadVertexBuffer(_gfx);
            Expect($"+QuadVertices {400 * Sprite}", $"write {400 * Sprite}");
            Frame(batcher, layer, 400);
            Expect("+Indices16 4800", "write 4800");

            // the device keeps the buffers over a reset
            _gfx.RaiseReset();
            _gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            Frame(batcher, layer, 400);
            Expect("write 4800");

            layer.Reset();
            layer.UploadVertexBuffer(_gfx);
            Expect();
        }

        [Fact]
        public void A_Mesh_Layer_Whose_Write_Was_Refused_Is_Written_Before_It_Is_Drawn()
        {
            var batcher = new UltimaBatcher2D(_gfx);
            GfxTexture a = _gfx.CreateTexture(64, 64, GfxFormat.Rgba8);
            batcher.SetHueTables(a, a);
            _gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            var layer = new MeshLayer();
            Fill(layer, 100, a, a);
            _gfx.RefuseWrites = true;
            layer.UploadVertexBuffer(_gfx);
            Assert.Equal(0, Frame(batcher, layer, 40));
            _gfx.RefuseWrites = false;
            _gfx.Take();
            Assert.Equal(1, Frame(batcher, layer, 40));
            Expect($"write {100 * Sprite}", "+Indices16 2048", "write 480"); // no indices were made for vertices that were not there

            _gfx.RefuseWrites = true;
            Assert.Equal(0, Frame(batcher, layer, 40, 100)); // a fade
            _gfx.RefuseWrites = false;
            _gfx.Take();
            Frame(batcher, layer, 40, 100);
            Expect($"write {100 * Sprite}", "write 480");
            Frame(batcher, layer, 40, 100);
            Expect("write 480");
        }

        // ---- a chunk mesh ----

        [Fact]
        public void A_Chunk_Mesh_Is_Written_Once_Per_Build()
        {
            const ushort LandArt = 3, StaticArt = 0x0E75;
            using var seam = new GameSeam();
            Chunk.StaticTileData = seam.Game.UO.FileManager.TileData.StaticData;
            (ArtLoader arts, _) = DynamicSpriteTests.ArtFixture();
            seam.Game.UO.FileManager.Arts.SetTablesForTests(arts.PackSpriteEntries);
            seam.ResidentArt(StaticArt, 44, 60);
            // the land's art comes before that of the statics in one table
            seam.Game.UO.Arts.SetResidentForTests(unchecked(LandArt - 0x4000u), TestTexture.New(), 44, 44);

            var world = new World();
            Chunk chunk = new MapT(world, 0, 4, 4).LoadEmptyChunkForTest(0, 0);
            ChunkMesh mesh = chunk.Mesh;

            for (int i = 0; i < 8; i++)
            {
                var land = Land.Create(world, LandArt);
                land.AllowedToDraw = true;
                Place(chunk, land, i, 0);
            }

            Static last = null;

            for (int i = 0; i < 5; i++)
            {
                last = new Static(world) { Graphic = StaticArt, AllowedToDraw = true };
                Place(chunk, last, i, 1);
            }

            mesh.IsDirty = true;
            mesh.Build(chunk, world, _gfx);
            Assert.Equal((8, 5, false), (mesh.Land.Count, mesh.Statics.Count, mesh.IsDirty));
            Expect($"+QuadVertices {8 * Sprite}", $"write {8 * Sprite}", $"+QuadVertices {5 * Sprite}", $"write {5 * Sprite}");
            Counted(ref UltimaBatcher2D.FrameMeshBuildBytes, 13 * Sprite);

            // a static goes away: both layers are written, into the buffers they have
            last.AllowedToDraw = false;
            mesh.Build(chunk, world, _gfx);
            Expect($"write {8 * Sprite}", $"write {4 * Sprite}");
            Counted(ref UltimaBatcher2D.FrameMeshBuildBytes, 12 * Sprite);

            // one more than ever before
            last.AllowedToDraw = true;
            Place(chunk, new Static(world) { Graphic = StaticArt, AllowedToDraw = true }, 6, 1);
            mesh.Build(chunk, world, _gfx);
            Expect($"write {8 * Sprite}", $"+QuadVertices {6 * Sprite}", $"write {6 * Sprite}");
            UltimaBatcher2D.ResetFrameCounters();

            // the atlas gives up the statics' page; the mesh is built again as the draw walk does it
            Assert.False(mesh.HoldsFreedPage(AtlasPageClock.FreedEpoch));
            mesh.Statics.Textures[0].Dispose();
            AtlasPageClock.FreedEpoch++;
            Assert.True(mesh.HoldsFreedPage(AtlasPageClock.FreedEpoch));
            Expect();
            seam.ResidentArt(StaticArt, 44, 60);
            mesh.Build(chunk, world, _gfx);
            Expect($"write {8 * Sprite}", $"write {6 * Sprite}");
            Counted(ref UltimaBatcher2D.FrameMeshBuildBytes, 14 * Sprite);

            // back to the chunk pool and out again: the buffers stay
            mesh.SoftClear(world.MeshPool);
            Expect();
            mesh.Build(chunk, world, _gfx);
            Expect($"write {8 * Sprite}", $"write {6 * Sprite}");

            mesh.Clear();
            Assert.Null(mesh.Land.VertexBuffer);
            mesh.Build(chunk, world, _gfx);
            Expect($"+QuadVertices {8 * Sprite}", $"write {8 * Sprite}", $"+QuadVertices {6 * Sprite}", $"write {6 * Sprite}");
        }

        private static void Place(Chunk chunk, GameObject obj, int x, int y)
        {
            obj.X = (ushort)x;
            obj.Y = (ushort)y;
            chunk.AddGameObject(obj, x, y);
        }

        // ---- the item cache ----

        [Fact]
        public void The_Item_Cache_Is_Written_When_It_Was_Built_Or_The_Device_Was_Reset()
        {
            const int Instance = LegacySpriteInstance.SIZE_IN_BYTES;
            var world = new World();
            var chunk = new Chunk(world);
            Item item = LegacyChunkItemEligibilityTests.Ground(world, chunk);
            (ArtLoader arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new LegacyChunkItemBufferTests.Atlas();
            ItemSpriteInput input = DynamicSpriteTests.ItemCase("plain");
            using var cache = new LegacyItemCache();
            uint pass = 0;

            void Build(int items)
            {
                cache.BeginBuild();

                for (int i = 0; i < items; i++)
                {
                    Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700 + i, 300, 1, false, 18));
                }

                cache.SetSource(atlas, 1);
                cache.Commit(chunk, 1, ++pass, 0);
            }

            Build(2);
            string made = $"+SpriteInstances {cache.Instances.Length * Instance}";
            Assert.True(cache.EnsureBuffer(_gfx));
            Expect(made, $"write {2 * Instance}");
            Counted(ref UltimaBatcher2D.FrameInstanceBytes, 2 * Instance);
            Counted(ref UltimaBatcher2D.FrameUploadCalls, UltimaBatcher2D.CollectFrameStats ? 1 : 0);

            // every item of the chunk asks for the buffer in every frame
            Assert.True(cache.EnsureBuffer(_gfx) && cache.EnsureBuffer(_gfx));
            Expect();

            // a change: nothing until it is built again
            cache.Invalidate();
            Assert.False(cache.EnsureBuffer(_gfx));
            Expect();
            Build(3);
            Assert.True(cache.EnsureBuffer(_gfx) && cache.EnsureBuffer(_gfx));
            Expect($"write {3 * Instance}");

            // the atlas gives up the page
            atlas.Info.Texture.Dispose();
            AtlasPageClock.FreedEpoch++;
            Assert.False(cache.ValidateResources(atlas, 1));
            Assert.False(cache.EnsureBuffer(_gfx));
            Expect();
            atlas = new LegacyChunkItemBufferTests.Atlas();
            Build(3);
            Assert.True(cache.EnsureBuffer(_gfx));
            Expect($"write {3 * Instance}");
            UltimaBatcher2D.ResetFrameCounters();

            // the device was reset: the same instances into a new buffer, once
            GfxBuffer old = cache.Buffer;
            _gfx.RaiseReset();
            Assert.True(cache.EnsureBuffer(_gfx) && cache.EnsureBuffer(_gfx));
            Assert.True(old.IsDisposed);
            Expect(made, $"write {3 * Instance}");
            Counted(ref UltimaBatcher2D.FrameInstanceBytes, 3 * Instance);

            // no items: no buffer
            Build(0);
            Assert.True(cache.EnsureBuffer(_gfx));
            Assert.Null(cache.Buffer);
            Expect();

            // the chunk goes and comes back
            Build(1);
            Assert.True(cache.EnsureBuffer(_gfx));
            Expect(made, $"write {Instance}");

            // refused: the items are drawn one by one, and the buffer is written at the next question
            Build(2);
            _gfx.RefuseWrites = true;
            Assert.False(cache.EnsureBuffer(_gfx));
            _gfx.RefuseWrites = false;
            _gfx.Take();
            Assert.True(cache.EnsureBuffer(_gfx) && cache.EnsureBuffer(_gfx));
            Expect($"write {2 * Instance}");
            cache.Reset();
            Assert.Null(cache.Buffer);
            Build(1);
            Assert.True(cache.EnsureBuffer(_gfx));
            Expect($"+SpriteInstances {cache.Instances.Length * Instance}", $"write {Instance}");
        }
    }
}
