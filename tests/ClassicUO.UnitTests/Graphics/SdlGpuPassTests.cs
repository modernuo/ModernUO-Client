// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    // Which calls the passes, the state and the draws become; FakeSdlGpu reports what SDL or a driver would not take.
    public sealed class SdlGpuPassTests : IDisposable
    {
        private static readonly GfxClear _blue = new(new Vector4(0, 0, 1, 1), 1f, 3);

        private readonly FakeSdlGpu _gpu = new();
        private readonly SdlGpuGfxDevice _device;
        private readonly GfxTarget _target;  // texture3, and texture4 its depth
        private readonly GfxTexture _art, _other; // texture5, texture6
        private readonly GfxBuffer _vertices, _indices, _instances; // buffer1 to 3

        public SdlGpuPassTests()
        {
            _device = new SdlGpuGfxDevice(_gpu, 1, 64, 32);
            _gpu.StartNames();
            _target = _device.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            _art = _device.CreateTexture(4, 4, GfxFormat.Rgba8);
            _other = _device.CreateTexture(4, 4, GfxFormat.Rgba8);
            _vertices = _device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 8, true);
            _indices = _device.CreateBuffer(GfxBufferKind.Indices16, 24, true);
            _instances = _device.CreateBuffer(GfxBufferKind.SpriteInstances, 44 * 8, true);
            _gpu.Take();
        }

        public void Dispose() => Assert.Empty(_gpu.Errors);

        private void Set(GfxProgram program = GfxProgram.Hue, GfxBlend blend = GfxBlend.AlphaBlend, GfxDepth depth = GfxDepth.Off, int stencil = 0)
        {
            _device.SetPipeline(program, blend, depth, stencil);
            _device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(16, 8), CircleOfTransparencyRadius = 4 });
            for (int slot = 0; slot < 4; slot++) _device.Bind(slot, _art, GfxSampler.PointClamp);
        }

        private void Draw(int first = 0) => _device.DrawIndexed(_vertices, _indices, first, 6);

        private FakeSdlGpu.Pipeline Bound() => _gpu.Pipelines[int.Parse(_gpu.Calls.Last(c => c.StartsWith("bind pipeline"))["bind pipeline".Length..])];

        private static string Pipeline(string call) => call.StartsWith("bind pipeline") ? "bind pipeline" : call;

        // ---- passes ----

        [Fact]
        public void APass_StartsAtItsFirstClearOrDraw()
        {
            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Keep, _blue);
            Set();
            Assert.Empty(_gpu.Take());
            Draw();
            Assert.Equal(new[] { "acquire:commands1", "pass:texture3 CLEAR texture4 LOAD/LOAD" }, _gpu.Take().Take(2));

            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            Assert.Equal(new[] { "end" }, _gpu.Take());
            _device.Clear(GfxClearParts.Depth | GfxClearParts.Stencil, _blue);
            Assert.True(_device.Submit());
            Assert.Equal(new[] { "pass:texture1 DONT_CARE", "end", "submit:drawing" }, _gpu.Take().Select(c => c.Split(" texture")[0]));
        }

        [Fact]
        public void AClearThatDrewNothing_IsDoneAllTheSame()
        {
            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Clear, _blue);
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default); // the next pass
            Assert.Equal(new[] { "acquire:commands1", "pass:texture3 CLEAR texture4 CLEAR/CLEAR", "end" }, _gpu.Take());

            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Keep, _blue);
            _device.ReadPixels(_target, new Rectangle(0, 0, 1, 1), new byte[4]);
            Assert.Equal(new[] { "pass:texture3 CLEAR texture4 LOAD/LOAD", "end" }, _gpu.Take().Take(2));

            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Clear, _blue);
            _device.Submit();
            Assert.Contains("pass:texture3 LOAD texture4 CLEAR/CLEAR", _gpu.Take());

            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Keep, _blue);
            _device.ForgetState();
            Assert.Contains("pass:texture3 CLEAR texture4 LOAD/LOAD", _gpu.Take());
            _device.Submit();
            Assert.Equal(new[] { "submit:drawing" }, _gpu.Take()); // each only once
        }

        [Fact]
        public void AnEmptyDiscardPass_OpensNothing()
        {
            _device.BeginPass(_target, GfxLoad.Discard, GfxLoad.Discard, _blue);
            Set();
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, _blue);
            _device.Submit();
            Assert.Empty(_gpu.Take());
        }

        [Fact]
        public void Clear_InAPass_KeepsTheOtherParts()
        {
            _device.BeginPass(_target, GfxLoad.Discard, GfxLoad.Discard, default);
            _device.Clear(GfxClearParts.Depth, _blue); // before the first draw: one pass
            Set();
            Draw();
            Assert.Equal("pass:texture3 DONT_CARE texture4 CLEAR/DONT_CARE", _gpu.Take()[1]);

            _device.Clear(GfxClearParts.Stencil, _blue);
            Draw();
            Assert.Equal(new[] { "end", "pass:texture3 LOAD texture4 LOAD/CLEAR" }, _gpu.Take().Take(2));

            _device.Clear(GfxClearParts.Colour, _blue);
            _device.Clear(GfxClearParts.Depth, _blue);
            Draw();
            Assert.Equal(new[] { "end", "pass:texture3 CLEAR texture4 CLEAR/LOAD" }, _gpu.Take().Take(2));

            // a part that the target does not have
            GfxTarget plain = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _device.BeginPass(plain, GfxLoad.Keep, GfxLoad.Clear, default);
            _device.Clear(GfxClearParts.Depth | GfxClearParts.Stencil, _blue);
            _gpu.Take();
            _device.Submit();
            Assert.Equal(new[] { "submit:drawing" }, _gpu.Take());
        }

        [Fact]
        public void ANewPass_SetsAllStateAgain()
        {
            void State()
            {
                _device.SetViewport(new Rectangle(1, 2, 10, 5));
                _device.SetScissor(GfxClip.Rect, new Rectangle(2, 1, 100, 3));
            }

            string[] all =
            {
                "bind pipeline", "viewport:1,2 10x5", "scissor:2,1 14x3", "stencil:7", "textures0: texture5 texture5 texture5", "bind vertices0:buffer1", "bind indices:buffer2",
                "draw 6 from 0", "end"
            };
            Set(depth: GfxDepth.StencilWrite, stencil: 7);

            for (int pass = 0; pass < 2; pass++)
            {
                _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
                State();
                Draw();
                _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);

                // the uniforms belong to the command buffer
                Assert.Equal(all.Order(), _gpu.Take().Select(Pipeline).Where(c => !c.StartsWith("pass:") && !c.StartsWith("create:") && !c.StartsWith("acquire") && !(pass == 0 && c.StartsWith("uniforms"))).Order());
            }

            // also after a break in the middle, and then the uniforms too
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            State();
            Draw();
            _device.ReadPixels(_target, new Rectangle(0, 0, 1, 1), new byte[4]);
            _gpu.Take();
            Draw();
            _device.Submit();
            List<string> calls = _gpu.Take();
            Assert.Equal(all.Append("uniforms pixel").Append("uniforms vertex").Order(),
                calls.Select(Pipeline).Where(c => !c.StartsWith("pass:") && !c.StartsWith("create:") && !c.StartsWith("acquire") && !c.StartsWith("submit")).Order());

            // a new pass begins with the whole target as viewport and clip: SDL sets those
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            Assert.Equal(new Rectangle(0, 0, 16, 8), _device.Viewport);
            _gpu.Take();
            Draw();
            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("viewport") || c.StartsWith("scissor"));
        }

        [Fact]
        public void WithoutAPass_ADrawDoesNothing()
        {
            _gpu.FailAcquire = true;
            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Clear, _blue);
            Set();
            Draw();
            _device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
            _device.DrawInstanced(_instances, 0, 1);
            Assert.False(_device.Submit());
            Assert.Empty(_gpu.Take());
        }

        // ---- state ----

        [Fact]
        public void SameState_MakesNoCall()
        {
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            Set(depth: GfxDepth.StencilWrite, stencil: 1);
            Draw();
            _gpu.Take();

            Set(depth: GfxDepth.StencilWrite, stencil: 1);
            _device.SetViewport(_target.Bounds);
            _device.SetScissor(GfxClip.Rect, new Rectangle(0, 0, 500, 500));
            Draw(6);
            Assert.Equal(new[] { "draw 6 from 6" }, _gpu.Take());

            // there and back without a draw
            _device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.Opaque, GfxDepth.Read, 0);
            _device.Bind(0, _other, GfxSampler.LinearClamp);
            _device.SetScissor(GfxClip.Rect, new Rectangle(1, 1, 1, 1));
            Set(depth: GfxDepth.StencilWrite, stencil: 1);
            _device.SetScissor(GfxClip.None, default);
            Draw();
            Assert.Equal(new[] { "draw 6 from 0" }, _gpu.Take());

            // one change, one call
            _device.Bind(0, _other, GfxSampler.PointClamp);
            Draw();
            Assert.Equal(new[] { "textures0: texture6", "draw 6 from 0" }, _gpu.Take());
            _device.Bind(0, _other, GfxSampler.LinearClamp);
            Draw();
            Assert.Equal(new[] { "textures0: texture6 linear", "draw 6 from 0" }, _gpu.Take());
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.StencilWrite, 2);
            Draw();
            Assert.Equal(new[] { "stencil:2", "draw 6 from 0" }, _gpu.Take());
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 9); // a reference that nothing reads
            Draw();
            Assert.Equal(new[] { "bind pipeline", "draw 6 from 0" }, _gpu.Take().Select(Pipeline));
        }

        [Fact]
        public void Uniforms_GoOnlyToTheStageThatReadsThem()
        {
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            Set();
            Draw();
            Assert.Equal(new[] { "uniforms vertex", "uniforms pixel" }, _gpu.Take().Where(c => c.StartsWith("uniforms")));
            Assert.Equal(Marshal.SizeOf<SdlGpuUniforms>(), _gpu.PixelUniforms.Length);
            var values = MemoryMarshal.Read<SdlGpuUniforms>(_gpu.PixelUniforms);
            Assert.Equal((new Vector2(16, 8), 4f, new Vector2(0.5f / 16, 0.5f / 8), 0.25f), (values.Values.ViewportSize, values.Values.CircleOfTransparencyRadius, values.HalfPixel, values.InverseRadius));

            List<string> With(GfxUniforms uniforms)
            {
                _device.SetUniforms(uniforms);
                Draw();

                return _gpu.Take().Where(c => c.StartsWith("uniforms")).ToList();
            }

            var u = new GfxUniforms { ViewportSize = new Vector2(16, 8), CircleOfTransparencyRadius = 4 };
            u.WorldMatrix.M41 = 5;
            Assert.Equal(new[] { "uniforms vertex" }, With(u));
            u.MatrixTransform.M11 = 2;
            Assert.Equal(new[] { "uniforms vertex" }, With(u));
            u.LandCameraQ = 9;
            Assert.Equal(new[] { "uniforms vertex" }, With(u));
            u.Brightlight = 1;
            Assert.Equal(new[] { "uniforms pixel" }, With(u));
            u.CircleOfTransparencyRadius = 0;
            Assert.Equal(new[] { "uniforms pixel" }, With(u));
            Assert.Equal(0, MemoryMarshal.Read<SdlGpuUniforms>(_gpu.PixelUniforms).InverseRadius);
            u.ViewportSize.X = 5;
            Assert.Equal(new[] { "uniforms vertex", "uniforms pixel" }, With(u));
            Assert.Empty(With(u));
        }

        [Fact]
        public void ANullTexture_BindsTheDummy()
        {
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            Set();
            _device.Bind(1, null, GfxSampler.PointClamp);
            Draw();
            string bound = Assert.Single(_gpu.Take(), c => c.StartsWith("textures"));
            string dummy = bound.Split(' ')[2];
            Assert.StartsWith("own-", dummy);

            // disposed while bound, and SDL may give its handle to the next one
            _device.Bind(1, _other, GfxSampler.PointClamp);
            Draw();
            _other.Dispose();
            _gpu.Take();
            Draw();
            Assert.Contains($"textures1: {dummy}", _gpu.Take());

            // slot 3 is only for the land clip, and then it is bound
            _device.Bind(3, null, GfxSampler.PointClamp);
            Draw();
            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("textures"));
            _device.SetPipeline(GfxProgram.LandClip, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
            Draw();
            Assert.Contains($"textures3: {dummy}", _gpu.Take());
        }

        // ---- draws ----

        [Fact]
        public void DrawInstanced_UsesFirstInstance()
        {
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            Set(GfxProgram.HueInstanced);
            _device.DrawInstanced(_instances, 3, 2);
            List<string> calls = _gpu.Take();
            Assert.Contains("bind vertices1:buffer3", calls);
            Assert.Equal("draw 4 x 2 from 3", calls[^1]);
            _device.DrawInstanced(_instances, 5, 1);
            Assert.Equal(new[] { "draw 4 x 1 from 5" }, _gpu.Take()); // no new binding

            // the strip gives the triangles 0 1 2 and 1 3 2 of the interface
            FakeSdlGpu.Pipeline pipeline = _gpu.Pipelines.First(p => p.Vertex.Entry == "InstanceVertex");
            Assert.All(_gpu.Pipelines, p => Assert.Equal(p.Vertex.Entry == "InstanceVertex" ? SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLESTRIP : SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLELIST, p.Primitive));
            Assert.Equal(new uint[] { 0, 1, 2, 3, 4 }, pipeline.Attributes.Select(a => a.location));
            Assert.Equal(new uint[] { 0, 0, 16, 32, 40 }, pipeline.Attributes.Select(a => a.offset));
            Assert.Equal(SDL_GPUVertexElementFormat.SDL_GPU_VERTEXELEMENTFORMAT_UBYTE4, pipeline.Attributes[4].format);
        }

        [Fact]
        public void QuadsAndInstances_KeepTheirBuffersBound()
        {
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);

            for (int i = 0; i < 3; i++)
            {
                Set(GfxProgram.HueInstanced);
                _device.DrawInstanced(_instances, i, 1);
                Set();
                Draw();
                List<string> calls = _gpu.Take();
                if (i > 0) Assert.DoesNotContain(calls, c => c.StartsWith("bind vertices") || c.StartsWith("bind indices"));
            }

            _device.Write(_instances, 0, new byte[44], GfxWrite.Discard);
            Set(GfxProgram.HueInstanced);
            _device.DrawInstanced(_instances, 0, 1);
            Assert.Single(_gpu.Take(), c => c == "bind vertices1:buffer3");
        }

        // ---- pipelines ----

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Depth_Free_Target_Pipelines_Are_Built_Before_The_First_Draw(bool instanced)
        {
            var border = _device.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            int before = _gpu.Pipelines.Count;
            foreach (var blend in new[] { GfxBlend.Opaque, GfxBlend.AlphaBlend, GfxBlend.Additive })
            {
                _device.BeginPass(border, GfxLoad.Clear, GfxLoad.Discard, default);
                Set(instanced ? GfxProgram.HueInstanced : GfxProgram.Hue, blend);
                if (instanced) _device.DrawInstanced(_instances, 0, 1);
                else Draw();
            }
            Assert.Equal(before, _gpu.Pipelines.Count);
        }

        // FakeSdlGpu tells of a buffer that goes while the open pass has it bound: SDL's Direct3D 12 driver would read it again
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void ABufferThatTheOpenPassHasBound_EndsThePass_WhenItGoes(int which)
        {
            GfxBuffer quads = _device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 8, true), indices = _device.CreateBuffer(GfxBufferKind.Indices16, 24, true);
            GfxBuffer instances = _device.CreateBuffer(GfxBufferKind.SpriteInstances, 44 * 8, true);
            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Clear, _blue);
            Set();
            _device.DrawIndexed(quads, indices, 0, 6);
            Set(GfxProgram.HueInstanced);
            _device.DrawInstanced(instances, 0, 2);
            _gpu.Take();

            new[] { quads, instances, indices }[which].Dispose();
            Assert.Empty(_gpu.Errors);
            Assert.Equal("end", _gpu.Take()[0]);

            Set();
            Draw(); // the pass goes on, with what was drawn
            Assert.Contains("pass:texture3 LOAD texture4 LOAD/LOAD", _gpu.Take());
        }

        [Fact]
        public void ABufferThatIsNotBound_LeavesThePassOpen()
        {
            GfxBuffer other = _device.CreateBuffer(GfxBufferKind.QuadVertices, 48, true);
            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Clear, _blue);
            Set();
            Draw();
            _gpu.Take();
            other.Dispose();
            Assert.DoesNotContain("end", _gpu.Take());
        }

        [Fact]
        public void EveryBlendAndDepth_HasItsPipeline()
        {
            GfxTarget depthOnly = _device.CreateTarget(8, 8, GfxFormat.R32F, GfxDepthBuffer.Depth, true), plain = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            var seen = new HashSet<FakeSdlGpu.Pipeline>();

            foreach (GfxTarget target in new[] { null, _target, depthOnly, plain })
            {
                foreach (GfxProgram program in new[] { GfxProgram.Hue, GfxProgram.HueInstanced, GfxProgram.LandClip, GfxProgram.LandSurface })
                {
                    _device.BeginPass(target, GfxLoad.Discard, GfxLoad.Discard, default);

                    foreach (GfxBlend blend in Enum.GetValues<GfxBlend>())
                    {
                        foreach (GfxDepth depth in Enum.GetValues<GfxDepth>())
                        {
                            Set(program, blend, depth);
                            _gpu.Take();
                            if (program == GfxProgram.HueInstanced) _device.DrawInstanced(_instances, 0, 1); else Draw();
                            FakeSdlGpu.Pipeline p = Bound();
                            Assert.Equal(target != _target, seen.Add(p)); // it shares those of the back buffer
                            Assert.Equal(program == GfxProgram.HueInstanced ? "InstanceVertex" : program == GfxProgram.Hue ? "QuadVertex" : program + "Vertex", p.Vertex.Entry);
                            Assert.Equal(program is GfxProgram.Hue or GfxProgram.HueInstanced ? "HuePixel" : program + "Pixel", p.Pixel.Entry);
                            bool tested = depth is GfxDepth.Read or GfxDepth.ReadWrite && target != plain, stencil = depth > GfxDepth.Read && target != plain && target != depthOnly;
                            Assert.Equal((tested, stencil), ((bool)p.Depth.enable_depth_test, (bool)p.Depth.enable_stencil_test));
                            Assert.Equal(SDL_GPUCullMode.SDL_GPU_CULLMODE_BACK, p.Rasterizer.cull_mode);
                            Assert.Equal(SDL_GPUFrontFace.SDL_GPU_FRONTFACE_CLOCKWISE, p.Rasterizer.front_face);
                            Assert.True(p.Rasterizer.enable_depth_clip);
                        }
                    }
                }
            }

            Assert.Throws<NotSupportedException>(() => _device.SetPipeline(GfxProgram.HueGeo, GfxBlend.Opaque, GfxDepth.Off, 0));
        }

        [Fact]
        public void TheKnownPipelines_AreBuiltAtTheStart()
        {
            int known = _gpu.Pipelines.Count;
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            var logged = new List<string>();
#if CUO_DEVTOOLS
            _device.Log = logged.Add;
#endif

            // those of a frame: the world, its effects and lights, the UI
            foreach (GfxProgram program in new[] { GfxProgram.Hue, GfxProgram.HueInstanced })
            {
                foreach ((GfxBlend blend, GfxDepth depth) in new[]
                {
                    (GfxBlend.AlphaBlend, GfxDepth.Off), (GfxBlend.AlphaBlend, GfxDepth.ReadWrite), (GfxBlend.AlphaBlend, GfxDepth.Read), (GfxBlend.Opaque, GfxDepth.Off),
                    (GfxBlend.Additive, GfxDepth.ReadWrite), (GfxBlend.NonPremultiplied, GfxDepth.Read), (GfxBlend.Multiply, GfxDepth.Off), (GfxBlend.AltLights, GfxDepth.Off),
                    (GfxBlend.NoColour, GfxDepth.StencilWrite), (GfxBlend.Additive, GfxDepth.StencilNotEqual), (GfxBlend.LightBake, GfxDepth.StencilNotEqual), (GfxBlend.BakedLight, GfxDepth.Off)
                })
                {
                    Set(program, blend, depth);
                    if (program == GfxProgram.HueInstanced) _device.DrawInstanced(_instances, 0, 1); else Draw();
                }
            }

            Assert.Equal(known, _gpu.Pipelines.Count);
            Assert.Empty(logged);

            for (int i = 0; i < 3; i++)
            {
                Set(GfxProgram.LandClip, GfxBlend.LightBake);
                Draw();
                Set();
                Draw();
            }

            Assert.Equal(known + 1, _gpu.Pipelines.Count);
#if CUO_DEVTOOLS
            Assert.Contains("LandClip", Assert.Single(logged));
#endif
        }

        [Fact]
        public void APipelineThatCannotBeMade_DrawsNothing_AndIsAskedForOnce()
        {
            int asked = 0;
            var failed = new List<string>();
            _device.PipelineFailed = failed.Add;
            _gpu.NoPipelineFor = _ => ++asked > 0;
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            Set(GfxProgram.LandClip);
            Draw();
            Draw();
            Assert.Equal(1, asked);
            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("draw"));
            Assert.Contains("fake reason", Assert.Single(failed));
            Assert.False(_device.IsLost);
            Set();
            Draw();
            Assert.Contains("draw 6 from 0", _gpu.Take());

            // at the start it is an error, so that the host can take another driver; nothing is left behind
            var gpu = new FakeSdlGpu { NoPipelineFor = p => p.Vertex.Entry == "InstanceVertex" };
            Assert.Throws<InvalidOperationException>(() => new SdlGpuGfxDevice(gpu, 1, 8, 8));
            Assert.Equal(0, gpu.Alive);
        }

        [Fact]
        public void LandClip_IsRefused_BeforeADraw_WithoutItsPipelines()
        {
            _gpu.NoPipelineFor = p => p.Pixel.Entry == "LandClipPixel";
            Assert.Contains("LandClip", _device.PrepareLandClip());
            int made = _gpu.Pipelines.Count;
            Assert.NotNull(_device.PrepareLandClip());
            Assert.Equal(made, _gpu.Pipelines.Count);
        }

        [Fact]
        public void LandClip_KeepsWhatADrawHasBuilt()
        {
            var fresh = new FakeSdlGpu();
            using (var other = new SdlGpuGfxDevice(fresh, 1, 8, 8)) Assert.Null(other.PrepareLandClip());

            GfxTarget surface = _device.CreateTarget(16, 8, GfxFormat.R32F, GfxDepthBuffer.Depth, true);
            _device.BeginPass(surface, GfxLoad.Clear, GfxLoad.Clear, _blue);
            Set(GfxProgram.LandSurface, GfxBlend.Opaque, GfxDepth.ReadWrite);
            Draw();
            Assert.Null(_device.PrepareLandClip());
            Assert.Equal(fresh.Pipelines.Count, _gpu.Pipelines.Count);
        }

        [Fact]
        public void LandClip_BuildsItsPipelines_Once()
        {
            int before = _gpu.Pipelines.Count;
            Assert.Null(_device.PrepareLandClip());
            int made = _gpu.Pipelines.Count;
            Assert.True(made > before);
            Assert.Null(_device.PrepareLandClip());
            using GfxTarget surface = _device.CreateTarget(16, 8, GfxFormat.R32F, GfxDepthBuffer.Depth, true);
            _device.BeginPass(surface, GfxLoad.Clear, GfxLoad.Clear, _blue);
            Set(GfxProgram.LandSurface, GfxBlend.Opaque, GfxDepth.ReadWrite);
            Draw();
            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Clear, _blue);
            Set(GfxProgram.LandClip, GfxBlend.AlphaBlend, GfxDepth.ReadWrite);
            Draw();
            Assert.Equal(made, _gpu.Pipelines.Count);
        }

        [Fact]
        public void TheShaders_AreInTheFormatOfTheDevice()
        {
            foreach ((SDL_GPUShaderFormat has, SDL_GPUShaderFormat taken) in new[]
            {
                (SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL),
                (SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC),
                (SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_METALLIB, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL)
            })
            {
                var gpu = new FakeSdlGpu { Formats = has };
                using (new SdlGpuGfxDevice(gpu, 1, 8, 8)) Assert.All(gpu.Pipelines, p => Assert.Equal((taken, taken), (p.Vertex.Format, p.Pixel.Format)));
                Assert.Equal(0, gpu.Alive);
            }
        }

        [Fact]
        public void SteadyDraws_AllocateNothing()
        {
            var device = new SdlGpuGfxDevice(new SilentSdlGpu(), 1, 64, 32);
            GfxTarget target = device.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxTexture a = device.CreateTexture(4, 4, GfxFormat.Rgba8), b = device.CreateTexture(4, 4, GfxFormat.Rgba8);
            GfxBuffer vertices = device.CreateBuffer(GfxBufferKind.QuadVertices, 480, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 120, true), instances = device.CreateBuffer(GfxBufferKind.SpriteInstances, 440, true);
            var data = new byte[440];

            AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    device.BeginPass((i & 1) == 0 ? target : null, GfxLoad.Clear, GfxLoad.Clear, _blue);
                    device.Write(instances, 0, data, GfxWrite.Discard);
                    device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(i + 1, 8) });
                    for (int slot = 0; slot < 4; slot++) device.Bind(slot, (i & 1) == 0 ? a : b, GfxSampler.PointClamp);
                    device.SetPipeline(GfxProgram.Hue, (GfxBlend)(i % 13), (GfxDepth)(i % 5), i);
                    device.SetScissor(GfxClip.Rect, new Rectangle(i, 1, 5, 5));
                    device.DrawIndexed(vertices, indices, 0, 6);
                    device.SetPipeline(GfxProgram.HueInstanced, (GfxBlend)(i % 13), GfxDepth.Off, 0);
                    device.DrawInstanced(instances, i % 10, 1);
                }

                device.Submit();
            }, operationsPerBatch: 20);
        }
    }
}
