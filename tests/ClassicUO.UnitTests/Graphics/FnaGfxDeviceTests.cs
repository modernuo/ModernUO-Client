// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaGfxDeviceTests
    {
        private readonly FakeFnaDevice _fna = new();
        private readonly FnaGfxDevice _device;
        private readonly GfxTexture _a, _b, _hues;
        private readonly GfxBuffer _quads, _instances, _indices;

        public FnaGfxDeviceTests()
        {
            _device = new FnaGfxDevice(_fna, true);
            _a = _device.CreateTexture(16, 16, GfxFormat.Rgba8);
            _b = _device.CreateTexture(16, 16, GfxFormat.Rgba8);
            _hues = _device.CreateTexture(16, 16, GfxFormat.Rgba8);
            _quads = _device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 40, true);
            _instances = _device.CreateBuffer(GfxBufferKind.SpriteInstances, 44 * 10, true);
            _indices = _device.CreateBuffer(GfxBufferKind.Indices16, 120, false);
            _fna.Take();
        }

        // everything a draw needs
        private void SetAll(GfxProgram program = GfxProgram.Hue)
        {
            _device.SetScissor(GfxClip.None, default);
            _device.SetPipeline(program, GfxBlend.AlphaBlend, GfxDepth.ReadWrite, 0);
            _device.SetUniforms(new GfxUniforms { Brightlight = 1 });
            _device.Bind(0, _a, GfxSampler.PointClamp);
            _device.Bind(1, _hues, GfxSampler.PointClamp);
            _device.Bind(2, _hues, GfxSampler.PointClamp);
        }

        private void Draw() => _device.DrawIndexed(_quads, _indices, 6, 12);

        // ---- the cache ----

        [Fact]
        public void The_Same_Pipeline_Again_Costs_No_Fna_Call()
        {
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Multiply, GfxDepth.StencilWrite, 9);
            Assert.Equal(new[] { "blend", "depth" }, _fna.Take());
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Multiply, GfxDepth.StencilWrite, 9);
            Assert.Empty(_fna.Take());

            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Multiply, GfxDepth.StencilWrite, 10);
            Assert.Equal(new[] { "depth" }, _fna.Take());
            Assert.Equal(10, _fna.DepthStencil.ReferenceStencil);
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Screen, GfxDepth.StencilWrite, 10);
            Assert.Equal(new[] { "blend" }, _fna.Take());
        }

        [Fact]
        public void The_Reference_Does_Not_Matter_Without_Stencil()
        {
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Multiply, GfxDepth.Read, 9);
            _fna.Take();
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Multiply, GfxDepth.Read, 10);
            Assert.Empty(_fna.Take());
        }

        [Fact]
        public void The_Same_Bind_Again_Costs_No_Fna_Call()
        {
            _device.Bind(0, _a, GfxSampler.PointClamp);
            Assert.Equal(new[] { "texture 0", "sampler 0" }, _fna.Take());
            _device.Bind(0, _a, GfxSampler.PointClamp);
            Assert.Empty(_fna.Take());

            _device.Bind(0, _a, GfxSampler.LinearClamp);
            Assert.Equal(new[] { "sampler 0" }, _fna.Take());
            _device.Bind(0, _b, GfxSampler.LinearClamp);
            Assert.Equal(new[] { "texture 0" }, _fna.Take());
            _device.Bind(0, null, GfxSampler.LinearClamp);
            Assert.Equal(new[] { "texture 0 null" }, _fna.Take());
            _device.Bind(0, null, GfxSampler.LinearClamp);
            Assert.Empty(_fna.Take());
        }

        [Fact]
        public void The_Same_Uniforms_Again_Cost_No_Fna_Call()
        {
            var u = new GfxUniforms { MatrixTransform = Matrix.Identity, Brightlight = float.NaN };
            _device.SetUniforms(u);
            Assert.Equal(new[] { "uniforms All" }, _fna.Take());
            _device.SetUniforms(u);
            Assert.Empty(_fna.Take());

            foreach ((FnaUniforms field, GfxUniforms changed) in new[]
            {
                (FnaUniforms.MatrixTransform, u with { MatrixTransform = Matrix.CreateScale(2) }),
                (FnaUniforms.WorldMatrix, u with { WorldMatrix = Matrix.CreateScale(2) }),
                (FnaUniforms.ViewportSize, u with { ViewportSize = new Vector2(1, 2) }),
                (FnaUniforms.Brightlight, u with { Brightlight = 2 }),
                (FnaUniforms.CircleOfTransparencyRadius, u with { CircleOfTransparencyRadius = 2 }),
                (FnaUniforms.GeoCam, u with { GeoCam = 2 }),
                (FnaUniforms.LandCameraQ, u with { LandCameraQ = 2 })
            })
            {
                _device.SetUniforms(changed);
                Assert.Equal(new[] { "uniforms " + field }, _fna.Take());
                _device.SetUniforms(u);
                Assert.Equal(new[] { "uniforms " + field }, _fna.Take());
            }
        }

        [Fact]
        public void The_Pass_Is_Applied_By_The_Draw_And_Only_When_Something_Changed()
        {
            SetAll();
            _fna.Take();
            Draw();
            Assert.Equal(new[] { "technique Hue", "apply", "stream", "indices", "draw 40 6 4" }, _fna.Take());
            Draw();
            Assert.Equal(new[] { "draw 40 6 4" }, _fna.Take());

            _device.SetUniforms(new GfxUniforms { Brightlight = 2 });
            _fna.Take();
            Draw();
            Assert.Equal(new[] { "apply", "draw 40 6 4" }, _fna.Take());

            // to another program and back without a draw: nothing to do
            _device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.AlphaBlend, GfxDepth.ReadWrite, 0);
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.ReadWrite, 0);
            Draw();
            Assert.Equal(new[] { "draw 40 6 4" }, _fna.Take());
        }

        [Fact]
        public void Instances_Bind_The_Corners_And_The_Range()
        {
            SetAll(GfxProgram.HueInstanced);
            _fna.Take();
            _device.DrawInstanced(_instances, 3, 5);
            Assert.Equal(new[] { "technique HueInstanced", "apply", "streams 0@0 1@3", "indices", "draw instances 5" }, _fna.Take());
            _device.DrawInstanced(_instances, 3, 2);
            Assert.Equal(new[] { "draw instances 2" }, _fna.Take());
            _device.DrawInstanced(_instances, 4, 2);
            Assert.Equal(new[] { "streams 0@0 1@4", "draw instances 2" }, _fna.Take());

            _device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.ReadWrite, 0);
            Draw();
            Assert.Equal(new[] { "technique Hue", "apply", "stream", "indices", "draw 40 6 4" }, _fna.Take());
        }

        // ---- the device changed behind the cache ----

        [Fact]
        public void After_Forget_Everything_Is_Sent_Again()
        {
            SetAll();
            Draw();
            _fna.Take();
            _device.ForgetState();
            Assert.Empty(_fna.Take());

            SetAll();
            Assert.Equal(new[]
            {
                "raster open", "blend", "depth", "uniforms All", "texture 0", "sampler 0", "texture 1", "sampler 1", "texture 2", "sampler 2"
            }, _fna.Take());
            Draw();
            Assert.Equal(new[] { "apply", "stream", "indices", "draw 40 6 4" }, _fna.Take());
        }

        [Fact]
        public void A_Device_Reset_Forgets()
        {
            SetAll();
            _fna.RaiseReset();
            Assert.Throws<InvalidOperationException>(Draw);
            SetAll();
            Draw();
        }

        // FNA3D's OpenGL driver binds a texture to unit 0 to create, write or read it, and FNA does not know
        [Theory]
        [InlineData("update")]
        [InlineData("create texture")]
        [InlineData("create target")]
        [InlineData("read")]
        public void Slot_0_Is_Bound_Again_After_A_Texture_Was_Touched(string what)
        {
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            SetAll();
            Draw();

            void Touch()
            {
                switch (what)
                {
                    case "update": _device.Update(_b, new Rectangle(0, 0, 1, 1), new byte[4]); break;
                    case "create texture": _device.CreateTexture(1, 1, GfxFormat.Rgba8); break;
                    case "create target": _device.CreateTarget(1, 1, GfxFormat.Rgba8, GfxDepthBuffer.None, true); break;
                    default: _device.ReadPixels(target, new Rectangle(0, 0, 1, 1), new byte[4]); break;
                }

                _fna.Take();
            }

            Touch();
            _device.Bind(0, _a, GfxSampler.PointClamp);
            Assert.Equal(new[] { "texture 0" }, _fna.Take());
            Draw();
            Assert.Equal(new[] { "draw 40 6 4" }, _fna.Take());

            Touch();
            Draw();
            Assert.Equal(new[] { "texture 0", "draw 40 6 4" }, _fna.Take());

            Touch();
            _device.Bind(1, _hues, GfxSampler.PointClamp);
            Assert.Empty(_fna.Take());
        }

        [Fact]
        public void A_Texture_Disposed_While_Bound_Is_Not_Sent_Again()
        {
            SetAll();
            Dispose(_a);
            _device.Update(_b, new Rectangle(0, 0, 1, 1), new byte[4]);
            _fna.Take();
            Draw(); // FNA unbound it (TextureCollection.RemoveDisposedTexture)
            Assert.DoesNotContain("texture 0", _fna.Take());
            Assert.Throws<ObjectDisposedException>(() => _device.Bind(0, _a, GfxSampler.PointClamp));
        }

        [Fact]
        public void Disposed_Resources_Throw_Before_Any_Call()
        {
            SetAll();
            Dispose(_b);
            FakeFnaDevice.MarkDisposed(((FnaBuffer)_quads).Vertices);
            FakeFnaDevice.MarkDisposed(((FnaBuffer)_instances).Vertices);
            _fna.Take();
            Assert.Throws<ObjectDisposedException>(() => _device.Bind(0, _b, GfxSampler.PointClamp));
            Assert.Throws<ObjectDisposedException>(() => _device.Update(_b, new Rectangle(0, 0, 1, 1), new byte[4]));
            Assert.Throws<ObjectDisposedException>(() => _device.Write(_quads, 0, new byte[4], GfxWrite.Append));
            Assert.Throws<ObjectDisposedException>(Draw);
            Assert.Empty(_fna.Take());
        }

        // ---- the contract of a draw, the same for both devices ----

        [Theory]
        [InlineData("clip")]
        [InlineData("pipeline")]
        [InlineData("uniforms")]
        [InlineData("0")]
        [InlineData("1")]
        [InlineData("2")]
        [InlineData("3")]
        public void A_Draw_Without_All_Of_Its_State_Throws(string missing)
        {
            foreach (GfxDevice device in new GfxDevice[] { _device, new RecordingGfxDevice() })
            {
                GfxTexture texture = device.CreateTexture(1, 1, GfxFormat.Rgba8);
                GfxBuffer vertices = device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true);
                GfxBuffer indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, true);

                void Set(string skip)
                {
                    device.ForgetState();
                    if (skip != "clip") device.SetScissor(GfxClip.None, default);
                    if (skip != "pipeline") device.SetPipeline(GfxProgram.LandClip, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
                    if (skip != "uniforms") device.SetUniforms(default);

                    for (int slot = 0; slot < 4; slot++)
                    {
                        if (skip != slot.ToString()) device.Bind(slot, texture, GfxSampler.PointClamp);
                    }
                }

                Set(null);
                device.DrawIndexed(vertices, indices, 0, 6);
                Set(missing);
                Assert.Throws<InvalidOperationException>(() => device.DrawIndexed(vertices, indices, 0, 6));
            }
        }

        [Fact]
        public void Program_And_Buffers_Must_Fit_The_Draw()
        {
            SetAll();
            Assert.Throws<InvalidOperationException>(() => _device.DrawInstanced(_instances, 0, 1));
            Assert.Throws<ArgumentException>(() => _device.DrawIndexed(_instances, _indices, 0, 6));
            Assert.Throws<ArgumentException>(() => _device.DrawIndexed(_quads, _quads, 0, 6));
            SetAll(GfxProgram.HueInstanced);
            Assert.Throws<InvalidOperationException>(Draw);
            Assert.Throws<ArgumentException>(() => _device.DrawInstanced(_quads, 0, 1));
        }

        // ---- resources ----

        [Fact]
        public void The_Device_Makes_Its_Quad_Once()
        {
            var fna = new FakeFnaDevice();
            var device = new FnaGfxDevice(fna, true);
            Assert.Equal(new[] { "new vertices 4x8 static", "write vertices 0+32 None", "new indices 6 static", "write indices 0+12 None" }, fna.Take());
            Assert.True(device.SupportsInstancing);

            device = new FnaGfxDevice(fna, false);
            Assert.Empty(fna.Take());
            Assert.False(device.SupportsInstancing);
        }

        [Theory]
        [InlineData(GfxFormat.Rgba8, SurfaceFormat.Color)]
        [InlineData(GfxFormat.Bgr565, SurfaceFormat.Bgr565)]
        [InlineData(GfxFormat.Bgra5551, SurfaceFormat.Bgra5551)]
        [InlineData(GfxFormat.R32F, SurfaceFormat.Single)]
        public void Texture_Formats(GfxFormat format, SurfaceFormat expected)
        {
            GfxTexture texture = _device.CreateTexture(3, 5, format);
            Assert.Equal(new[] { $"new texture 3x5 {expected}" }, _fna.Take());
            Assert.Equal((3, 5, format, false), (texture.Width, texture.Height, texture.Format, texture.IsDisposed));
        }

        [Fact]
        public void Targets_Are_Made_As_The_Client_Makes_Them()
        {
            _fna.BackBufferSampleCount = 4;
            GfxTarget world = _device.CreateTarget(8, 9, GfxFormat.BackBuffer, GfxDepthBuffer.DepthStencil, false);
            GfxTarget bake = _device.CreateTarget(8, 9, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxTarget land = _device.CreateTarget(8, 9, GfxFormat.R32F, GfxDepthBuffer.Depth, true);
            GfxTarget gpuLand = _device.CreateTarget(8, 9, GfxFormat.R32F, GfxDepthBuffer.None, true);
            Assert.Equal(new[]
            {
                "new target 8x9 Color Depth24Stencil8 4 DiscardContents", "new target 8x9 Color Depth24Stencil8 0 PreserveContents",
                "new target 8x9 Single Depth24 0 PreserveContents", "new target 8x9 Single None 0 PreserveContents"
            }, _fna.Take());
            Assert.Equal((GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, false, 4), (world.Format, world.DepthBuffer, world.Preserves, world.SampleCount));
            Assert.Equal((GfxFormat.Rgba8, true, 0), (bake.Format, bake.Preserves, bake.SampleCount));
            Assert.Equal((GfxFormat.R32F, GfxDepthBuffer.Depth), (land.Format, land.DepthBuffer));
            Assert.Equal(GfxDepthBuffer.None, gpuLand.DepthBuffer);
            Assert.Throws<ArgumentException>(() => _device.CreateTexture(1, 1, GfxFormat.BackBuffer));
        }

        [Fact]
        public void Buffer_Sizes_And_Write_Modes()
        {
            _device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true);
            _device.CreateBuffer(GfxBufferKind.SpriteInstances, 88, true);
            GfxBuffer dynamic = _device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            Assert.Equal(new[] { "new vertices 4x48 dynamic", "new vertices 2x44 dynamic", "new indices 6 dynamic" }, _fna.Take());
            Assert.Throws<ArgumentException>(() => _device.CreateBuffer(GfxBufferKind.QuadVertices, 50, true));

            _device.Write(_quads, 48, new byte[96], GfxWrite.Append);
            _device.Write(_quads, 0, new byte[96], GfxWrite.Discard);
            _device.Write(dynamic, 0, new byte[12], GfxWrite.Discard);
            _device.Write(_indices, 0, new byte[120], GfxWrite.Discard);
            _device.Write(_quads, 0, default, GfxWrite.Discard);
            Assert.Equal(new[]
            {
                "write vertices 48+96 NoOverwrite", "write vertices 0+96 Discard", "write indices 0+12 Discard", "write indices 0+120 None"
            }, _fna.Take());
            Assert.Throws<ArgumentOutOfRangeException>(() => _device.Write(dynamic, 4, new byte[12], GfxWrite.Discard));
            Assert.Throws<ArgumentOutOfRangeException>(() => _device.Write(dynamic, -4, new byte[4], GfxWrite.Discard));
        }

        [Fact]
        public void Updates_And_Reads_Check_Their_Sizes()
        {
            _device.Update(_a, new Rectangle(1, 2, 3, 4), new byte[48]);
            Assert.Equal(new[] { "write texture 1,2,3,4 48" }, _fna.Take());
            Assert.Throws<ArgumentException>(() => _device.Update(_a, new Rectangle(1, 2, 3, 4), new byte[47]));
            Assert.Throws<ArgumentOutOfRangeException>(() => _device.Update(_a, new Rectangle(14, 0, 3, 1), new byte[12]));

            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _fna.Take();
            Assert.True(_device.ReadPixels(target, new Rectangle(1, 1, 2, 2), new byte[16]));
            Assert.True(_device.ReadPixels(null, new Rectangle(0, 0, 2, 2), new byte[16]));
            Assert.Equal(new[] { "read 1,1,2,2 16", "read back 0,0,2,2 16" }, _fna.Take());
            Assert.Throws<ArgumentException>(() => _device.ReadPixels(target, new Rectangle(1, 1, 2, 2), new byte[15]));
            Dispose(target);
            Assert.False(_device.ReadPixels(target, new Rectangle(1, 1, 2, 2), new byte[16]));
        }

        [Fact]
        public void A_Frame_Allocates_Nothing()
        {
            var recording = new RecordingGfxDevice { Record = false };
            _fna.Record = false;
            byte[] data = new byte[192];
            GfxTexture ra = recording.CreateTexture(16, 16, GfxFormat.Rgba8), rb = recording.CreateTexture(16, 16, GfxFormat.Rgba8);
            GfxBuffer rq = recording.CreateBuffer(GfxBufferKind.QuadVertices, 1920, true), ri = recording.CreateBuffer(GfxBufferKind.SpriteInstances, 440, true);
            GfxBuffer rx = recording.CreateBuffer(GfxBufferKind.Indices16, 120, true);
            AllocationAssert.Zero(() => Frame(_device, _a, _b, _hues, _quads, _instances, _indices, data), operationsPerBatch: 20);
            AllocationAssert.Zero(() => Frame(recording, ra, rb, rb, rq, ri, rx, data), operationsPerBatch: 20);
        }

        private static void Frame(GfxDevice d, GfxTexture a, GfxTexture b, GfxTexture hues, GfxBuffer quads, GfxBuffer instances, GfxBuffer indices, byte[] data)
        {
            d.ForgetState();
            d.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero));
            d.SetScissor(GfxClip.Rect, new Rectangle(0, 0, 10, 10));
            d.Bind(1, hues, GfxSampler.PointClamp);
            d.Bind(2, hues, GfxSampler.PointClamp);

            for (int i = 0; i < 8; i++)
            {
                d.SetUniforms(new GfxUniforms { Brightlight = i });
                d.Bind(0, (i & 1) == 0 ? a : b, GfxSampler.PointClamp);
                d.Update(b, new Rectangle(0, 0, 4, 4), data.AsSpan(0, 64));
                d.Write(quads, 0, data, GfxWrite.Discard);
                d.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.StencilWrite, 1 + i);
                d.DrawIndexed(quads, indices, 0, 6);
                d.SetPipeline(GfxProgram.HueInstanced, GfxBlend.Additive, GfxDepth.StencilNotEqual, 1 + i);
                d.DrawInstanced(instances, i, 1);
                d.Clear(GfxClearParts.Stencil, default);
            }
        }

        private static void Dispose(GfxTexture texture) => FakeFnaDevice.MarkDisposed(((IFnaTexture)texture).Native);
    }
}
