// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// The visible indices of all mesh layers in one buffer: written only when they changed, and each draw reads those of its
    /// own layer. <see cref="Seen"/> plays the calls to the device again and gives what each draw reads. It fails where a write
    /// touches what a draw since the last Discard reads, and where a draw reads what nobody wrote.
    /// </summary>
    [Collection(nameof(ChunkStaticTileDataCollection))]
    public sealed class MeshIndexBufferTests
    {
        private static readonly Func<UltimaBatcher2D, MeshLayer, int> DrawLayer = typeof(RenderLists).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(m => m.Name == "DrawMeshLayer" && !m.IsGenericMethod).CreateDelegate<Func<UltimaBatcher2D, MeshLayer, int>>();

        private readonly RecordingGfxDevice _gfx;
        private readonly UltimaBatcher2D _batcher;
        private readonly GfxTexture _a, _b;
        private readonly Dictionary<string, short?[]> _content = new();
        private readonly Dictionary<string, bool[]> _read = new();
        private int _writes, _discards;

        public MeshIndexBufferTests() => (_gfx, _batcher, _a, _b) = Device();

        private static (RecordingGfxDevice, UltimaBatcher2D, GfxTexture, GfxTexture) Device()
        {
            var gfx = new RecordingGfxDevice { NameByUse = true, RecordData = true };
            var batcher = new UltimaBatcher2D(gfx);
            GfxTexture a = gfx.CreateTexture(64, 64, GfxFormat.Rgba8), b = gfx.CreateTexture(64, 64, GfxFormat.Rgba8);
            batcher.SetHueTables(a, a);
            gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            gfx.Name(typeof(UltimaBatcher2D).GetField("_indexBuffer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(batcher), "sprites");
            gfx.Take();

            return (gfx, batcher, a, b);
        }

        private MeshLayer Layer(int count, MeshLayer layer = null)
        {
            layer ??= new MeshLayer();
            layer.Reset();
            layer.EnsureCapacity(count);

            return Fill(layer, count);
        }

        // without a reset, which would hide what the layer still has of before
        private MeshLayer Fill(MeshLayer layer, int count)
        {
            layer.Count = count;

            for (int i = 0; i < count; i++)
            {
                layer.WriteQuadAt(i, i < count / 2 ? _a : _b, new Rectangle(0, 0, 8, 8), i, i, new Vector3(0, 0, 1), 0);
            }

            layer.UploadVertexBuffer(_gfx);
            _gfx.Take();

            return layer;
        }

        private static void Show(MeshLayer layer, int from, int count)
        {
            layer.ResetVisibility();

            for (int i = from; i < from + count; i++)
            {
                layer.SetVisible(i, 255);
            }

            layer.BuildVisibleIndices();
        }

        private void Draw(params MeshLayer[] layers)
        {
            _batcher.Begin();

            foreach (MeshLayer layer in layers)
            {
                DrawLayer(_batcher, layer);
            }

            _batcher.End();
        }

        // per draw since the last call: the sprites it reads
        private List<int[]> Seen()
        {
            var draws = new List<int[]>();
            (_writes, _discards) = (0, 0);
            List<string> calls = _gfx.Take();

            for (int c = 0; c < calls.Count; c++)
            {
                if (calls[c].StartsWith("write:"))
                {
                    string[] p = calls[c].Substring(6).Split('@', '+', ',');
                    byte[] data = Convert.FromHexString(calls[++c].Substring(5));

                    if (p[0] == "sprites")
                    {
                        continue; // the batcher's own, after a reset
                    }

                    int start = int.Parse(p[1]) / 2;
                    ReadOnlySpan<short> indices = MemoryMarshal.Cast<byte, short>(data);

                    if (p[3] == "Discard" || !_content.ContainsKey(p[0]))
                    {
                        Assert.Equal("Discard", p[3]);
                        _discards++;
                        _content[p[0]] = new short?[1 << 18];
                        _read[p[0]] = new bool[1 << 18];
                    }

                    _writes++;

                    for (int i = 0; i < indices.Length; i++)
                    {
                        Assert.False(_read[p[0]][start + i], "written over the indices of an earlier draw");
                        _content[p[0]][start + i] = indices[i];
                    }
                }
                else if (calls[c].StartsWith("draw:"))
                {
                    string[] p = calls[c].Substring(5).Split('@', '+');
                    int first = int.Parse(p[2]), count = int.Parse(p[3]);
                    var sprites = new int[count / 6];
                    Assert.True(_content.ContainsKey(p[1]), "a draw from a buffer without content");

                    for (int i = 0; i < count; i++)
                    {
                        short? index = _content[p[1]][first + i];
                        Assert.True(index.HasValue, "a draw from indices nobody wrote");
                        _read[p[1]][first + i] = true;
                        Assert.Equal(new[] { 0, 1, 2, 1, 3, 2 }[i % 6], (ushort)index.Value % 4);
                        sprites[i / 6] = (ushort)index.Value / 4;
                    }

                    draws.Add(sprites);
                }
            }

            return draws;
        }

        private static IEnumerable<int> Sprites(int from, int count) => Enumerable.Range(from, count);

        [Fact]
        public void A_Standing_Frame_Writes_Nothing_And_A_Changed_Layer_Only_Its_Own()
        {
            MeshLayer[] layers = Enumerable.Range(0, 45).Select(_ => Layer(60)).ToArray();

            foreach (MeshLayer layer in layers)
            {
                Show(layer, 0, 20);
            }

            Draw(layers);
            Assert.Equal(45, Seen().Count);
            Assert.Equal(45, _writes);

            for (int frame = 0; frame < 3; frame++)
            {
                foreach (MeshLayer layer in layers)
                {
                    Show(layer, 0, 20);
                }

                Draw(layers);
                Assert.All(Seen(), d => Assert.Equal(Sprites(0, 20), d));
                Assert.Equal(0, _writes);
            }

            Show(layers[7], 3, 9);
            Draw(layers);
            List<int[]> seen = Seen();
            Assert.Equal(1, _writes);
            Assert.All(Enumerable.Range(0, 45), i => Assert.Equal(i == 7 ? Sprites(3, 9) : Sprites(0, 20), seen[i]));
        }

        [Fact]
        public void The_Same_Layer_With_Another_Visibility_In_One_Frame_Keeps_Both_Pictures()
        {
            MeshLayer layer = Layer(60);
            Show(layer, 0, 10);
            Draw(layer);
            Show(layer, 5, 3);
            Draw(layer);
            List<int[]> seen = Seen();
            Assert.Equal(Sprites(0, 10), seen[0]);
            Assert.Equal(Sprites(5, 3), seen[1]);
        }

        [Fact]
        public void A_Refused_Write_Draws_Nothing_And_Is_Tried_Again()
        {
            MeshLayer first = Layer(60), second = Layer(60);
            Show(first, 0, 10);
            Show(second, 2, 4);

            // the first write of a buffer, and one behind others
            foreach (MeshLayer layer in new[] { first, second })
            {
                int draws = _gfx.Draws;
                _gfx.RefuseWrites = true;
                Draw(layer);
                Draw(layer);
                Assert.Equal(draws, _gfx.Draws);
                _gfx.RefuseWrites = false;
                _gfx.Take();
                Draw(layer);
                Assert.Single(Seen());
                Assert.Equal(1, _writes);
            }

            Draw(first, second);
            List<int[]> seen = Seen();
            Assert.Equal(0, _writes);
            Assert.Equal(Sprites(0, 10), seen[0]);
            Assert.Equal(Sprites(2, 4), seen[1]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_Layer_Used_Again_Has_No_Old_Indices(bool soft)
        {
            MeshLayer layer = Layer(60);
            Show(layer, 0, 10);
            Draw(layer);
            Seen();

            if (soft)
            {
                layer.SoftReset(new MeshLayerPool(), 32); // trades its arrays for smaller ones
            }

            Layer(30, layer);
            Draw(layer); // nothing is visible yet
            Assert.Empty(Seen());
            Show(layer, 0, 10);
            Draw(layer);
            Assert.Equal(Sprites(0, 10), Assert.Single(Seen()));
            Assert.Equal(1, _writes);
        }

        [Fact]
        public void A_Set_From_The_Pool_Brings_No_Old_Indices()
        {
            var pool = new MeshLayerPool();
            MeshLayer giver = Layer(100), taker = Layer(60);
            Show(giver, 0, 10);
            Show(taker, 0, 10);
            Draw(giver, taker);
            Seen();

            giver.SoftReset(pool, 32);
            Assert.Equal(1, pool.SpareSets);
            taker.SoftReset();
            taker.EnsureCapacity(100, pool);
            Assert.Equal(1, pool.Reused); // the giver's arrays, with its visible indices in them

            // as many sprites as before, but others
            Show(Fill(giver, 30), 15, 10);
            Show(Fill(taker, 100), 20, 10);
            Draw(giver, taker);
            List<int[]> seen = Seen();
            Assert.Equal(new[] { 15, 16, 17, 18, 19, 20, 21, 22, 23, 24 }, seen.SelectMany(d => d).Take(10));
            Assert.Equal(new[] { 20, 21, 22, 23, 24, 25, 26, 27, 28, 29 }, seen.SelectMany(d => d).Skip(10));
            Assert.Equal(2, _writes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void After_A_Reset_Or_A_New_Device_Everything_Is_Written_Again(bool loss)
        {
            MeshLayer[] layers = { Layer(60), Layer(60), Layer(60) };

            foreach (MeshLayer layer in layers)
            {
                Show(layer, 0, 10);
            }

            Draw(layers);
            Draw(layers);
            Seen();
            Assert.Equal(3, _writes);

            if (loss)
            {
                _gfx.RaiseLoss();
            }
            else
            {
                _gfx.RaiseReset();
            }

            _gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            _content.Clear();
            _gfx.Take();
            Draw(layers);
            Assert.All(Seen(), d => Assert.Equal(Sprites(0, 10), d));
            Assert.Equal(3, _writes);
            Draw(layers);
            Seen();
            Assert.Equal(0, _writes);
        }

        [Fact]
        public void Two_Batchers_Do_Not_Take_Each_Others_Ranges()
        {
            MeshLayer one = Layer(60), two = Layer(60);
            var other = new UltimaBatcher2D(_gfx);
            other.SetHueTables(_a, _a);
            _gfx.Take();
            Show(one, 0, 10);
            Show(two, 20, 10);
            Draw(one);

            // the other batcher's buffer has the same generation, and other indices in this place
            other.Begin();
            DrawLayer(other, two);
            DrawLayer(other, one);
            other.End();
            Draw(one);
            List<int[]> seen = Seen();
            Assert.Equal(new[] { 0, 20, 0, 0 }, seen.Select(d => d[0]));
            Assert.Equal(4, _writes);
        }

        // ---- the end of the buffer ----

        private int Capacity => _batcher.MeshIndices.Capacity;

        // leaves room for fewer than 10 sprites; the first layers of the buffer keep their ranges
        private void FillUp()
        {
            MeshLayer filler = Layer(2000);

            for (int i = 0; Capacity - _batcher.MeshIndices.Used >= 60; i++)
            {
                int used = _batcher.MeshIndices.Used;
                Show(filler, i & 1, Math.Min((Capacity - used) / 6 - 1, 1990));
                Draw(filler);
                Seen(); // the device keeps what it recorded until then
                Assert.Equal(0, _discards);
                Assert.True(_batcher.MeshIndices.Used > used, "the buffer does not fill"); // or this would never end
            }
        }

        [Fact]
        public void A_Wrap_Within_A_Frame_Keeps_The_Draws_Before_It()
        {
            MeshLayer before = Layer(60), changed = Layer(60), after = Layer(60);
            Show(before, 0, 10);
            Show(changed, 0, 10);
            Show(after, 5, 10);
            Draw(before, changed, after);
            Seen();
            FillUp();

            Show(changed, 32, 12);
            Draw(before, changed, after);
            List<int[]> seen = Seen(); // checks that no draw lost its indices
            Assert.Equal(Sprites(0, 10), seen[0]);
            Assert.Equal(Sprites(32, 12), seen[1]);
            Assert.Equal(Sprites(5, 10), seen[2]);
            Assert.Equal((2, 1), (_writes, _discards)); // the changed one and the one after it

            // the one before writes again in the next frame, and then nothing more
            Draw(before, changed, after);
            seen = Seen();
            Assert.Equal(Sprites(0, 10), seen[0]);
            Assert.Equal((1, 0), (_writes, _discards));
            Draw(before, changed, after);
            Seen();
            Assert.Equal(0, _writes);
        }

        // the land surface pass draws the land once more
        [Fact]
        public void A_Layer_Drawn_Twice_With_The_Wrap_Between_Has_The_Same_Picture_Twice()
        {
            MeshLayer land = Layer(60), statics = Layer(60);
            Show(land, 0, 10);
            Show(statics, 0, 10);
            Draw(land, statics);
            Draw(land, land);
            Seen();
            Assert.Equal(2, _writes);
            FillUp();

            Show(statics, 32, 12);
            Draw(land, statics, land);
            List<int[]> seen = Seen();
            Assert.Equal(Sprites(0, 10), seen[0]);
            Assert.Equal(Sprites(32, 12), seen[1]);
            Assert.Equal(Sprites(0, 10), seen[2]);
            Assert.Equal((2, 1), (_writes, _discards));
            Draw(land, statics, land);
            Seen();
            Assert.Equal(0, _writes);
        }

        [Fact]
        public void A_Refused_Discard_Forgets_All_Ranges()
        {
            MeshLayer kept = Layer(60), changed = Layer(60);
            Show(kept, 0, 10);
            Show(changed, 0, 10);
            Draw(kept, changed);
            Seen();
            FillUp();
            Show(changed, 32, 12);
            _gfx.RefuseWrites = true;
            Draw(changed);
            Draw(kept);
            _gfx.RefuseWrites = false;
            _gfx.Take();
            Draw(kept, changed);
            List<int[]> seen = Seen();
            Assert.Equal(Sprites(0, 10), seen[0]);
            Assert.Equal(Sprites(32, 12), seen[1]);
            Assert.Equal((2, 1), (_writes, _discards));
        }

        [Theory]
        [InlineData(0, 32768)] // the smallest: 64 KiB
        [InlineData(8192, 32768)]
        [InlineData(8193, 65536)]
        [InlineData(52000, 262144)] // a full town view: 512 KiB
        [InlineData(1048576, 4194304)] // 8 MiB, the largest by the rule of four
        [InlineData(2000000, 4194304)] // still more than twice
        [InlineData(2097153, 8388608)] // never less than twice
        public void The_Size_Is_Four_Views_And_Never_Less_Than_Two(int visible, int capacity)
        {
            Assert.Equal(capacity, MeshIndexBuffer.CapacityFor(visible));
        }

        [Fact]
        public void Growing_Makes_A_New_Generation_And_It_Never_Shrinks()
        {
            MeshLayer layer = Layer(60);
            Show(layer, 0, 10);
            Draw(layer);
            Seen();
            Assert.Equal(32768, Capacity);
            _batcher.MeshIndices.Reserve(60);
            Draw(layer);
            Seen();
            Assert.Equal(0, _writes);

            _batcher.MeshIndices.Reserve(20000);
            Assert.Equal(131072, Capacity);
            Draw(layer);
            Assert.Equal(Sprites(0, 10), Assert.Single(Seen()));
            Assert.Equal(1, _writes);
            _batcher.MeshIndices.Reserve(60);
            Assert.Equal(131072, Capacity);

            // a layer that nobody reserved for: another buffer between two draws, and the third draw needs its indices there too
            const int part = MeshLayer.SpritesPerBuffer, count = 22000;
            MeshLayer large = Layer(count);
            Show(large, 0, count);
            GfxBuffer before = _batcher.MeshIndices.Buffer;
            Draw(layer, large, layer);
            Assert.NotSame(before, _batcher.MeshIndices.Buffer);
            Assert.True(Capacity > 131072);
            List<int[]> seen = Seen();
            Assert.Equal(Sprites(0, 10), seen[0]);
            Assert.Equal(Enumerable.Range(0, part).Concat(Enumerable.Range(0, count - part)), seen.Skip(1).SkipLast(1).SelectMany(d => d)); // each part counts from 0
            Assert.Equal(Sprites(0, 10), seen[^1]);
        }

        [Fact]
        public void The_World_Reserves_For_All_Its_Layers()
        {
            using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
            var world = new ClassicUO.Game.World();
            var chunks = new List<ClassicUO.Game.Map.Chunk>();

            for (int i = 0; i < 3; i++)
            {
                var chunk = new ClassicUO.Game.Map.Chunk(world);
                Show(Layer(600, chunk.Mesh.Land), 0, 500);
                Show(Layer(600, chunk.Mesh.Statics), 100, 400);
                chunks.Add(chunk);
            }

            var lists = new RenderLists();
            _batcher.Begin();
            Assert.Equal(2700, lists.DrawRenderLists<Uo.Render.OrdinarySubmission>(_batcher, sbyte.MaxValue, chunks, 0, 0, null));
            _batcher.End();
            Assert.Equal(MeshIndexBuffer.CapacityFor(2700 * 6), Capacity);
            Assert.True(Capacity > MeshIndexBuffer.CapacityFor(500 * 6)); // more than the largest layer alone would get
            Assert.Equal(2700, Seen().Sum(d => d.Length));
            Assert.Equal((6, 1), (_writes, _discards));
        }

        // every layer changes in every frame, as while walking: a view of the rule of four, and the one with the least room of all
        [Theory]
        [InlineData(60, 3)]
        [InlineData(290, 6)]
        public void A_Very_Large_View_Does_Not_Wrap_In_Every_Frame(int layers, int most)
        {
            _gfx.RecordData = false;
            MeshIndexBuffer buffer = _batcher.MeshIndices;
            var indices = new short[7200];
            var ranges = new MeshIndexRange[layers];
            int wraps = 0;

            for (int frame = 0; frame < 12; frame++)
            {
                Array.Clear(ranges);
                int discards = Frame().Count(c => c.EndsWith("Discard"));
                Assert.InRange(discards, 0, 1);
                wraps += discards;
            }

            Assert.InRange(wraps, 1, most);

            // standing, it writes nothing after the frame that follows a wrap
            Frame();
            Assert.Empty(Frame());

            List<string> Frame()
            {
                buffer.Reserve(layers * indices.Length);

                for (int i = 0; i < layers; i++)
                {
                    Assert.True(buffer.Place(indices, ref ranges[i]));
                }

                return _gfx.Take().Where(c => c.StartsWith("write:")).ToList();
            }
        }

        [Fact]
        public void A_Frame_Allocates_Nothing()
        {
            _gfx.Record = false;
            _gfx.RecordData = false;
            MeshLayer[] layers = Enumerable.Range(0, 20).Select(_ => Layer(200)).ToArray();

            void Frame(int frame)
            {
                foreach (MeshLayer layer in layers)
                {
                    Show(layer, frame & 1, 199);
                }

                _batcher.MeshIndices.Reserve(20 * 199 * 6);
                _batcher.Begin();

                foreach (MeshLayer layer in layers)
                {
                    DrawLayer(_batcher, layer);
                }

                _batcher.End();
            }

            for (int i = 0; i < 100; i++)
            {
                Frame(i);
            }

            // wraps several times
            AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    Frame(i);
                }
            });
        }
    }
}
