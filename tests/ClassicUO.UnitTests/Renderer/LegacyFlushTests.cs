using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.TestSupport;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    // The batcher's flush, instance, resident, world-offset, direct, recorded and land paths against the recording device: the
    // buffer writes and the draws in order, each draw with all state it uses (RecordingGfxDevice.Seen). The lists were taken from
    // the batcher that drew with FNA itself. legacy_flush_lazy must not change a list; legacy_small_flush turns instances to quads.
    public sealed class LegacyFlushTests
    {
        // FNA's side of the batcher's seam, as calls on the recording device: a draw uses what was applied before it.
        private sealed class Seam : IBatcherDeviceSeam
        {
            public readonly RecordingGfxDevice Device;
            public readonly Dictionary<object, GfxBuffer> Buffers = new(ReferenceEqualityComparer.Instance);
            public bool Hue = true;
            private BlendState _blend;
            private DepthStencilState _depth;
            private SamplerState _sampler;
            private GfxProgram _current, _applied;
            private GfxUniforms _uniforms, _committed;
            private object _indices, _stream0, _stream1;
            private int _instanceOffset;

            public Seam(RecordingGfxDevice device) => Device = device;

            public bool HueSelected => Hue;
            public void States(BlendState blend, DepthStencilState stencil, RasterizerState rasterizer, SamplerState sampler) => (_blend, _depth, _sampler) = (blend, stencil, sampler);
            public void World(in Matrix value) => _uniforms.WorldMatrix = value;
            public void Projection(Vector2 viewport, in Matrix transform) => (_uniforms.ViewportSize, _uniforms.MatrixTransform) = (viewport, transform);
            public void Brightlight(float value) => _uniforms.Brightlight = value;
            public void Radius(float value) => _uniforms.CircleOfTransparencyRadius = value;
            public void Indices(IndexBuffer buffer) => _indices = buffer;
            public void Stream(VertexBuffer buffer) => (_stream0, _stream1) = (buffer, null);
            public void Streams(VertexBufferBinding[] b) => (_stream0, _stream1, _instanceOffset) = (b[0].VertexBuffer, b[1].VertexBuffer, b[1].VertexOffset);
            public void Texture(GfxTexture texture) => Device.Bind(0, texture, _sampler == SamplerState.LinearClamp ? GfxSampler.LinearClamp : GfxSampler.PointClamp);

            public void ApplyPass()
            {
                if (!Device.RecordSeen) return; // the allocation test

                _current.Should().Be(GfxProgram.Hue, "the selected technique must be current when its pass is applied");
                (_applied, _committed) = (GfxProgram.Hue, _uniforms);
            }

            public void ApplyInstanced()
            {
                if (!Device.RecordSeen) return; // the allocation test

                _current = GfxProgram.HueInstanced;
                (_applied, _committed) = (_current, _uniforms);
            }

            public void RestoreTechnique() => _current = GfxProgram.Hue;

            public void BufferData(VertexBuffer buffer, int offsetBytes, int bytes, SetDataOptions hint)
            {
                if (Device.RecordSeen) Device.Write(Buffers[buffer], offsetBytes, new byte[bytes], hint == SetDataOptions.Discard ? GfxWrite.Discard : GfxWrite.Append);
            }

            private void Apply()
            {
                GfxBlend blend = _blend == BlendState.AlphaBlend ? GfxBlend.AlphaBlend : _blend == BlendState.Additive ? GfxBlend.Additive : _blend == BlendState.Opaque ? GfxBlend.Opaque : throw new InvalidOperationException();
                GfxDepth depth = _depth == DepthStencilState.Default ? GfxDepth.ReadWrite : _depth == DepthStencilState.DepthRead ? GfxDepth.Read : _depth.DepthBufferEnable ? throw new InvalidOperationException() : GfxDepth.Off;
                Device.SetPipeline(_applied, blend, depth, 0);
                Device.SetUniforms(_committed);
                Device.SetScissor(GfxClip.None, default);
                Device.Bind(1, null, GfxSampler.PointClamp);
                Device.Bind(2, null, GfxSampler.PointClamp);
            }

            public void DrawIndexed(int baseVertex, int numVertices, int startIndex, int primitiveCount)
            {
                if (!Device.RecordSeen) return; // the allocation test

                Apply();
                _stream1.Should().BeNull();
                Device.DrawIndexed(Buffers[_stream0], Buffers[_indices], baseVertex / 4 * 6 + startIndex, primitiveCount * 3); // the base vertex as first index
            }

            public void DrawInstanced(int instances)
            {
                if (!Device.RecordSeen) return; // the allocation test

                Apply();
                Device.DrawInstanced(Buffers[_stream1], _instanceOffset, instances);
            }
        }

        private static readonly Type B = typeof(UltimaBatcher2D);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_numInstances")]
        private static extern ref int NumInstances(UltimaBatcher2D batcher);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_numSprites")]
        private static extern ref int NumSprites(UltimaBatcher2D batcher);

        private sealed class Fixture
        {
            public readonly UltimaBatcher2D Batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(B);
            public readonly RecordingGfxDevice Device = new() { Record = false, RecordSeen = true };
            public readonly GfxTexture A, Bt;
            private readonly Seam _seam;
            public readonly DynamicVertexBuffer Vb = Fake<DynamicVertexBuffer>(), Inst = Fake<DynamicVertexBuffer>(), Res = Fake<DynamicVertexBuffer>();
            private readonly VertexBuffer _corner = Fake<VertexBuffer>(), _mesh = Fake<VertexBuffer>();
            private readonly IndexBuffer _idx = Fake<IndexBuffer>(), _meshIdx = Fake<IndexBuffer>();
            public readonly GfxTexture[] InstanceTextures = new GfxTexture[UltimaBatcher2D.MAX_SPRITES];
            public readonly GfxTexture[] QuadTextures = new GfxTexture[UltimaBatcher2D.MAX_SPRITES];
            public readonly Action Flush;

            public Fixture(bool lazy = false, int small = 0)
            {
                _seam = new Seam(Device);
                Batcher.DeviceSeam = _seam;
                var gfx = new FnaGfxDevice(new FakeFnaDevice(), false);
                A = Device.Name(gfx.CreateTexture(64, 64, GfxFormat.Rgba8), "a");
                Bt = Device.Name(gfx.CreateTexture(64, 64, GfxFormat.Rgba8), "b");
                var device = Fake<GraphicsDevice>();
                typeof(GraphicsDevice).GetField("INTERNAL_viewport", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(device, new Viewport(0, 0, 800, 600));
                Set("<GraphicsDevice>k__BackingField", device);
                Set("_vertexBuffer", Vb);
                Set("_indexBuffer", _idx);
                Set("_instanceBuffer", Inst);
                Set("_cornerBuffer", _corner);
                Set("_vertexInfo", new UltimaBatcher2D.PositionNormalTextureColor4[UltimaBatcher2D.MAX_SPRITES]);
                Set("_textureInfo", QuadTextures);
                Set("_instanceInfo", new LegacySpriteInstance[UltimaBatcher2D.MAX_SPRITES]);
                Set("_instanceTextures", InstanceTextures);
                Set("_instanceBindings", new VertexBufferBinding[2]);
                Set("_recSegments", new List<RecordedSegment>());
                Set("_rasterizerState", new RasterizerState());
                Set("_blendState", BlendState.AlphaBlend);
                Set("<Stencil>k__BackingField", UltimaBatcher2D.NewStencilOff());
                Set("_stencil", DepthStencilState.Default);
                Set("_sampler", SamplerState.PointClamp);
                Set("_geoMark", -1);
                Set("_landMark", -1);
                Set("_effectDirty", true);
                Set("_brightlight", float.NaN);
                Set("_circleRadius", float.NaN);
                B.GetProperty("SupportsInstancing")!.SetValue(Batcher, true);
                Batcher.LazyTechniqueRestore = lazy;
                Batcher.SmallFlushInstances = small;

                Buffer(Vb, "vb", GfxBufferKind.QuadVertices, UltimaBatcher2D.MAX_SPRITES * 192);
                Buffer(_mesh, "mesh", GfxBufferKind.QuadVertices, 192 * 8);
                Buffer(_idx, "idx", GfxBufferKind.Indices16, UltimaBatcher2D.MAX_SPRITES * 12);
                Buffer(_meshIdx, "midx", GfxBufferKind.Indices16, 96);
                Buffer(Inst, "inst", GfxBufferKind.SpriteInstances, UltimaBatcher2D.MAX_SPRITES * 44);
                Buffer(Res, "res", GfxBufferKind.SpriteInstances, 64 * 44);

                FieldInfo owner = typeof(GraphicsResource).GetField("graphicsDevice", BindingFlags.Instance | BindingFlags.NonPublic)!;
                owner.SetValue(Res, device);
                owner.SetValue(FnaBridge.Native(A), device);
                owner.SetValue(FnaBridge.Native(Bt), device);
                typeof(VertexBuffer).GetField("<VertexDeclaration>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Res, LegacySpriteInstance.VertexDeclaration);
                FieldInfo count = typeof(VertexBuffer).GetField("<VertexCount>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
                count.SetValue(Res, 64);
                count.SetValue(_corner, 4);
                count.SetValue(Inst, UltimaBatcher2D.MAX_SPRITES);
                Flush = B.GetMethod("Flush", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(Batcher);
            }

            private void Buffer(object native, string name, GfxBufferKind kind, int bytes) =>
                _seam.Buffers[native] = Device.Name(Device.CreateBuffer(kind, bytes, true), name);

            public void Blend(GfxBlend blend) => Batcher.SetBlendState(blend == GfxBlend.AlphaBlend ? BlendState.AlphaBlend : blend == GfxBlend.Additive ? BlendState.Additive : BlendState.Opaque);
            public void Stencil(GfxDepth depth) => Batcher.SetStencil(depth == GfxDepth.Off ? null : depth == GfxDepth.ReadWrite ? DepthStencilState.Default : DepthStencilState.DepthRead);
            public void Sampler(GfxSampler sampler) => Batcher.SetSampler(sampler == GfxSampler.PointClamp ? SamplerState.PointClamp : SamplerState.LinearClamp);
            public void LandProgram() => _seam.Hue = false;
            public void Quiet() => Device.RecordSeen = false;

            public void Direct(GfxTexture texture, int startIndex, int triangles)
            {
                _seam.Stream(_mesh);
                _seam.Indices(_meshIdx);
                Batcher.DrawDirectIndexed(texture, startIndex, triangles, 8);
            }

            public void Set(string name, object value) => B.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Batcher, value);

            public T Get<T>(string name) => (T)B.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Batcher)!;

            // SubmitRecording swaps the arrays, so they are looked up
            public void Instances(params GfxTexture[] textures)
            {
                ref int n = ref NumInstances(Batcher);

                foreach (GfxTexture t in textures)
                {
                    InstanceTextures[n++] = t;
                }
            }

            public void Quads(params GfxTexture[] textures)
            {
                ref int n = ref NumSprites(Batcher);
                GfxTexture[] queue = Get<GfxTexture[]>("_textureInfo");

                foreach (GfxTexture t in textures)
                {
                    queue[n++] = t;
                }
            }

            public void Invoke(string method, params object[] args) =>
                B.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(Batcher, args);

            public List<string> Take() => Device.TakeSeen();
        }

        private static T Fake<T>() where T : class
        {
            var o = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            GC.SuppressFinalize(o);

            return o;
        }

        private const string State = "AlphaBlend ReadWrite ";

        // instances a, a, b
        private static readonly string[] InstanceFlush =
        {
            "write:inst@0+132,Append",
            "instances:inst@0+2 HueInstanced " + State + "a,PointClamp",
            "instances:inst@2+1 HueInstanced " + State + "b,PointClamp"
        };

        // quads a, a, b
        private static readonly string[] QuadFlush =
        {
            "write:vb@0+576,Append",
            "draw:vb+idx@0+12 Hue " + State + "a,PointClamp",
            "draw:vb+idx@12+6 Hue " + State + "b,PointClamp"
        };

        private static readonly string[] OneQuad = { "write:vb@0+192,Append", "draw:vb+idx@0+6 Hue " + State + "a,PointClamp" };

        private static readonly string[] Resident = { "instances:res@4+10 HueInstanced " + State + "a,PointClamp world:-1,-2" };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void InstanceFlush_One_Write_And_One_Draw_Per_Texture(bool lazy)
        {
            var f = new Fixture(lazy);
            f.Batcher.Begin();
            f.Instances(f.A, f.A, f.Bt);
            f.Flush();
            f.Take().Should().Equal(InstanceFlush);
            f.Instances(f.A);
            f.Flush();
            f.Take().Should().Equal("write:inst@132+44,Append", "instances:inst@3+1 HueInstanced " + State + "a,PointClamp");
        }

        [Fact]
        public void QuadFlush_Goes_On_In_The_Ring()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Quads(f.A, f.A, f.Bt);
            f.Flush();
            f.Take().Should().Equal(QuadFlush);
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal("write:vb@576+192,Append", "draw:vb+idx@18+6 Hue " + State + "a,PointClamp");
        }

        [Fact]
        public void The_Ring_Starts_Over_When_The_Next_Batch_Does_Not_Fit()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Quads(Enumerable.Repeat(f.A, UltimaBatcher2D.MAX_SPRITES - 1).ToArray());
            f.Flush();
            f.Quads(f.A);
            f.Flush();
            f.Quads(f.Bt, f.A);
            f.Flush();
            f.Take().Should().Equal(
                "write:vb@0+393024,Append", "draw:vb+idx@0+12282 Hue " + State + "a,PointClamp",
                "write:vb@393024+192,Append", "draw:vb+idx@12282+6 Hue " + State + "a,PointClamp",
                "write:vb@0+384,Discard", "draw:vb+idx@0+6 Hue " + State + "b,PointClamp", "draw:vb+idx@6+6 Hue " + State + "a,PointClamp");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Instances_Then_Quads(bool lazy)
        {
            var f = new Fixture(lazy);
            f.Batcher.Begin();
            f.Instances(f.A, f.A, f.Bt);
            f.Flush();
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal(InstanceFlush.Concat(OneQuad));
        }

#if CUO_DEVTOOLS
        [Fact]
        public void LandChecked_InstanceFlush()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Instances(f.A, f.A, f.Bt);
            f.Invoke("FlushInstancesChecked");
            f.Take().Should().Equal(InstanceFlush);
        }

        [Fact]
        public void LandChecked_Resident()
        {
            var f = new Fixture();
            f.Batcher.InstancedSprites = true;
            f.Batcher.Begin();
            f.Batcher.DrawResidentInstancesChecked(f.Res, f.A, 4, 10, 1, 2);
            f.Take().Should().Equal(Resident);
        }
#endif

        [Fact]
        public void LandQuads()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Quads(f.A, f.Bt);
            f.Invoke("DrawRangeLand", f.Get<UltimaBatcher2D.PositionNormalTextureColor4[]>("_vertexInfo"), f.QuadTextures, 0, 2);
            f.Take().Should().Equal("write:vb@0+384,Append", "draw:vb+idx@0+6 Hue " + State + "a,PointClamp", "draw:vb+idx@6+6 Hue " + State + "b,PointClamp");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ResidentInstances_Then_Quads(bool lazy)
        {
            var f = new Fixture(lazy);
            f.Batcher.InstancedSprites = true;
            f.Batcher.Begin();
            f.Batcher.DrawResidentInstances(f.Res, f.A, 4, 10, 1, 2);
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal(Resident.Concat(OneQuad));
        }

        [Fact]
        public void An_Empty_Resident_Run_Draws_Nothing()
        {
            var f = new Fixture();
            f.Batcher.InstancedSprites = true;
            f.Batcher.Begin();
            f.Batcher.DrawResidentInstances(f.Res, f.A, 4, 0, 1, 2);
            f.Take().Should().BeEmpty();
        }

        [Fact]
        public void WorldOffset_Is_For_The_Direct_Draws_Only()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Batcher.SetWorldOffset(5, 6);
            f.Direct(f.A, 6, 2);
            f.Direct(f.Bt, 0, 1);
            f.Batcher.ResetWorldOffset();
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal(new[]
            {
                "draw:mesh+midx@6+6 Hue " + State + "a,PointClamp world:-5,-6",
                "draw:mesh+midx@0+3 Hue " + State + "b,PointClamp world:-5,-6"
            }.Concat(OneQuad));
        }

        [Fact]
        public void States_Are_Those_Set_When_The_Sprites_Are_Flushed()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Quads(f.A);
            f.Blend(GfxBlend.Additive);
            f.Quads(f.A);
            f.Stencil(GfxDepth.Read);
            f.Quads(f.A);
            f.Sampler(GfxSampler.LinearClamp);
            f.Quads(f.A);
            f.Batcher.End();
            f.Take().Where(c => c.StartsWith("draw")).Should().Equal(
                "draw:vb+idx@0+6 Hue AlphaBlend ReadWrite a,PointClamp",
                "draw:vb+idx@6+6 Hue Additive ReadWrite a,PointClamp",
                "draw:vb+idx@12+6 Hue Additive Read a,PointClamp",
                "draw:vb+idx@18+6 Hue Additive Read a,LinearClamp");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Recording_Replays_Its_Segments_With_Their_States(bool land)
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Batcher.SetBrightlight(1f);
            var pass = new RecordedPass();
            bool owned = false;
            if (land) owned = f.Batcher.BeginLandBatch();
            else f.Batcher.BeginRecording(pass, Color.Black);
            f.Quads(f.A);
            f.Blend(GfxBlend.Additive);
            f.Quads(f.A, f.Bt);
            f.Batcher.SetBrightlight(2f);
            f.Blend(GfxBlend.Opaque);
            f.Take().Should().BeEmpty();

            if (land)
            {
                f.Batcher.EndLandBatch(owned, true);
            }
            else
            {
                f.Batcher.StopRecording().Should().Be(RecordingResult.Changed);
                f.Batcher.SubmitRecording(pass);
            }

            string[] replayed =
            {
                "write:vb@0+192,Append", "draw:vb+idx@0+6 Hue AlphaBlend ReadWrite a,PointClamp light:1",
                "write:vb@192+384,Append", "draw:vb+idx@6+6 Hue Additive ReadWrite a,PointClamp light:2", "draw:vb+idx@12+6 Hue Additive ReadWrite b,PointClamp light:2"
            };
            f.Take().Should().Equal(replayed);
            f.Quads(f.A);
            f.Flush();
            f.Take().Last().Should().Be("draw:vb+idx@18+6 Hue Opaque ReadWrite a,PointClamp light:2");
        }

        [Fact]
        public void Lazy_And_Not_Lazy_Draw_The_Same_In_Mixed_Order()
        {
            foreach (bool lazy in new[] { false, true })
            {
                var f = new Fixture(lazy);
                f.Batcher.InstancedSprites = true;
                f.Batcher.Begin();
                f.Instances(f.A);
                f.Flush();
                f.Batcher.DrawResidentInstances(f.Res, f.A, 0, 5, 1, 2);
                f.Batcher.DrawResidentInstances(f.Res, f.Bt, 5, 5, 3, 4);
                f.Instances(f.A);
                f.Flush();
                f.Batcher.SetWorldOffset(3, 4);
                f.Direct(f.A, 0, 2);
                f.Batcher.ResetWorldOffset();
                f.Quads(f.A);
                f.Flush();
                f.Take().Should().Equal(new[]
                {
                    "write:inst@0+44,Append", "instances:inst@0+1 HueInstanced " + State + "a,PointClamp",
                    "instances:res@0+5 HueInstanced " + State + "a,PointClamp world:-1,-2",
                    "instances:res@5+5 HueInstanced " + State + "b,PointClamp world:-3,-4",
                    "write:inst@44+44,Append", "instances:inst@1+1 HueInstanced " + State + "a,PointClamp",
                    "draw:mesh+midx@0+6 Hue " + State + "a,PointClamp world:-3,-4"
                }.Concat(OneQuad));
            }
        }

        // The whole lists, with the bytes of all uniforms, as the batcher that drew with FNA gave them.
        [Theory]
        [InlineData(false, 0, 1, "5A9DA96D4DDD37F3")]
        [InlineData(false, 0, 2, "E191D22702559F12")]
        [InlineData(true, 0, 3, "EA1A6E024A6BEE0B")]
        [InlineData(false, 8, 4, "345A3F67EBE9F871")]
        [InlineData(true, 8, 5, "61190B22FC39C3DD")]
        [InlineData(true, 64, 6, "44D1D6E7B64E76A3")]
        public void Random_Sequences_Draw_What_They_Drew_Before(bool lazy, int small, int seed, string hash)
        {
            var f = new Fixture(lazy, small);
            f.Device.LongSeen = true;
            Run(f, seed);
            List<string> seen = f.Take();
            seen.Count.Should().BeGreaterThan(1000);
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', seen))))[..16].Should().Be(hash);

            if (small == 0)
            {
                var other = new Fixture(!lazy);
                other.Device.LongSeen = true;
                Run(other, seed);
                other.Take().Should().Equal(seen);
            }
        }

        private static void Run(Fixture f, int seed)
        {
            var random = new Random(seed);
            var pass = new RecordedPass();
            f.Batcher.InstancedSprites = true;
            f.Batcher.Begin();

            for (int i = 0; i < 1000; i++)
            {
                GfxTexture t = random.Next(2) == 0 ? f.A : f.Bt;

                switch (random.Next(18))
                {
                    case 0:
                        f.Batcher.SetBrightlight(random.Next(3));
                        break;
                    case 1:
                        f.Batcher.End();
                        f.Batcher.Begin(random.Next(2) == 0 ? Matrix.Identity : Matrix.CreateScale(1.5f));
                        break;
                    case 2:
                        f.Quads(t, t);
                        f.Flush();
                        break;
                    case 3:
                        f.Batcher.DrawResidentInstances(f.Res, t, 0, 3, 1, 2);
                        break;
                    case 4:
                        f.Batcher.SetWorldOffset(1, 2);
                        f.Batcher.ResetWorldOffset();
                        break;
                    case 5:
                        f.Batcher.SetWorldOffset(random.Next(100), 2);
                        f.Direct(t, 0, 2);
                        f.Direct(f.A, 6, 2);
                        f.Batcher.ResetWorldOffset();
                        break;
                    case 6:
                        f.Batcher.SetCircleOfTransparencyRadius(random.Next(3));
                        break;
                    case 7:
                        f.Blend((GfxBlend)random.Next(3));
                        break;
                    case 8:
                        f.Stencil((GfxDepth)random.Next(3));
                        break;
                    case 9:
                        f.Sampler((GfxSampler)random.Next(2));
                        break;
                    case 10:
                        f.Batcher.BeginRecording(pass, Color.Black);
                        f.Quads(t, f.A);
                        f.Blend((GfxBlend)random.Next(3));
                        f.Quads(f.Bt);
                        f.Batcher.StopRecording();
                        f.Batcher.SubmitRecording(pass);
                        break;
                    case 11:
                        bool owned = f.Batcher.BeginLandBatch();
                        f.Quads(f.A, t);
                        f.Stencil((GfxDepth)random.Next(3));
                        f.Quads(f.Bt);
                        f.Batcher.EndLandBatch(owned, true);
                        break;
                    default:
                        for (int k = random.Next(1, 30); k > 0; k--)
                        {
                            f.Instances(random.Next(3) == 0 ? f.A : f.Bt);
                        }

                        f.Flush();
                        break;
                }
            }

            f.Batcher.End();
        }

        // ---- legacy_small_flush ----

        [Fact]
        public void SmallFlush_Draws_Quads_Without_A_Technique_Switch()
        {
            var f = new Fixture(small: 8);
            f.Batcher.Begin();
            f.Instances(f.A, f.A, f.Bt);
            f.Flush();
            f.Take().Should().Equal(QuadFlush);
            NumInstances(f.Batcher).Should().Be(0);
        }

        [Fact]
        public void SmallFlush_Refuses_Over_The_Threshold_With_Quads_Queued_Or_Another_Technique()
        {
            var over = new Fixture(small: 2);
            over.Batcher.Begin();
            over.Instances(over.A, over.A, over.Bt);
            over.Flush();
            over.Take().Should().Equal(InstanceFlush);

            var quads = new Fixture(small: 8);
            quads.Batcher.Begin();
            quads.Instances(quads.A, quads.A, quads.Bt);
            quads.Quads(quads.A);
            quads.Flush();
            quads.Take().Should().Equal(InstanceFlush.Concat(OneQuad));

            var land = new Fixture(small: 8);
            land.LandProgram();
            land.Batcher.Begin();
            land.Instances(land.A, land.A, land.Bt);
            land.Flush();
            land.Take().Should().Equal(InstanceFlush);
        }

        [Fact]
        public void SmallFlush_With_Lazy_Refuses_While_The_Instanced_Pass_Is_Applied()
        {
            var f = new Fixture(lazy: true, small: 8);
            f.Batcher.Begin();
            f.Instances(Enumerable.Repeat(f.A, 20).ToArray());
            f.Flush();
            f.Take();
            f.Instances(f.A);
            f.Flush();
            f.Take().Should().Equal("write:inst@880+44,Append", "instances:inst@20+1 HueInstanced " + State + "a,PointClamp");
        }

        [Fact]
        public void Small_Flush_Conditions()
        {
            UltimaBatcher2D.TakesSmallFlush(8, 8, 0, false, true, false, false, false).Should().BeTrue();
            UltimaBatcher2D.TakesSmallFlush(0, 1, 0, false, true, false, false, false).Should().BeFalse("0 is off");
            UltimaBatcher2D.TakesSmallFlush(8, 9, 0, false, true, false, false, false).Should().BeFalse("over the threshold");
            UltimaBatcher2D.TakesSmallFlush(8, 0, 0, false, true, false, false, false).Should().BeFalse("nothing pending");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 1, false, true, false, false, false).Should().BeFalse("quads queued");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, true, true, false, false, false).Should().BeFalse("instanced pass applied: no switch saved");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, false, false, false, false).Should().BeFalse("land clip/geo technique: another pixel shader");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, true, false, false).Should().BeFalse("geo");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, false, true, false).Should().BeFalse("recording");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, false, false, true).Should().BeFalse("suppressed");
        }

        // ---- allocations, settings ----

        [Theory]
        [InlineData(false, 0)]
        [InlineData(true, 0)]
        [InlineData(true, 8)]
        public void Flushes_Do_Not_Allocate(bool lazy, int small)
        {
            var f = new Fixture(lazy, small);
            f.Quiet();
            f.Batcher.Begin();
            UltimaBatcher2D batcher = f.Batcher;
            GfxTexture[] textures = f.InstanceTextures;
            GfxTexture a = f.A, b = f.Bt;
            Action flush = f.Flush;

            AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    textures[0] = a;
                    textures[1] = a;
                    textures[2] = b;
                    textures[3] = b;
                    NumInstances(batcher) = 4;
                    flush();
                }
            });
        }

        [Fact]
        public void Lazy_Defaults_On_Small_Flush_Off_And_Old_Settings_Load()
        {
            new Settings().LegacyFlushLazy.Should().BeTrue();
            new Settings().LegacySmallFlush.Should().Be(0);
            LegacyFlush.Lazy.Should().BeTrue();
            LegacyFlush.SmallFlush.Should().Be(0);

            var parsed = System.Text.Json.JsonSerializer.Deserialize("{}", SettingsJsonContext.RealDefault.Settings);
            parsed.LegacyFlushLazy.Should().BeTrue();
            parsed.LegacySmallFlush.Should().Be(0);

            parsed = System.Text.Json.JsonSerializer.Deserialize("{\"legacy_flush_lazy\":false,\"legacy_small_flush\":12}", SettingsJsonContext.RealDefault.Settings);
            parsed.LegacyFlushLazy.Should().BeFalse();
            parsed.LegacySmallFlush.Should().Be(12);
        }

        [Fact]
        public void Small_Flush_Is_Clamped_On_Load_And_In_The_Getter()
        {
            System.Text.Json.JsonSerializer.Deserialize("{\"legacy_small_flush\":-5}", SettingsJsonContext.RealDefault.Settings).LegacySmallFlush.Should().Be(0);
            System.Text.Json.JsonSerializer.Deserialize("{\"legacy_small_flush\":99999}", SettingsJsonContext.RealDefault.Settings).LegacySmallFlush
                .Should().Be(LegacyFlush.MaxSmallFlush);

            try
            {
                LegacyFlush.SmallOverrideForTests = -3;
                LegacyFlush.SmallFlush.Should().Be(0);
                LegacyFlush.SmallOverrideForTests = 100000;
                LegacyFlush.SmallFlush.Should().Be(LegacyFlush.MaxSmallFlush);
                LegacyFlush.SmallOverrideForTests = 16;
                LegacyFlush.SmallFlush.Should().Be(16);
            }
            finally
            {
                LegacyFlush.SmallOverrideForTests = null;
            }
        }

#if CUO_DEVTOOLS
        [Fact]
        public void Checker_Compares_Technique_Owner_Parameters_And_Streams()
        {
            object batcher = new object(), other = new object(), normal = new object(), instanced = new object();
            var applied = new UltimaBatcher2D.LegacyFlushCheck.Snapshot { Owner = batcher, Technique = normal, Brightlight = 1f };
            var now = applied;

            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().BeNull();

            now.Technique = instanced;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().Contain("needs");

            now = applied;
            now.Brightlight = 2f;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().Contain("parameters changed");

            now = applied;
            now.World.M41 = 5f;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().Contain("parameters changed");

            now = applied;
            now.Owner = other;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().Contain("another batcher");

            var none = applied;
            none.Owner = null;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in none, in applied).Should().Contain("no pass applied");

            object vb = new object(), corner = new object(), inst = new object();
            UltimaBatcher2D.LegacyFlushCheck.StreamDiff(batcher, vb, null, batcher, vb, null).Should().BeNull();
            UltimaBatcher2D.LegacyFlushCheck.StreamDiff(batcher, corner, inst, batcher, corner, inst).Should().BeNull();
            UltimaBatcher2D.LegacyFlushCheck.StreamDiff(batcher, corner, inst, batcher, vb, null).Should().Contain("expected");
            UltimaBatcher2D.LegacyFlushCheck.StreamDiff(null, vb, null, batcher, vb, null).Should().Contain("not bound");
        }
#endif
    }
}
