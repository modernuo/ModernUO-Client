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
        private static readonly Type B = typeof(UltimaBatcher2D);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_numInstances")]
        private static extern ref int NumInstances(UltimaBatcher2D batcher);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_numSprites")]
        private static extern ref int NumSprites(UltimaBatcher2D batcher);

        private sealed class Fixture
        {
            public readonly RecordingGfxDevice Device = new() { Record = false };
            public readonly UltimaBatcher2D Batcher;
            public readonly GfxTexture A, Bt;
            public readonly GfxBuffer Res;
            private readonly GfxBuffer _mesh, _meshIdx;
            public readonly GfxTexture[] InstanceTextures;
            public readonly GfxTexture[] QuadTextures;
            public readonly Action Flush;

            public Fixture(bool lazy = false, int small = 0)
            {
                Batcher = new UltimaBatcher2D(null, Device) { LazyTechniqueRestore = lazy, SmallFlushInstances = small };
                A = Device.Name(Device.CreateTexture(64, 64, GfxFormat.Rgba8), "a");
                Bt = Device.Name(Device.CreateTexture(64, 64, GfxFormat.Rgba8), "b");
                Res = Device.Name(Device.CreateBuffer(GfxBufferKind.SpriteInstances, 64 * 44, true), "res");
                _mesh = Device.Name(Device.CreateBuffer(GfxBufferKind.QuadVertices, 192 * 8, true), "mesh");
                _meshIdx = Device.Name(Device.CreateBuffer(GfxBufferKind.Indices16, 96, true), "midx");
                Device.Name(Get<GfxBuffer>("_vertexBuffer"), "vb");
                Device.Name(Get<GfxBuffer>("_indexBuffer"), "idx");
                Device.Name(Get<GfxBuffer>("_instanceBuffer"), "inst");
                InstanceTextures = Get<GfxTexture[]>("_instanceTextures");
                QuadTextures = Get<GfxTexture[]>("_textureInfo");
                Batcher.SetStencil(GfxDepth.ReadWrite);
                Device.RecordSeen = true;
                Flush = B.GetMethod("Flush", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(Batcher);
            }

            public void Blend(GfxBlend blend) => Batcher.SetBlendState(blend);
            public void Stencil(GfxDepth depth) => Batcher.SetStencil(depth);
            public void Sampler(GfxSampler sampler) => Batcher.SetSampler(sampler);
            public void LandProgram() => Set("_program", GfxProgram.LandClip);
            public void Quiet() => Device.RecordSeen = false;

            public void Direct(GfxTexture texture, int startIndex, int triangles) =>
                Batcher.DrawDirectIndexed(_mesh, _meshIdx, texture, startIndex, triangles * 3);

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
        public void Checker_Compares_Program_And_Uniforms()
        {
            var set = new GfxUniforms { Brightlight = 1f };
            GfxUniforms now = set;

            UltimaBatcher2D.LegacyFlushCheck.Diff(GfxProgram.Hue, in set, GfxProgram.Hue, in now).Should().BeNull();
            UltimaBatcher2D.LegacyFlushCheck.Diff(GfxProgram.HueInstanced, in set, GfxProgram.Hue, in now).Should().Contain("needs Hue");

            now.Brightlight = 2f;
            UltimaBatcher2D.LegacyFlushCheck.Diff(GfxProgram.Hue, in set, GfxProgram.Hue, in now).Should().Contain("uniforms changed");

            now = set;
            now.WorldMatrix.M41 = 5f;
            UltimaBatcher2D.LegacyFlushCheck.Diff(GfxProgram.Hue, in set, GfxProgram.Hue, in now).Should().Contain("uniforms changed");
        }

        [Fact]
        public void Checker_Sees_A_Uniform_That_Was_Changed_And_Not_Sent()
        {
            var lines = new List<string>();
            var f = new Fixture();
            f.Batcher.Begin();
            f.Quads(f.A);
            f.Flush();

            try
            {
                UltimaBatcher2D.LegacyFlushCheck.On = true;
                UltimaBatcher2D.LegacyFlushCheck.Sink = lines.Add;
                f.Quads(f.A);
                f.Flush();
                lines.Should().BeEmpty();

                GfxUniforms uniforms = f.Get<GfxUniforms>("_uniforms");
                uniforms.Brightlight = 7f; // behind the batcher's back: its flag says nothing changed
                f.Set("_uniforms", uniforms);
                f.Quads(f.A);
                f.Flush();
                lines.Should().ContainSingle().Which.Should().Contain("brightlight 0/7");
            }
            finally
            {
                UltimaBatcher2D.LegacyFlushCheck.On = false;
                UltimaBatcher2D.LegacyFlushCheck.Sink = null;
                UltimaBatcher2D.LegacyFlushCheck.Reset();
            }
        }
#endif
    }
}
