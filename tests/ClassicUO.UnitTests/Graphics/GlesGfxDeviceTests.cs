// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Gles;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>The OpenGL calls of <see cref="GlesGfxDevice"/>, on <see cref="FakeGl"/>. What a driver makes of them no test
    /// here can say.</summary>
    public sealed class GlesGfxDeviceTests : IDisposable
    {
        private const int Width = 800, Height = 600;
        private static readonly GfxClear Black = new(new Vector4(0, 0, 0, 1));

        private readonly FakeGl _gl = new();
        private readonly GlesGfxDevice _device;
        private readonly GfxTexture _a, _b, _hues;
        private readonly GfxBuffer _quads, _instances, _indices;
        private readonly GfxTarget _target;

        public GlesGfxDeviceTests()
        {
            _device = New(_gl);
            _a = _device.CreateTexture(16, 16, GfxFormat.Rgba8);
            _b = _device.CreateTexture(16, 16, GfxFormat.Rgba8);
            _hues = _device.CreateTexture(16, 16, GfxFormat.Rgba8);
            _quads = _device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 40, true);
            _instances = _device.CreateBuffer(GfxBufferKind.SpriteInstances, 44 * 10, true);
            _indices = _device.CreateBuffer(GfxBufferKind.Indices16, 120, true);
            _device.Write(_indices, 0, new byte[120], GfxWrite.Discard);
            _target = _device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            _gl.Take();
        }

        private static GlesGfxDevice New(FakeGl gl) => new(gl.Load(), GlesShaders.Load(), Width, Height);

        public void Dispose() => Assert.Empty(_gl.Errors);

        private void Ready(GfxProgram program = GfxProgram.Hue, GfxTarget target = null)
        {
            _device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, Black);
            _device.SetPipeline(program, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
            _device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(Width, Height) });
            _device.Bind(0, _a, GfxSampler.PointClamp);
            _device.Bind(1, _hues, GfxSampler.PointClamp);
            _device.Bind(2, _hues, GfxSampler.PointClamp);
        }

        private FakeGl.Draw Draw(int first = 0, int count = 6)
        {
            _device.DrawIndexed(_quads, _indices, first, count);

            return _gl.Draws[^1];
        }

        private FakeGl.Draw DrawInstanced(int first = 0, int count = 1)
        {
            _device.DrawInstanced(_instances, first, count);

            return _gl.Draws[^1];
        }

        private static uint Id(GfxTexture texture) => texture is GlesTexture t ? t.Id : ((GlesTarget)texture).Id;

        // ---- passes and clears ----

        // FakeGl reports a clear that is limited
        [Fact]
        public void Clear_IgnoresScissorAndMasks_AndRestoresThem()
        {
            Ready();
            _device.SetScissor(GfxClip.Rect, new Rectangle(1, 2, 3, 4));
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.NoColour, GfxDepth.Read, 0);
            FakeGl.Draw before = Draw();
            Assert.True(!before.Mask && !before.DepthMask && before.Scissor != null);

            _device.Clear(GfxClearParts.Colour | GfxClearParts.Depth | GfxClearParts.Stencil, new GfxClear(new Vector4(-1, 2, 3, 4), 0.5f, 7));
            Assert.Equal("clear:4500 fb0 -1,2,3,4/0.5/7", _gl.Calls[^1]);
            FakeGl.Draw after = Draw();
            Assert.True(!after.Mask && !after.DepthMask);
            Assert.Equal(before.Scissor, after.Scissor);

            // the stencil's mask, which only light masks close
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Additive, GfxDepth.StencilNotEqual, 3);
            Assert.Equal(0u, Draw().StencilValues.Mask);
            _device.Clear(GfxClearParts.Stencil, new GfxClear(default, 1, 9));
            Assert.Equal(9, _gl.ClearStencil);
            Assert.Equal((Gl.NOTEQUAL, 3, Gl.KEEP, 0u), Draw().StencilValues);
        }

        [Fact]
        public void Clear_SendsItsValues_OnlyWhenTheyChanged()
        {
            const GfxClearParts all = GfxClearParts.Colour | GfxClearParts.Depth | GfxClearParts.Stencil;

            int Calls(in GfxClear clear)
            {
                int before = _gl.Count;
                _device.Clear(all, clear);
                Assert.Equal((clear.Colour, clear.Depth, clear.Stencil), (_gl.ClearColour, _gl.ClearDepth, _gl.ClearStencil));

                return _gl.Count - before;
            }

            var red = new Vector4(1, 0, 0, 1);
            Ready();
            Calls(Black);
            Assert.Equal(1, Calls(Black)); // the clear alone
            Assert.Equal(2, Calls(new GfxClear(red)));
            Assert.Equal(2, Calls(new GfxClear(red, 0.5f)));
            Assert.Equal(2, Calls(new GfxClear(red, 0.5f, 3)));

            _gl.ClearColour = default; // something else used the context
            _gl.ClearDepth = _gl.ClearStencil = 0;
            _device.ForgetState();
            Calls(new GfxClear(red, 0.5f, 3));
        }

        [Fact]
        public void Clear_LeavesOutWhatTheTargetHasNot()
        {
            GfxTarget colour = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            GfxTarget depth = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.Depth, true);
            _device.BeginPass(colour, GfxLoad.Clear, GfxLoad.Clear, Black);
            Assert.StartsWith("clear:4000 ", _gl.Calls[^1]);
            _gl.Take();
            _device.Clear(GfxClearParts.Depth | GfxClearParts.Stencil, Black);
            Assert.Empty(_gl.Take());
            _device.BeginPass(depth, GfxLoad.Clear, GfxLoad.Clear, Black);
            Assert.StartsWith("clear:4100 ", _gl.Calls[^1]);
        }

        [Fact]
        public void APassThatDiscards_AndDrawsNothing_MakesNoCall()
        {
            Ready(target: _target);
            Draw();
            _gl.Take();
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            Assert.Empty(_gl.Take());

            // the draw starts it, once
            Draw();
            Assert.Equal(new[] { "draw framebuffer:0", "invalidate:fb0 1800,1801,1802" }, _gl.Take()[..2]);
            Draw();
            Assert.Single(_gl.Take());

            _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Discard, Black);
            Assert.Equal("invalidate:fb1 821A", _gl.Take()[1]);

            // what is kept is not invalidated, also not by the pass before that drew nothing
            _device.BeginPass(_target, GfxLoad.Discard, GfxLoad.Discard, default);
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            Draw();
            Assert.DoesNotContain(_gl.Take(), c => c.StartsWith("invalidate"));
        }

        // the back buffer has OpenGL's origin at the bottom; a target is drawn upside down and has ours
        [Fact]
        public void Scissor_IsMirrored_OnTheBackBufferAndOnTargets()
        {
            Ready();
            _device.SetViewport(new Rectangle(10, 20, 100, 50));
            _device.SetScissor(GfxClip.Rect, new Rectangle(1, 2, 30, 40));
            FakeGl.Draw draw = Draw();
            Assert.Equal(new Rectangle(10, Height - 20 - 50, 100, 50), draw.Viewport);
            Assert.Equal(new Rectangle(1, Height - 2 - 40, 30, 40), draw.Scissor);
            Assert.Equal((1f, Gl.CW), (draw.Uniforms[36], draw.FrontFace));

            Ready(target: _target);
            _device.SetViewport(new Rectangle(3, 4, 50, 20));
            _device.SetScissor(GfxClip.Rect, new Rectangle(1, 2, 30, 10));
            draw = Draw();
            Assert.Equal(new Rectangle(3, 4, 50, 20), draw.Viewport);
            Assert.Equal(new Rectangle(1, 2, 30, 10), draw.Scissor);
            Assert.Equal((-1f, Gl.CCW), (draw.Uniforms[36], draw.FrontFace));

            // back again with the same uniforms: the sign is sent, and no clip is left
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            draw = Draw();
            Assert.Equal((1f, Gl.CW), (draw.Uniforms[36], draw.FrontFace));
            Assert.Null(draw.Scissor);
            Assert.Equal(new Rectangle(0, 0, Width, Height), draw.Viewport);

            // what is outside of the target has no effect, and mirroring it does not overflow
            _device.SetScissor(GfxClip.Rect, new Rectangle(700, 500, int.MaxValue, int.MaxValue));
            Assert.Equal(new Rectangle(700, 0, 100, 100), Draw().Scissor);
            _device.SetScissor(GfxClip.Rect, new Rectangle(int.MaxValue, int.MaxValue, 5, 5));
            Assert.Equal(new Rectangle(Width, 0, 0, 0), Draw().Scissor);
        }

        // ---- draws ----

        [Fact]
        public void DrawInstanced_MovesTheOffsets_ByFirstInstance()
        {
            Ready(GfxProgram.HueInstanced);
            FakeGl.Draw draw = DrawInstanced(3, 2);
            Assert.Equal("draw:6@0x2", draw.Call);
            Assert.Equal(new nint[] { 0, 132, 148, 164, 172 }, draw.Attributes.Select(a => a.Offset));
            Assert.Equal(new uint[] { 0, 1, 1, 1, 1 }, draw.Attributes.Select(a => a.Divisor));
            Assert.Equal(new[] { 2, 4, 4, 2, 4 }, draw.Attributes.Select(a => a.Size));
            Assert.Equal(new uint[] { Gl.FLOAT, Gl.FLOAT, Gl.FLOAT, Gl.FLOAT, Gl.UNSIGNED_BYTE }, draw.Attributes.Select(a => a.Type));
            Assert.All(draw.Attributes, a => Assert.True(a.Enabled));
            Assert.Equal(new float[] { 0, 1, 0, 1, 1, 0 }, draw.X); // the corners, in the order of the interface

            _gl.Take();
            DrawInstanced(3, 1);
            Assert.Equal(new[] { "draw:6@0x1" }, _gl.Take()); // the offsets stand

            // and back to quads: four attributes per vertex, none of them per instance
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
            draw = Draw(6, 12);
            Assert.Equal("draw:12@12", draw.Call);
            Assert.Equal(new nint[] { 0, 12, 24, 36 }, draw.Attributes[..4].Select(a => a.Offset));
            Assert.All(draw.Attributes[..4], a => Assert.Equal((true, 3, 48, 0u), (a.Enabled, a.Size, a.Stride, a.Divisor)));
            Assert.False(draw.Attributes[4].Enabled);
            Assert.NotEqual(_gl.Draws[0].Program, draw.Program);
        }

        [Fact]
        public void TheUniforms_AreTheFirstNineRegisters()
        {
            Ready();
            var uniforms = new GfxUniforms { ViewportSize = new Vector2(255, 1080), Brightlight = 7, CircleOfTransparencyRadius = 8, GeoCam = 9, LandCameraQ = 10 };
            MemoryMarshal.Cast<GfxUniforms, float>(new Span<GfxUniforms>(ref uniforms))[..32].Fill(3);
            _device.SetUniforms(uniforms);
            float[] sent = Draw().Uniforms;
            Assert.Equal(Enumerable.Repeat(3f, 32).Concat(new float[] { 255, 1080, 7, 8, 1, 0.5f / 255, 0.5f / 1080, 0.125f }), sent);

            // the other program has its own copy
            _device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
            Assert.Equal(sent, DrawInstanced().Uniforms);

            // what no program here reads is no change
            _gl.Take();
            uniforms.GeoCam = 11;
            _device.SetUniforms(uniforms);
            DrawInstanced();
            Assert.Single(_gl.Take());
        }

        [Fact]
        public void TheSlots_AreTheUnitsOfTheProgram()
        {
            Assert.Equal(6, _gl.Units.Count);
            Assert.All(_gl.Units, u => Assert.Equal(Array.IndexOf(new[] { "Art", "Hues", "Lights" }, u.Key.Split('.')[1]), u.Value));

            Ready();
            _device.Bind(2, _b, GfxSampler.LinearClamp);
            FakeGl.Draw draw = Draw();
            Assert.Equal(new[] { Id(_a), Id(_hues), Id(_b) }, draw.Textures);
            int[] filters = draw.Samplers.Select(s => _gl.SamplerObjects[s][Gl.TEXTURE_MIN_FILTER]).ToArray();
            Assert.Equal(new[] { (int)Gl.NEAREST, (int)Gl.NEAREST, (int)Gl.LINEAR }, filters);
            Assert.All(draw.Samplers, s => Assert.Equal(_gl.SamplerObjects[s][Gl.TEXTURE_MIN_FILTER], _gl.SamplerObjects[s][Gl.TEXTURE_MAG_FILTER]));
            Assert.All(draw.Samplers, s => Assert.Equal(((int)Gl.CLAMP_TO_EDGE, (int)Gl.CLAMP_TO_EDGE),
                (_gl.SamplerObjects[s][Gl.TEXTURE_WRAP_S], _gl.SamplerObjects[s][Gl.TEXTURE_WRAP_T])));
        }

        // in every order: what one leaves behind must not change the next. The values are compared with FNA's in GfxStateTableTests.
        [Fact]
        public void EveryBlendAndDepth_HasItsGlValues()
        {
            Ready();
            var all = Enum.GetValues<GfxBlend>().SelectMany(b => Enum.GetValues<GfxDepth>().Select(d => (Blend: b, Depth: d))).ToArray();
            var random = new Random(1);

            for (int i = 0; i < 2000; i++)
            {
                (GfxBlend blend, GfxDepth depth) = all[i < all.Length ? i : random.Next(all.Length)];
                int reference = random.Next(256);
                _device.SetPipeline(GfxProgram.Hue, blend, depth, reference);

                if (random.Next(20) == 0)
                {
                    _device.Clear(GfxClearParts.Colour | GfxClearParts.Depth | GfxClearParts.Stencil, Black);
                }

                FakeGl.Draw draw = Draw();
                GlesStates.BlendValues b = GlesStates.Blend(blend);
                GlesStates.DepthValues d = GlesStates.Depth(depth);
                Assert.Equal((b.Writes, b.Enabled), (draw.Mask, draw.Blending));
                Assert.Equal((d.Test, d.Stencil), (draw.DepthTest, draw.Stencil));
                if (b.Enabled) Assert.Equal((b.Source, b.Destination, b.AlphaSource, b.AlphaDestination, b.Equation), draw.Blend);
                if (d.Test) Assert.Equal(d.Write, draw.DepthMask);
                if (d.Stencil) Assert.Equal((d.Function, reference, d.Pass, d.StencilMask), draw.StencilValues);
            }

            Assert.Equal(Gl.LEQUAL, _gl.DepthFunc);
            Assert.DoesNotContain(Gl.DITHER, _gl.Enabled);
            Assert.Contains(Gl.CULL_FACE, _gl.Enabled);
        }

        // the switches that lead to the others are for other backends
        [Theory]
        [InlineData(GfxProgram.HueGeo)]
        [InlineData(GfxProgram.LandClip)]
        [InlineData(GfxProgram.LandSurface)]
        public void AProgramItDoesNotHave_IsRefused(GfxProgram program)
        {
            Ready();
            Assert.Throws<NotSupportedException>(() => _device.SetPipeline(program, GfxBlend.AlphaBlend, GfxDepth.Off, 0));
            Assert.Throws<InvalidOperationException>(() => Draw());
        }

        [Fact]
        public void SameState_MakesNoGlCall()
        {
            foreach (GfxTarget target in new[] { null, _target })
            {
                void Same()
                {
                    _device.SetViewport(new Rectangle(0, 0, 60, 30));
                    _device.SetScissor(GfxClip.Rect, new Rectangle(1, 2, 3, 4));
                    _device.SetPipeline(GfxProgram.Hue, GfxBlend.LightBake, GfxDepth.StencilNotEqual, 5);
                    _device.SetUniforms(new GfxUniforms { Brightlight = float.NaN });
                    _device.Bind(0, _a, GfxSampler.LinearClamp);
                    _device.Bind(1, _hues, GfxSampler.PointClamp);
                    _device.Bind(2, _hues, GfxSampler.PointClamp);
                }

                Ready(target: target);
                Same();
                Draw();
                _gl.Take();
                Same();
                Draw();
                Same();
                Draw();
                Assert.Equal(new[] { "draw:6@0", "draw:6@0" }, _gl.Take());

                // there and back between two draws
                _device.SetPipeline(GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 0);
                _device.Bind(0, _b, GfxSampler.PointClamp);
                Same();
                Draw();
                Assert.Equal(new[] { "draw:6@0" }, _gl.Take());

                // a texture and nothing else
                _device.Bind(0, _b, GfxSampler.LinearClamp);
                Draw();
                Assert.Equal(new[] { $"texture:0={Id(_b)}", "draw:6@0" }, _gl.Take().Where(c => !c.StartsWith("unit")));
            }

            // a pass that keeps the same target changes nothing but the clip
            _device.SetScissor(GfxClip.None, default);
            _device.SetViewport(_target.Bounds);
            Draw();
            _gl.Take();
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            Draw();
            Assert.Equal(new[] { "draw:6@0" }, _gl.Take());
        }

        [Fact]
        public void AfterForgetState_AllIsSentAgain()
        {
            Ready();
            _device.SetScissor(GfxClip.Rect, new Rectangle(1, 2, 3, 4));
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Additive, GfxDepth.ReadWrite, 0);
            FakeGl.Draw before = Draw();

            // something else used the context
            _gl.Enabled.Clear();
            _gl.Enabled.Add(Gl.DITHER);
            _gl.Enabled.Add(Gl.STENCIL_TEST);
            _gl.VertexArray = _gl.Program = _gl.ArrayBuffer = _gl.ElementBuffer = _gl.StencilMask = 0;
            _gl.Unit = 9;
            _gl.DrawFramebuffer = _gl.ReadFramebuffer = 1;
            _gl.BoundTextures.AsSpan().Clear();
            _gl.BoundSamplers.AsSpan().Clear();
            _gl.ColourMask = _gl.DepthMask = false;
            _gl.FrontFace = Gl.CCW;
            _gl.Viewport = _gl.Scissor = default;
            _gl.BlendFunc = default;
            _gl.Equation = _gl.DepthFunc = 0;
            _gl.UnpackAlignment = 8;
            _gl.Programs[_gl.Draws[^1].Program].AsSpan().Clear();
            _device.ForgetState();
            Assert.Throws<InvalidOperationException>(() => Draw());

            Ready();
            _device.SetScissor(GfxClip.Rect, new Rectangle(1, 2, 3, 4));
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Additive, GfxDepth.ReadWrite, 0);
            FakeGl.Draw after = Draw();
            Assert.Equivalent(before, after, strict: true);
            Assert.Equal(Gl.LEQUAL, _gl.DepthFunc);
            Assert.DoesNotContain(Gl.DITHER, _gl.Enabled);
            Assert.Contains(Gl.CULL_FACE, _gl.Enabled);
            _device.Update(_a, new Rectangle(0, 0, 1, 1), new byte[4]);
            Assert.Equal(4, _gl.UnpackAlignment);
        }

        // ---- resources ----

        [Fact]
        public void Discard_GivesNewStorage()
        {
            foreach (GfxBuffer buffer in new[] { _quads, _instances, _indices })
            {
                uint id = ((GlesBuffer)buffer).Id;
                FakeGl.Buffer native = _gl.Buffers[id];
                _device.Write(buffer, 0, new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 }, GfxWrite.Append);
                int storages = native.Storages;
                _gl.Take();

                _device.Write(buffer, 0, new byte[] { 1, 2, 3, 4 }, GfxWrite.Discard);
                _device.Write(buffer, 4, new byte[] { 5, 6 }, GfxWrite.Append);
                Assert.Equal(storages + 1, native.Storages);
                Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 0, 0 }, native.Data[..8]);
                Assert.Equal(new[] { $"bufferdata:{id}+{buffer.SizeInBytes}", $"write:{id}@0+4", $"write:{id}@4+2" }, _gl.Take());
            }

            // the pointers of the attributes stay good
            _device.Write(_indices, 0, new byte[120], GfxWrite.Discard);
            Ready();
            Draw();
            _gl.Take();
            _device.Write(_quads, 0, new byte[48], GfxWrite.Discard);
            Draw();
            Assert.DoesNotContain(_gl.Take(), c => c.StartsWith("pointer"));

            // a static buffer has the storage it was made with
            GfxBuffer fixedOne = _device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            _device.Write(fixedOne, 0, new byte[12], GfxWrite.Discard);
            Assert.Equal(1, _gl.Buffers[((GlesBuffer)fixedOne).Id].Storages);
        }

        // without an extension ES has no target of floats; Bgra5551 is a texture only, as Bgr565
        [Fact]
        public void R32F_AndTargetsOf16Bit_AreNotSupported()
        {
            Assert.False(_device.Supports(GfxFormat.R32F, false) || _device.Supports(GfxFormat.R32F, true));
            Assert.Throws<ArgumentException>(() => _device.CreateTexture(4, 4, GfxFormat.R32F));
            Assert.Null(_device.CreateTarget(4, 4, GfxFormat.R32F, GfxDepthBuffer.None, true));
            Assert.True(_device.Supports(GfxFormat.Bgra5551, false) && !_device.Supports(GfxFormat.Bgra5551, true));
            Assert.Null(_device.CreateTarget(4, 4, GfxFormat.Bgra5551, GfxDepthBuffer.None, true));
            Assert.True(_device.Supports(GfxFormat.Rgba8, false) && _device.Supports(GfxFormat.Rgba8, true));
            Assert.True(_device.Supports(GfxFormat.Bgr565, false) && !_device.Supports(GfxFormat.Bgr565, true));
        }

        // FakeGl checks that rows of an odd width have no gaps
        [Fact]
        public void Bgr565_GoesUp_WithRedInTheTopBits()
        {
            GfxTexture texture = _device.CreateTexture(5, 4, GfxFormat.Bgr565);
            Assert.Contains("storage:8D62,5x4", _gl.Take());
            _device.Update(texture, new Rectangle(1, 1, 3, 2), new byte[12]);
            Assert.Equal(new[] { "pixelstore:CF5,2", $"upload:{Id(texture)}@1,1,3,2 1907,8363" }, _gl.Take());
            _device.Update(_a, new Rectangle(0, 0, 1, 1), new byte[4]);
            Assert.Equal(new[] { $"texture:3={Id(_a)}", "pixelstore:CF5,4", $"upload:{Id(_a)}@0,0,1,1 1908,1401" }, _gl.Take());
        }

        /// <summary>The interface has alpha in the top bit, OpenGL ES 3.0 (table 3.5) in the lowest.</summary>
        private static ushort Rgba5551(int bgra5551) =>
            (ushort)(((bgra5551 >> 10 & 31) << 11) | ((bgra5551 >> 5 & 31) << 6) | ((bgra5551 & 31) << 1) | (bgra5551 >> 15));

        private static byte[] Values(int count, int first) =>
            MemoryMarshal.AsBytes<ushort>(Enumerable.Range(first, count).Select(i => (ushort)i).ToArray()).ToArray();

        [Fact]
        public void Bgra5551_GoesUp_RotatedIntoTheBitsOfRgb5A1()
        {
            Assert.Equal((0xF801, 0x07C1, 0x003F, 0x0001, 0xF800),
                (Rgba5551(0xFC00), Rgba5551(0x83E0), Rgba5551(0x801F), Rgba5551(0x8000), Rgba5551(0x7C00)));
            GfxTexture texture = _device.CreateTexture(256, 256, GfxFormat.Bgra5551);
            Assert.Contains("storage:8057,256x256", _gl.Take());
            byte[] values = Values(65536, 0), kept = (byte[])values.Clone();
            _device.Update(texture, texture.Bounds, values);
            ushort[] words = _gl.Textures[Id(texture)].Words;

            for (int i = 0; i < 65536; i++)
            {
                Assert.Equal(Rgba5551(i), words[i]);
            }

            Assert.Equal(kept, values); // the caller's data stays
        }

        // more than the buffer of the conversion: whole rows at a time, of an odd width
        [Fact]
        public void Bgra5551_GoesUp_InPiecesOfWholeRows()
        {
            const int width = 1001, height = 300;
            GfxTexture texture = _device.CreateTexture(width, height, GfxFormat.Bgra5551);
            _gl.Take();
            _device.Update(texture, texture.Bounds, Values(width * height, 0));
            uint id = Id(texture);
            Assert.Equal(new[] { "pixelstore:CF5,2", $"upload:{id}@0,0,1001,130 1908,8034", $"upload:{id}@0,130,1001,130 1908,8034", $"upload:{id}@0,260,1001,40 1908,8034" }, _gl.Take());

            var part = new Rectangle(333, 101, 335, 199);
            _device.Update(texture, part, Values(part.Width * part.Height, 40000));
            ushort[] words = _gl.Textures[id].Words;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int value = part.Contains(x, y) ? 40000 + (y - part.Y) * part.Width + x - part.X : y * width + x;
                    Assert.Equal(Rgba5551((ushort)value), words[y * width + x]);
                }
            }

            _device.Update(texture, new Rectangle(1000, 299, 1, 1), Values(1, 0x7C00));
            Assert.Equal(0xF800, words[^1]);

            // a part of more than one piece: the rows of a piece are those of the part, not of the texture
            var large = new Rectangle(57, 31, 901, 250);
            ushort[] before = (ushort[])words.Clone();
            _gl.Take();
            _device.Update(texture, large, Values(large.Width * large.Height, 7));
            Assert.Equal(new[] { $"upload:{id}@57,31,901,145 1908,8034", $"upload:{id}@57,176,901,105 1908,8034" }, _gl.Take().Where(c => c.StartsWith("upload:")));

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int at = y * width + x;
                    Assert.Equal(large.Contains(x, y) ? Rgba5551((ushort)(7 + (y - large.Y) * large.Width + x - large.X)) : before[at], words[at]);
                }
            }
        }

        [Fact]
        public void Bgra5551_Uploads_WithoutAllocation()
        {
            GfxTexture texture = _device.CreateTexture(1001, 300, GfxFormat.Bgra5551);
            byte[] values = Values(1001 * 300, 0);
            _gl.Record = false;
            _device.Update(texture, texture.Bounds, values);
            AllocationAssert.Zero(() => _device.Update(texture, texture.Bounds, values));
        }

        // what GameController.Load asks and WorldMapGump does with the answer
        [Fact]
        public unsafe void TheWorldMap_IsBgra5551()
        {
            bool before = WorldMapImage.Use16Bit;

            try
            {
                WorldMapImage.Use16Bit = false;
                WorldMapImage.ChooseFormat(_device);
                Assert.True(WorldMapImage.Use16Bit);

                void* rgba = NativeMemory.Alloc(3 * 4);
                new ReadOnlySpan<byte>(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255 }).CopyTo(new Span<byte>(rgba, 12));
                using WorldMapImage image = WorldMapImage.ConvertToBgra5551(WorldMapImage.AdoptNativeMemory(3, 1, rgba));
                GfxTexture texture = _device.CreateTexture(image.Width, image.Height, image.Format);
                _device.Update(texture, texture.Bounds, image.Span);
                Assert.Equal(new ushort[] { 0xF801, 0x07C1, 0x003F }, _gl.Textures[Id(texture)].Words);
            }
            finally
            {
                WorldMapImage.Use16Bit = before;
            }
        }

        [Fact]
        public void TheLimit_IsThatOfTexturesAndTargets()
        {
            Assert.Equal(16384, _device.MaxTextureSize);
            GlesGfxDevice small = New(new FakeGl { MaxTexture = 8192, MaxRenderbuffer = 4096 });
            Assert.Equal(4096, small.MaxTextureSize);
            Assert.Null(small.CreateTarget(4097, 1, GfxFormat.Rgba8, GfxDepthBuffer.None, true));
            Assert.False(small.IsLost);
        }

        [Fact]
        public void ReadPixels_ReturnsTopRowFirst()
        {
            // wider than the part that is turned over at a time
            var rect = new Rectangle(2, 5, 700, 3);
            var pixels = new byte[rect.Width * rect.Height * 4];
            Assert.True(_device.ReadPixels(null, rect, pixels));

            for (int y = 0; y < rect.Height; y++)
            {
                for (int x = 0; x < rect.Width; x++)
                {
                    int row = Height - 1 - (rect.Y + y);
                    Assert.Equal(new byte[] { (byte)(rect.X + x), (byte)row, (byte)(row >> 8), 0 }, pixels[((y * rect.Width + x) * 4)..][..4]);
                }
            }

            // a target was drawn upside down
            Ready();
            Draw();
            _gl.Take();
            rect = new Rectangle(1, 4, 2, 2);
            Assert.True(_device.ReadPixels(_target, rect, pixels));
            uint framebuffer = ((GlesTarget)_target).Framebuffer;
            Assert.Equal(new byte[] { 1, 4, 0, (byte)framebuffer, 2, 4, 0, (byte)framebuffer, 1, 5, 0, (byte)framebuffer }, pixels[..12]);

            // the pass goes on
            Draw();
            Assert.Equal(new[] { $"read framebuffer:{framebuffer}", $"read:fb{framebuffer} 1,4,2,2", "draw:6@0" }, _gl.Take());
        }

        [Fact]
        public void ResourcesCanGoAndBeWritten_InTheMiddleOfAFrame()
        {
            Ready();
            FakeGl.Draw before = Draw();
            _device.Update(_b, new Rectangle(0, 0, 1, 1), new byte[4]);
            _device.Update(_a, new Rectangle(0, 0, 1, 1), new byte[4]);
            GfxTexture other = _device.CreateTexture(4, 4, GfxFormat.Rgba8);
            GfxTarget target = _device.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.Depth, false);
            Assert.Equivalent(before, Draw(), strict: true);

            // a texture that goes while it is bound leaves its slot empty, also when another gets its name
            uint name = Id(other);
            _device.Bind(0, other, GfxSampler.PointClamp);
            Draw();
            other.Dispose();
            GfxTexture next = _device.CreateTexture(4, 4, GfxFormat.Rgba8);
            Assert.Equal(name, Id(next));
            Assert.Equal(0u, Draw().Textures[0]);
            _device.Bind(0, next, GfxSampler.PointClamp);
            Assert.Equal(name, Draw().Textures[0]);

            // bound, but not drawn with yet
            _device.Bind(0, _b, GfxSampler.PointClamp);
            Draw();
            _device.Bind(0, next, GfxSampler.PointClamp);
            next.Dispose();
            Assert.Equal(0u, Draw().Textures[0]);
            _device.Bind(0, _a, GfxSampler.PointClamp);

            // a target goes right after its pass, before the next one has made a call
            _device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, Black);
            Draw();
            Assert.True(_device.ReadPixels(target, target.Bounds, new byte[64]));
            _device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Keep, default);
            uint framebuffer = ((GlesTarget)target).Framebuffer;
            target.Dispose();
            target = _device.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.None, false);
            Assert.Equal(framebuffer, ((GlesTarget)target).Framebuffer);
            Assert.Equal(((GlesTarget)_target).Framebuffer, Draw().Framebuffer);
            Assert.True(_device.ReadPixels(target, new Rectangle(0, 0, 1, 1), new byte[4]));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABufferThatGetsTheNameOfADeletedOne_IsPointedToAgain(bool instances)
        {
            Ready(instances ? GfxProgram.HueInstanced : GfxProgram.Hue);
            GfxBufferKind kind = instances ? GfxBufferKind.SpriteInstances : GfxBufferKind.QuadVertices;
            GfxBuffer vertices = _device.CreateBuffer(kind, instances ? 44 : 192, true), indices = _device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            _device.Write(indices, 0, new byte[12], GfxWrite.Discard);

            for (int i = 0; i < 3; i++)
            {
                if (instances) _device.DrawInstanced(vertices, 0, 1); else _device.DrawIndexed(vertices, indices, 0, 6);
                uint name = ((GlesBuffer)vertices).Id;
                Assert.All(_gl.Draws[^1].Attributes[1..4], a => Assert.Equal(name, a.Buffer));
                vertices.Dispose();
                indices.Dispose();
                vertices = _device.CreateBuffer(kind, instances ? 44 : 192, true);
                indices = _device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
                _device.Write(indices, 0, new byte[12], GfxWrite.Discard);
                Assert.Equal(name, ((GlesBuffer)vertices).Id);
            }
        }

        [Fact]
        public void ATargetThatIsNotComplete_LeavesNothingBehind()
        {
            Ready(target: _target);
            Draw();
            int left = _gl.Left;
            _gl.FailTargets = true;
            Assert.Null(_device.CreateTarget(9, 9, GfxFormat.BackBuffer, GfxDepthBuffer.DepthStencil, true));
            Assert.Contains("not complete (0x8CD6)", _device.TargetError);
            Assert.Equal(left, _gl.Left);
            Assert.Equal(_target.Bounds, _device.TargetBounds);
            Assert.Equal(((GlesTarget)_target).Framebuffer, Draw().Framebuffer);
        }

        [Fact]
        public void Dispose_FreesEverything_Once()
        {
            Ready(GfxProgram.HueInstanced);
            DrawInstanced();
            _target.Dispose();
            foreach (IDisposable resource in new IDisposable[] { _a, _b, _quads, _instances, _indices }) resource.Dispose();
            Assert.Empty(_gl.Framebuffers);
            Assert.Empty(_gl.Renderbuffers);
            _device.Dispose();
            Assert.Equal(1, _gl.Left); // _hues: it goes with the context
            int calls = _gl.Count;
            _device.Dispose();
            _hues.Dispose(); // the context may be gone
            Assert.Equal(calls, _gl.Count);
        }

        [Theory]
        [InlineData("in_var_NORMAL0", "QuadVertex")]
        [InlineData("in_var_TEXCOORD5", "InstanceVertex")]
        [InlineData("inversesqrt", "HuePixel")]
        public void AShaderThatIsRefused_LeavesNothingBehind(string part, string name)
        {
            var gl = new FakeGl { RefusedShader = part };
            var error = Assert.Throws<InvalidOperationException>(() => New(gl));
            Assert.Contains(name, error.Message);
            Assert.Contains("no good", error.Message);
            Assert.Equal(0, gl.Left);
            Assert.Empty(gl.Errors);
        }

        [Fact]
        public void AProgramThatDoesNotLink_LeavesNothingBehind()
        {
            var gl = new FakeGl { RefusesPrograms = true };
            Assert.Equal("The OpenGL ES driver cannot link QuadVertex: no match", Assert.Throws<InvalidOperationException>(() => New(gl)).Message);
            Assert.Equal(0, gl.Left);
            Assert.Empty(gl.Errors);
        }

        [Theory]
        [InlineData("type_Uniforms")]
        [InlineData("Art")]
        [InlineData("Lights")]
        public void AUniformTheProgramLacks_IsNamed(string name)
        {
            var gl = new FakeGl { MissingUniform = name };
            Assert.Contains($"no uniform {name}", Assert.Throws<InvalidOperationException>(() => New(gl)).Message);
            Assert.Equal(0, gl.Left);
        }

        [Fact]
        public void AFunctionTheContextLacks_IsNamed() =>
            Assert.Contains("glTexStorage2D", Assert.Throws<NotSupportedException>(() => new FakeGl { Missing = "glTexStorage2D" }.Load()).Message);

        // ---- the frame ----

        [Fact]
        public void AFrame_AllocatesNothing()
        {
            _gl.Record = false;
            var data = new byte[192];
            var pixels = new byte[16 * 16 * 4];
            long now = 0;
            _device.Milliseconds = () => now;
            _device.LogError = _ => { };

            AllocationAssert.Zero(() =>
            {
                _device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);
                _device.SetScissor(GfxClip.Rect, new Rectangle(0, 0, 10, 10));
                _device.Bind(1, _hues, GfxSampler.PointClamp);
                _device.Bind(2, _hues, GfxSampler.PointClamp);

                for (int i = 0; i < 8; i++)
                {
                    _device.Update(_b, new Rectangle(0, 0, 4, 4), data);
                    _device.SetUniforms(new GfxUniforms { Brightlight = i });
                    _device.Bind(0, (i & 1) == 0 ? _a : _b, (GfxSampler)(i & 1));
                    _device.Write(_quads, i * 192, data, i == 0 ? GfxWrite.Discard : GfxWrite.Append);
                    _device.SetPipeline(GfxProgram.Hue, (GfxBlend)i, (GfxDepth)(i % 5), 1);
                    _device.DrawIndexed(_quads, _indices, 0, 6);
                    _device.Write(_instances, i * 44, data.AsSpan(0, 44), i == 0 ? GfxWrite.Discard : GfxWrite.Append);
                    _device.SetPipeline(GfxProgram.HueInstanced, (GfxBlend)i, (GfxDepth)(i % 5), 1);
                    _device.DrawInstanced(_instances, i, 1);
                }

                _device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Discard, Black);
                _device.DrawInstanced(_instances, 0, 2);
                _device.ReadPixels(null, new Rectangle(0, 0, 16, 16), pixels);
                _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
                _gl.PendingErrors.Enqueue(0x0502); // one that goes on, frame after frame
                _device.CheckErrors();
                now += 6000;
            }, operationsPerBatch: 20);
        }

        // ---- errors ----

        private List<string> Logged()
        {
            var log = new List<string>();
            _device.LogError = log.Add;

            return log;
        }

        [Fact]
        public void AnError_IsLoggedOnce_AtTheEndOfTheFrame()
        {
            List<string> log = Logged();
            long now = 0;
            _device.Milliseconds = () => now;

            void Frame()
            {
                now += 6000;
                _device.CheckErrors();
            }

            Frame();
            Assert.Empty(log);

            _gl.PendingErrors.Enqueue(0x0502);
            _gl.PendingErrors.Enqueue(0x0505);
            _gl.PendingErrors.Enqueue(0x0502);
            Frame();
            Assert.Equal(2, log.Count);
            Assert.Contains("0x0502 in this frame", log[0]);
            Assert.Contains("0x0505", log[1]);
            _gl.PendingErrors.Enqueue(0x0502);
            Frame();
            Assert.Equal(2, log.Count);

            // a lost context may never stop
            for (int i = 0; i < 100; i++) _gl.PendingErrors.Enqueue(0x0507);
            Frame();
            Assert.Equal(3, log.Count);
            Assert.True(_device.IsLost);
        }

        // a developer build asks in every frame; a release build only now and then, as the driver may make it wait
        [Fact]
        public void TheEndOfAFrame_AsksForErrors_OnceInAFewSeconds_InARelease()
        {
            long now = 1000;
            _device.Milliseconds = () => now;
            _device.CheckErrors();
            int calls = _gl.Count;

            for (int i = 0; i < 100; i++)
            {
                now += 16;
                _device.CheckErrors();
            }

#if CUO_DEVTOOLS
            Assert.Equal(calls + 100, _gl.Count);
#else
            Assert.Equal(calls, _gl.Count);
            now += 5000;
            _device.CheckErrors();
            Assert.Equal(calls + 1, _gl.Count);
#endif
        }

        [Fact]
        public void ATextureWithoutMemory_Throws_AsFnaDoes_AndLeavesNothing()
        {
            List<string> log = Logged();
            int left = _gl.Left;
            _gl.NoMemoryIn = "glTexStorage2D";

            var thrown = Assert.Throws<InvalidOperationException>(() => _device.CreateTexture(256, 128, GfxFormat.Rgba8));

            Assert.Contains("out of memory", thrown.Message);
            Assert.Contains("256x128", thrown.Message);
            Assert.Contains("0x0505 when a texture of 256x128 was made", Assert.Single(log));
            Assert.Equal(left, _gl.Left);

            _gl.NoMemoryIn = null;
            using GfxTexture next = _device.CreateTexture(8, 8, GfxFormat.Rgba8);
            _device.Update(next, next.Bounds, new byte[8 * 8 * 4]);
            Assert.Single(log);
        }

        [Theory]
        [InlineData("glTexStorage2D")]
        [InlineData("glRenderbufferStorage")]
        public void ATargetWithoutMemory_IsNull_AndLeavesNothing(string part)
        {
            List<string> log = Logged();
            int left = _gl.Left;
            _gl.NoMemoryIn = part;

            Assert.Null(_device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true));

            Assert.Contains("out of memory", _device.TargetError);
            Assert.Contains("0x0505 when a target of 64x32 was made", Assert.Single(log));
            Assert.Equal(left, _gl.Left);
        }

        [Fact]
        public void ABufferWithoutMemory_Throws_AndLeavesNothing()
        {
            List<string> log = Logged();
            int left = _gl.Left;
            _gl.NoMemoryIn = "glBufferData";

            var thrown = Assert.Throws<InvalidOperationException>(() => _device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true));

            Assert.Contains("out of memory", thrown.Message);
            Assert.Contains("0x0505 when a buffer of 192 bytes was made", Assert.Single(log));
            Assert.Equal(left, _gl.Left);
        }

        // a loss can look like a lack of memory; the client survives the one and ends at the other
        [Theory]
        [InlineData("glTexStorage2D")]
        [InlineData("glBufferData")]
        public void NoMemory_InAContextThatIsLost_IsTheLoss(string function)
        {
            var gl = new FakeGl();
            GlesGfxDevice device = new(GlApi.Load(gl.Find, gl.Find("glGetGraphicsResetStatusKHR")), GlesShaders.Load(), Width, Height);
            (gl.SilentLoss, gl.NoMemoryIn, gl.LostIn) = (true, function, function);

            using IDisposable made = function == "glBufferData" ? device.CreateBuffer(GfxBufferKind.Indices16, 12, true) : device.CreateTexture(8, 8, GfxFormat.Rgba8);

            Assert.NotNull(made);
            Assert.Contains("GUILTY", device.LostReason);
            Assert.Empty(gl.AfterLoss);
        }

        [Fact]
        public void AContextThatIsAlreadyLost_IsARefusal_AndIsLeftAlone()
        {
            var gl = new FakeGl();
            gl.PendingErrors.Enqueue(Gl.CONTEXT_LOST);

            Assert.Contains("lost", Assert.Throws<InvalidOperationException>(() => New(gl)).Message);
            Assert.Empty(gl.AfterLoss);
        }

        [Fact]
        public void AContextLostWhileTheDeviceIsMade_IsARefusal()
        {
            var gl = new FakeGl { LostIn = "glLinkProgram" };
            Assert.Contains("lost", Assert.Throws<InvalidOperationException>(() => new GlesGfxDevice(GlApi.Load(gl.Find, gl.Find("glGetGraphicsResetStatusKHR")), GlesShaders.Load(), Width, Height)).Message);
            Assert.Empty(gl.AfterLoss);
        }

        // what the host's own tests left behind is no refusal, whatever it is
        [Fact]
        public void AnErrorFromBeforeTheDevice_IsNotItsOwn()
        {
            var gl = new FakeGl();
            var log = new List<string>();
            gl.PendingErrors.Enqueue(Gl.OUT_OF_MEMORY);
            gl.PendingErrors.Enqueue(0x0502);
            GlesGfxDevice device = new(gl.Load(), GlesShaders.Load(), Width, Height, log.Add);

            Assert.Equal(2, log.Count);
            Assert.All(log, l => Assert.Contains("before the device was made", l));
            gl.PendingErrors.Enqueue(0x0502);
            device.CheckErrors();
            Assert.Equal(3, log.Count); // this one is ours
        }

        [Fact]
        public void AnErrorWhileTheDeviceIsMade_IsLogged()
        {
            var gl = new FakeGl { ErrorIn = "glGenSamplers" };
            var log = new List<string>();
            _ = new GlesGfxDevice(gl.Load(), GlesShaders.Load(), Width, Height, log.Add);
            Assert.Contains("0x0502 when the device was made", Assert.Single(log));
        }

        [Fact]
        public void DepthAndStencil_AreAttachedEachByItself()
        {
            using GfxTarget both = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            FakeGl.Framebuffer made = _gl.Framebuffers[((GlesTarget)both).Framebuffer];
            Assert.True(made.Depth != 0 && made.Stencil == made.Depth);
            using GfxTarget depth = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.Depth, true);
            made = _gl.Framebuffers[((GlesTarget)depth).Framebuffer];
            Assert.True(made.Depth != 0 && made.Stencil == 0);
        }

        // Windows can unload OpenGL with its last context
        [Fact]
        public void ADisposedDevice_CallsNothing()
        {
            var gl = new FakeGl();
            GlesGfxDevice device = new(GlApi.Load(gl.Find, gl.Find("glGetGraphicsResetStatusKHR")), GlesShaders.Load(), Width, Height);
            GfxTexture texture = device.CreateTexture(4, 4, GfxFormat.Rgba8);
            GfxTarget target = device.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.Depth, true);
            GfxBuffer buffer = device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            device.Dispose();
            int calls = gl.Count;

            texture.Dispose();
            target.Dispose();
            buffer.Dispose();
            Assert.Throws<ObjectDisposedException>(device.ForgetState);
            Assert.Throws<ObjectDisposedException>(() => device.PrepareLandClip());
            device.CheckErrors();
            device.CheckLost();
            device.ResizeBackBuffer(3, 3);
            Assert.Throws<ObjectDisposedException>(() => device.Supports(GfxFormat.Rgba8, true));
            device.Dispose();
            Assert.Equal(calls, gl.Count);
        }

        // the refusal that lets the client start with another backend
        [Fact]
        public void ADeviceWithoutMemory_IsRefused()
        {
            var gl = new FakeGl { NoMemoryIn = "glBufferData" };

            Assert.Contains("out of memory", Assert.Throws<InvalidOperationException>(() => New(gl)).Message);
            Assert.Equal(0, gl.Left);
        }

        [Fact]
        public void AnErrorFromBefore_DoesNotFailACreation()
        {
            List<string> log = Logged();
            _gl.PendingErrors.Enqueue(0x0505);

            using GfxTexture texture = _device.CreateTexture(8, 8, GfxFormat.Rgba8);

            Assert.Contains("0x0505 before a texture of 8x8 was made", Assert.Single(log));
        }

        // ---- a chunk layer with more sprites than 16-bit indices reach ----

        // FakeGl refuses the index 65535, with which WebGL2 always ends a strip
        [Theory]
        [InlineData(16383, 1)]
        [InlineData(16384, 2)]
        [InlineData(40000, 3)]
        public void ALayerWith16384Sprites_DrawsThemAll(int count, int draws)
        {
            var layer = new MeshLayer();
            layer.EnsureCapacity(count);
            layer.Count = count;

            for (int i = 0; i < count; i++)
            {
                layer.WriteQuadAt(i, _a, new Rectangle(0, 0, 8, 8), i * 10, 0, new Vector3(0, 0, 1), 0);
            }

            layer.UploadVertexBuffer(_device);
            Assert.Equal(count * 192L, layer.GpuBytes);
            var batcher = new UltimaBatcher2D(_device);
            batcher.SetHueTables(_hues, _hues);
            _device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);

            float[] Submit(Func<int, bool> visible)
            {
                layer.ResetVisibility();
                for (int i = 0; i < count; i++) if (visible(i)) layer.SetVisible(i, 255);
                layer.BuildVisibleIndices();
                _gl.Draws.Clear();
                batcher.Begin();
                typeof(RenderLists).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                    .Single(m => m.Name == "DrawMeshLayer" && !m.IsGenericMethod).Invoke(null, new object[] { batcher, layer });
                batcher.End();

                return _gl.Draws.SelectMany(d => d.X).Where((_, i) => i % 6 == 0).ToArray();
            }

            Assert.Equal(Enumerable.Range(0, count).Select(i => i * 10f), Submit(_ => true));
            Assert.Equal(draws, _gl.Draws.Count);
            Assert.Equal(Enumerable.Range(0, count).Where(i => i % 7 == 0).Select(i => i * 10f), Submit(i => i % 7 == 0));

            // the last sprite alone; the checkers find it too
            Assert.Equal(new[] { (count - 1) * 10f }, Submit(i => i == count - 1));
            int run = 0;
            Assert.Equal(count - 1, layer.VisibleSprite(0, ref run));

            // a change of one sprite reaches its buffer
            int storages = _gl.Buffers[((GlesBuffer)layer.VerticesOf(layer.VisibleRuns[0])).Id].Storages;
            layer.SetHue(count - 1, 5, 1);
            Submit(i => i == count - 1);
            var last = (GlesBuffer)layer.VerticesOf(layer.VisibleRuns[0]);
            Assert.Equal(storages + 1, _gl.Buffers[last.Id].Storages);
            Assert.Equal(5f, MemoryMarshal.Read<float>(_gl.Buffers[last.Id].Data.AsSpan(last.SizeInBytes - 12)));

            // fewer sprites later: the other buffers go
            int buffers = _gl.Buffers.Count;
            layer.Reset();
            layer.Count = 10;
            layer.UploadVertexBuffer(_device);
            Assert.Equal(buffers - (draws - 1), _gl.Buffers.Count);
            layer.Dispose();
            Assert.Equal(buffers - draws, _gl.Buffers.Count);

            // none at all: only the first buffer stays, for the next sprites
            layer.Count = count;
            layer.UploadVertexBuffer(_device);
            layer.Count = 0;
            layer.UploadVertexBuffer(_device);
            Assert.Equal(buffers - draws + 1, _gl.Buffers.Count);
            layer.Dispose();
        }
    }
}
