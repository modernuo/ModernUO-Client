using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.TestSupport;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    // legacy_flush_lazy / legacy_small_flush: the real UltimaBatcher2D paths (flush, instance flush, land-checked flush and
    // quads, resident draws, ApplyStates, world offset, custom effects, recording replay, direct draws) run against a
    // recording device seam (IBatcherDeviceSeam). Switch off: the exact call order of the code before the switches. Switch on:
    // every draw finds the pass it needs applied, with the current parameters and the streams it reads bound.
    public sealed class LegacyFlushTests
    {
        private sealed class Recorder : IBatcherDeviceSeam
        {
            public readonly List<string> Calls = new();
            public readonly Dictionary<object, string> Names = new(ReferenceEqualityComparer.Instance);
            public bool Hue = true;
            public object MeshBuffer, QuadBuffer, CornerBuffer;
            public int Draws;

            // the effect and device as FNA would hold them
            private char _current = 'N', _applied = '-';
            private int _version, _committed = -1;
            private object _stream0, _stream1;

            private string N(object o) => o == null ? "null" : Names.TryGetValue(o, out string n) ? n : "?";

            private void Add(string s) => Calls.Add(s);

            public bool HueSelected => Hue;
            public void States(BlendState blend, DepthStencilState stencil, RasterizerState rasterizer, SamplerState sampler) => Add("states");

            public void Parameter(string name)
            {
                _version++;
                Add("param:" + name);
            }

            public void Indices(IndexBuffer buffer) => Add("indices:" + N(buffer));

            public void Stream(VertexBuffer buffer)
            {
                _stream0 = buffer;
                _stream1 = null;
                Add("stream:" + N(buffer));
            }

            public void Streams(VertexBufferBinding[] b)
            {
                _stream0 = b[0].VertexBuffer;
                _stream1 = b[1].VertexBuffer;
                Add($"streams:{N(b[0].VertexBuffer)}+{N(b[1].VertexBuffer)}@{b[1].VertexOffset}");
            }

            public void Texture(Texture texture) => Add("texture:" + N(texture));

            public void ApplyPass()
            {
                // FNA's EffectPass.Apply throws for a pass outside the current technique
                _current.Should().Be('N', "the selected technique must be current when its pass is applied");
                _applied = 'N';
                _committed = _version;
                Add("pass");
            }

            public void ApplyInstanced()
            {
                _current = 'I';
                _applied = 'I';
                _committed = _version;
                Add("instanced");
            }

            public void RestoreTechnique()
            {
                _current = 'N';
                Add("restore");
            }

            public void CustomPass(EffectPass pass)
            {
                _applied = 'C';
                Add("custom");
            }

            public void BufferData(VertexBuffer buffer, int offsetBytes, int bytes, SetDataOptions hint) => Add("data:" + N(buffer));

            public void DrawIndexed(int baseVertex, int numVertices, int startIndex, int primitiveCount)
            {
                Draws++;
                Add($"draw:{baseVertex},{numVertices},{startIndex},{primitiveCount}");

                if (_applied == 'C')
                {
                    return;
                }

                _applied.Should().Be('N', "a quad, mesh or direct draw needs the selected technique applied");
                _committed.Should().Be(_version, "the parameters must be committed by the last apply");

                if (MeshBuffer != null)
                {
                    _stream0.Should().BeSameAs(MeshBuffer);
                }
                else
                {
                    _stream0.Should().BeSameAs(QuadBuffer);
                    _stream1.Should().BeNull();
                }
            }

            public void DrawInstanced(int instances)
            {
                Draws++;
                Add("drawinst:" + instances);

                _applied.Should().Be('I', "an instance draw needs HueInstancedTechnique applied");
                _committed.Should().Be(_version, "the parameters must be committed by the last apply");
                _stream0.Should().BeSameAs(CornerBuffer);
                _stream1.Should().NotBeNull();
            }

            // between End and Begin something else applied its effect and bound its own streams
            public void Foreign()
            {
                _applied = '-';
                _stream0 = _stream1 = null;
            }
        }

        // the allocation test's seam: the recorder builds strings
        private sealed class NullSeam : IBatcherDeviceSeam
        {
            public bool HueSelected => true;
            public void States(BlendState blend, DepthStencilState stencil, RasterizerState rasterizer, SamplerState sampler) { }
            public void Parameter(string name) { }
            public void Indices(IndexBuffer buffer) { }
            public void Stream(VertexBuffer buffer) { }
            public void Streams(VertexBufferBinding[] bindings) { }
            public void Texture(Texture texture) { }
            public void ApplyPass() { }
            public void ApplyInstanced() { }
            public void RestoreTechnique() { }
            public void CustomPass(EffectPass pass) { }
            public void BufferData(VertexBuffer buffer, int offsetBytes, int bytes, SetDataOptions hint) { }
            public void DrawIndexed(int baseVertex, int numVertices, int startIndex, int primitiveCount) { }
            public void DrawInstanced(int instances) { }
        }

        private static readonly Type B = typeof(UltimaBatcher2D);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_numInstances")]
        private static extern ref int NumInstances(UltimaBatcher2D batcher);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_numSprites")]
        private static extern ref int NumSprites(UltimaBatcher2D batcher);

        private sealed class Fixture
        {
            public readonly UltimaBatcher2D Batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(B);
            public readonly Recorder Rec = new();
            public readonly Texture2D A = Fake<Texture2D>(), Bt = Fake<Texture2D>();
            public readonly DynamicVertexBuffer Vb = Fake<DynamicVertexBuffer>(), Inst = Fake<DynamicVertexBuffer>(), Res = Fake<DynamicVertexBuffer>();
            public readonly VertexBuffer Corner = Fake<VertexBuffer>(), Mesh = Fake<VertexBuffer>();
            public readonly IndexBuffer Idx = Fake<IndexBuffer>();
            public readonly GraphicsDevice Device = Fake<GraphicsDevice>();
            public readonly Texture2D[] InstanceTextures = new Texture2D[UltimaBatcher2D.MAX_SPRITES];
            public readonly Texture2D[] QuadTextures = new Texture2D[UltimaBatcher2D.MAX_SPRITES];
            public readonly Action Flush;

            public Fixture(bool lazy = false, int small = 0)
            {
                Batcher.DeviceSeam = Rec;
                Set("<GraphicsDevice>k__BackingField", Device);
                Set("_vertexBuffer", Vb);
                Set("_indexBuffer", Idx);
                Set("_instanceBuffer", Inst);
                Set("_cornerBuffer", Corner);
                Set("_vertexInfo", new UltimaBatcher2D.PositionNormalTextureColor4[UltimaBatcher2D.MAX_SPRITES]);
                Set("_textureInfo", QuadTextures);
                Set("_instanceInfo", new LegacySpriteInstance[UltimaBatcher2D.MAX_SPRITES]);
                Set("_instanceTextures", InstanceTextures);
                Set("_instanceBindings", new VertexBufferBinding[2]);
                Set("_recSegments", new List<RecordedSegment>());
                Set("_rasterizerState", new RasterizerState());
                Set("_blendState", BlendState.AlphaBlend);
                Set("_stencil", DepthStencilState.Default);
                Set("_sampler", SamplerState.PointClamp);
                Set("_geoMark", -1);
                Set("_landMark", -1);
                Set("_effectDirty", true);
                // the device's (default) viewport, the identity transform and world are already applied: no projection parameters
                Set("_appliedTransform", Matrix.Identity);
                Set("_appliedWorldIdentity", true);
                Set("_brightlight", float.NaN);
                Set("_circleRadius", float.NaN);
                B.GetProperty("SupportsInstancing")!.SetValue(Batcher, true);
                Batcher.LazyTechniqueRestore = lazy;
                Batcher.SmallFlushInstances = small;

                Rec.QuadBuffer = Vb;
                Rec.CornerBuffer = Corner;

                foreach (var (o, n) in new (object, string)[] { (A, "a"), (Bt, "b"), (Vb, "vb"), (Inst, "inst"), (Res, "res"), (Corner, "corner"), (Mesh, "mesh"), (Idx, "idx") })
                {
                    Rec.Names[o] = n;
                }

                FieldInfo device = typeof(GraphicsResource).GetField("graphicsDevice", BindingFlags.Instance | BindingFlags.NonPublic)!;
                device.SetValue(Res, Device);
                device.SetValue(A, Device);
                device.SetValue(Bt, Device);
                typeof(VertexBuffer).GetField("<VertexDeclaration>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Res, LegacySpriteInstance.VertexDeclaration);
                FieldInfo count = typeof(VertexBuffer).GetField("<VertexCount>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
                count.SetValue(Res, 64);
                count.SetValue(Corner, 4);
                count.SetValue(Inst, UltimaBatcher2D.MAX_SPRITES);
                Flush = B.GetMethod("Flush", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(Batcher);
            }

            public void Set(string name, object value) => B.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Batcher, value);

            public T Get<T>(string name) => (T)B.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Batcher)!;

            public void Instances(params Texture2D[] textures)
            {
                ref int n = ref NumInstances(Batcher);

                foreach (Texture2D t in textures)
                {
                    InstanceTextures[n++] = t;
                }
            }

            public void Quads(params Texture2D[] textures)
            {
                ref int n = ref NumSprites(Batcher);

                foreach (Texture2D t in textures)
                {
                    QuadTextures[n++] = t;
                }
            }

            public void Invoke(string method, params object[] args) =>
                B.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(Batcher, args);

            public List<string> Take()
            {
                var calls = Rec.Calls.ToList();
                Rec.Calls.Clear();

                return calls;
            }
        }

        private static T Fake<T>() where T : class
        {
            var o = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            GC.SuppressFinalize(o);

            return o;
        }

        // the instance flush before the switches (instances a, a, b)
        private static readonly string[] OldInstanceFlush =
        {
            "states", "indices:idx", "instanced", "data:inst",
            "texture:a", "streams:corner+inst@0", "drawinst:2", "texture:b", "streams:corner+inst@2", "drawinst:1",
            "restore", "pass", "stream:vb"
        };

        private static readonly string[] OldResident =
        {
            "states", "param:WorldMatrix", "instanced", "texture:a", "indices:idx", "streams:corner+res@4", "drawinst:10",
            "param:WorldMatrix", "restore", "pass", "stream:vb", "indices:idx"
        };

        // ---- both switches off: the old order ----

        [Fact]
        public void Off_InstanceFlush_Is_The_Old_Order()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Instances(f.A, f.A, f.Bt);
            f.Flush();
            f.Take().Should().Equal(OldInstanceFlush);
        }

        [Fact]
        public void Off_QuadFlush_Is_The_Old_Order()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Quads(f.A, f.A, f.Bt);
            f.Flush();
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "pass", "data:vb", "texture:a", "draw:0,8,0,4", "texture:b", "draw:8,4,0,2");
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "data:vb", "texture:a", "draw:12,4,0,2");
        }

        [Fact]
        public void Off_Instances_Then_Quads_Is_The_Old_Order()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Instances(f.A, f.A, f.Bt);
            f.Flush();
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal(OldInstanceFlush.Concat(new[] { "states", "indices:idx", "stream:vb", "data:vb", "texture:a", "draw:0,4,0,2" }));
        }

#if CUO_DEVTOOLS
        [Fact]
        public void Off_LandChecked_InstanceFlush_Is_The_Old_Order()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Instances(f.A, f.A, f.Bt);
            f.Invoke("FlushInstancesChecked");
            f.Take().Should().Equal(OldInstanceFlush);
        }

        [Fact]
        public void Off_LandChecked_Resident_Is_The_Old_Order()
        {
            var f = new Fixture();
            f.Batcher.InstancedSprites = true;
            f.Batcher.Begin();
            f.Batcher.DrawResidentInstancesChecked(f.Res, f.A, 4, 10, 1, 2);
            f.Take().Should().Equal(OldResident);
        }
#endif

        [Fact]
        public void Off_LandQuads_Are_The_Old_Order()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Quads(f.A, f.Bt);
            f.Invoke("DrawRangeLand", f.Get<UltimaBatcher2D.PositionNormalTextureColor4[]>("_vertexInfo"), f.QuadTextures, 0, 2);
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "pass", "data:vb", "texture:a", "draw:0,4,0,2", "texture:b", "draw:4,4,0,2");
        }

        [Fact]
        public void Off_Resident_Is_The_Old_Order()
        {
            var f = new Fixture();
            f.Batcher.InstancedSprites = true;
            f.Batcher.Begin();
            f.Batcher.DrawResidentInstances(f.Res, f.A, 4, 10, 1, 2);
            f.Take().Should().Equal(OldResident);
        }

        [Fact]
        public void Off_WorldOffset_Is_The_Old_Order()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Batcher.SetWorldOffset(5, 6);
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "pass", "param:WorldMatrix", "pass");
            f.Batcher.ResetWorldOffset();
            f.Take().Should().Equal("param:WorldMatrix", "pass", "stream:vb", "indices:idx");
        }

        [Fact]
        public void Off_CustomEffect_Is_The_Old_Order()
        {
            var f = new Fixture();
            var effect = Fake<Effect>();
            var technique = Fake<EffectTechnique>();
            var passes = (EffectPassCollection)Activator.CreateInstance(typeof(EffectPassCollection), BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { new List<EffectPass> { Fake<EffectPass>(), Fake<EffectPass>() } }, null)!;
            typeof(EffectTechnique).GetField("<Passes>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(technique, passes);
            typeof(Effect).GetField("INTERNAL_currentTechnique", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(effect, technique);

            f.Batcher.Begin(effect, Matrix.Identity);
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "pass", "data:vb", "texture:a", "custom", "draw:0,4,0,2", "custom", "draw:0,4,0,2");
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "pass", "data:vb", "texture:a", "custom", "draw:4,4,0,2", "custom", "draw:4,4,0,2");
        }

        [Fact]
        public void Off_RecordingReplay_Is_The_Old_Order()
        {
            var f = new Fixture();
            var pass = new RecordedPass { Valid = true };
            pass.Textures[0] = f.A;
            pass.Textures[1] = f.Bt;
            pass.Segments.Add(new RecordedSegment
            {
                Start = 0, Count = 2, Blend = BlendState.Additive, Stencil = DepthStencilState.Default, Sampler = SamplerState.PointClamp,
                Transform = Matrix.Identity, Brightlight = float.NaN, CircleRadius = float.NaN, AfterBegin = true
            });

            f.Batcher.Begin();
            f.Batcher.ReplayPass(pass);
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "pass", "data:vb", "texture:a", "draw:0,4,0,2", "texture:b", "draw:4,4,0,2");
        }

        [Fact]
        public void Off_DirectDraw_Applies_Only_When_Dirty()
        {
            var f = new Fixture();
            f.Batcher.Begin();
            f.Rec.MeshBuffer = f.Mesh;
            f.Rec.Stream(f.Mesh);
            f.Take();
            f.Batcher.DrawDirectIndexed(f.A, 6, 2, 4);
            f.Batcher.DrawDirectIndexed(f.Bt, 0, 2, 4);
            f.Take().Should().Equal("texture:a", "pass", "draw:0,4,6,2", "texture:b", "draw:0,4,0,2");
        }

        // ---- legacy_flush_lazy on ----

        [Fact]
        public void Lazy_Keeps_The_Instanced_Pass_Across_Instance_Flushes()
        {
            var f = new Fixture(lazy: true);
            f.Batcher.Begin();
            f.Instances(f.A, f.A, f.Bt);
            f.Flush();
            f.Take().Should().Equal("states", "indices:idx", "instanced", "data:inst",
                "texture:a", "streams:corner+inst@0", "drawinst:2", "texture:b", "streams:corner+inst@2", "drawinst:1");
            f.Instances(f.A);
            f.Flush();
            f.Take().Should().Equal("states", "indices:idx", "data:inst", "texture:a", "streams:corner+inst@3", "drawinst:1");
            f.Quads(f.A);
            f.Flush();
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "restore", "pass", "data:vb", "texture:a", "draw:0,4,0,2");
        }

        [Fact]
        public void Lazy_Reapplies_After_A_Parameter_Change_Or_Begin()
        {
            var f = new Fixture(lazy: true);
            f.Batcher.Begin();
            f.Instances(f.A);
            f.Flush();
            f.Batcher.SetBrightlight(2f);
            f.Instances(f.A);
            f.Flush();
            f.Batcher.End();
            f.Rec.Foreign();
            f.Batcher.Begin();
            f.Instances(f.A);
            f.Flush();
            f.Instances(f.A);
            f.Flush();
            f.Take().Count(c => c == "instanced").Should().Be(3);
        }

        [Fact]
        public void Lazy_Resident_WorldOffset_And_Direct_Draws_Find_Their_State()
        {
            var f = new Fixture(lazy: true);
            f.Batcher.InstancedSprites = true;
            f.Batcher.Begin();
            f.Instances(f.A);
            f.Flush();
            f.Batcher.DrawResidentInstances(f.Res, f.A, 0, 5, 1, 2);
            f.Batcher.DrawResidentInstances(f.Res, f.Bt, 5, 5, 1, 2);
            f.Instances(f.A);
            f.Flush();
            f.Batcher.SetWorldOffset(3, 4);
            f.Rec.MeshBuffer = f.Mesh;
            f.Rec.Stream(f.Mesh);
            f.Batcher.DrawDirectIndexed(f.A, 0, 2, 4);
            f.Rec.MeshBuffer = null;
            f.Batcher.ResetWorldOffset();
            f.Quads(f.A);
            f.Flush();

            var calls = f.Take();
            // the resident draws keep the instanced pass (one restore, at SetWorldOffset) and still rebind the quad stream
            calls.Count(c => c == "restore").Should().Be(1);
            calls.Count(c => c == "stream:vb").Should().Be(5);
            f.Rec.Draws.Should().Be(6);
        }

        [Theory]
        [InlineData(true, 0, 1)]
        [InlineData(true, 0, 2)]
        [InlineData(false, 8, 3)]
        [InlineData(true, 8, 4)]
        [InlineData(true, 64, 5)]
        [InlineData(false, 0, 6)]
        public void Random_Sequences_Find_Their_Pass_Parameters_And_Streams(bool lazy, int small, int seed)
        {
            var off = new Fixture();
            var on = new Fixture(lazy, small);
            Run(off, seed);
            Run(on, seed);
            on.Take().Count(c => c is "pass" or "instanced").Should().BeLessThanOrEqualTo(off.Take().Count(c => c is "pass" or "instanced"));
        }

        private static void Run(Fixture f, int seed)
        {
            var random = new Random(seed);
            f.Batcher.InstancedSprites = true;
            f.Batcher.Begin();

            for (int i = 0; i < 400; i++)
            {
                Texture2D t = random.Next(2) == 0 ? f.A : f.Bt;

                switch (random.Next(12))
                {
                    case 0:
                        f.Batcher.SetBrightlight(random.Next(3));
                        break;
                    case 1:
                        f.Batcher.End();
                        f.Rec.Foreign();
                        f.Batcher.Begin();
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
                        f.Rec.MeshBuffer = f.Mesh;
                        f.Rec.Stream(f.Mesh);
                        f.Batcher.DrawDirectIndexed(t, 0, 2, 4);
                        f.Rec.MeshBuffer = null;
                        break;
                    case 6:
                        f.Batcher.SetCircleOfTransparencyRadius(random.Next(3));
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
            f.Take().Should().Equal("states", "indices:idx", "stream:vb", "pass", "data:vb", "texture:a", "draw:0,8,0,4", "texture:b", "draw:8,4,0,2");
            NumInstances(f.Batcher).Should().Be(0);
        }

        [Fact]
        public void SmallFlush_Refuses_Over_The_Threshold_With_Quads_Queued_Or_Another_Technique()
        {
            var over = new Fixture(small: 2);
            over.Batcher.Begin();
            over.Instances(over.A, over.A, over.Bt);
            over.Flush();
            over.Take().Should().Equal(OldInstanceFlush);

            var quads = new Fixture(small: 8);
            quads.Batcher.Begin();
            quads.Instances(quads.A, quads.A, quads.Bt);
            quads.Quads(quads.A);
            quads.Flush();
            quads.Take().Should().Equal(OldInstanceFlush.Concat(new[] { "states", "indices:idx", "stream:vb", "data:vb", "texture:a", "draw:0,4,0,2" }));

            var land = new Fixture(small: 8);
            land.Rec.Hue = false;
            land.Batcher.Begin();
            land.Instances(land.A, land.A, land.Bt);
            land.Flush();
            land.Take().Should().Equal(OldInstanceFlush);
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
            f.Take().Should().Equal("states", "indices:idx", "data:inst", "texture:a", "streams:corner+inst@20", "drawinst:1");
        }

        [Fact]
        public void Small_Flush_Conditions()
        {
            UltimaBatcher2D.TakesSmallFlush(8, 8, 0, false, true, false, false, false, false).Should().BeTrue();
            UltimaBatcher2D.TakesSmallFlush(0, 1, 0, false, true, false, false, false, false).Should().BeFalse("0 is off");
            UltimaBatcher2D.TakesSmallFlush(8, 9, 0, false, true, false, false, false, false).Should().BeFalse("over the threshold");
            UltimaBatcher2D.TakesSmallFlush(8, 0, 0, false, true, false, false, false, false).Should().BeFalse("nothing pending");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 1, false, true, false, false, false, false).Should().BeFalse("quads queued");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, true, true, false, false, false, false).Should().BeFalse("instanced pass applied: no switch saved");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, false, false, false, false, false).Should().BeFalse("land clip/geo technique: another pixel shader");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, true, false, false, false).Should().BeFalse("geo");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, false, true, false, false).Should().BeFalse("custom effect");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, false, false, true, false).Should().BeFalse("recording");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, false, false, false, true).Should().BeFalse("suppressed");
        }

        // ---- allocations, settings ----

        [Theory]
        [InlineData(false, 0)]
        [InlineData(true, 0)]
        [InlineData(true, 8)]
        public void Flushes_Do_Not_Allocate(bool lazy, int small)
        {
            var f = new Fixture(lazy, small);
            f.Batcher.DeviceSeam = new NullSeam();
            f.Batcher.Begin();
            UltimaBatcher2D batcher = f.Batcher;
            Texture2D[] textures = f.InstanceTextures;
            Texture2D a = f.A, b = f.Bt;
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
