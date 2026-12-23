// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using System.Reflection;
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
            _device.Bind(1, _a, GfxSampler.PointClamp);
            Assert.Equal(new[] { "texture 1", "sampler 1" }, _fna.Take());
            _device.Bind(1, _a, GfxSampler.PointClamp);
            Assert.Empty(_fna.Take());

            _device.Bind(1, _a, GfxSampler.LinearClamp);
            Assert.Equal(new[] { "sampler 1" }, _fna.Take());
            _device.Bind(1, _b, GfxSampler.LinearClamp);
            Assert.Equal(new[] { "texture 1" }, _fna.Take());
            _device.Bind(1, null, GfxSampler.LinearClamp);
            Assert.Equal(new[] { "texture 1 null" }, _fna.Take());
            _device.Bind(1, null, GfxSampler.LinearClamp);
            Assert.Empty(_fna.Take());
        }

        // the draw sends slot 0, and only when needed
        [Fact]
        public void Slot_0_Is_Sent_By_The_Draw()
        {
            SetAll();
            Draw();
            _fna.Take();

            _device.Bind(0, _a, GfxSampler.PointClamp);
            Assert.Empty(_fna.Take());
            Draw();
            Assert.Equal(new[] { "draw 40 6 4" }, _fna.Take());

            _device.Bind(0, _a, GfxSampler.LinearClamp);
            Assert.Equal(new[] { "sampler 0" }, _fna.Take());
            _device.Bind(0, _b, GfxSampler.LinearClamp);
            Assert.Empty(_fna.Take());
            Draw();
            Assert.Equal(new[] { "texture 0", "draw 40 6 4" }, _fna.Take());
            Assert.Same(((IFnaTexture)_b).Native, _fna.Textures[0]);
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
            Assert.Equal(new[] { "texture 0", "technique Hue", "apply", "stream", "indices", "draw 40 6 4" }, _fna.Take());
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
            Assert.Equal(new[] { "texture 0", "technique HueInstanced", "apply", "streams 0@0 1@3", "indices", "draw instances 5" }, _fna.Take());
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
                "raster open", "blend", "depth", "uniforms All", "sampler 0", "texture 1", "sampler 1", "texture 2", "sampler 2"
            }, _fna.Take());
            Draw();
            Assert.Equal(new[] { "texture 0", "apply", "stream", "indices", "draw 40 6 4" }, _fna.Take());
        }

        [Fact]
        public void A_Device_Reset_Forgets()
        {
            SetAll();
            _fna.RaiseReset();
            Assert.Equal(1, _device.Resets);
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
            Draw();
            Assert.Equal(new[] { "texture 0", "draw 40 6 4" }, _fna.Take());

            Touch();
            _device.Bind(1, _hues, GfxSampler.PointClamp);
            Assert.Empty(_fna.Take());
        }

        // FNA has sent the null already, but the upload bound another texture to OpenGL's unit 0
        [Fact]
        public void A_Texture_Disposed_While_Bound_Leaves_Its_Slot_Empty()
        {
            SetAll();
            Dispose(_a);
            _device.Update(_b, new Rectangle(0, 0, 1, 1), new byte[4]);
            _fna.Take();
            Draw();
            Assert.Contains("texture 0 null", _fna.Take());
            Assert.Null(_fna.Textures[0]);
        }

        [Fact]
        public void A_Refused_Call_Makes_No_Fna_Call()
        {
            SetAll();
            _fna.Take();
            Assert.ThrowsAny<ArgumentException>(() => _device.DrawIndexed(_quads, _indices, 0, 0));
            Assert.ThrowsAny<ArgumentException>(() => _device.SetScissor(GfxClip.Rect, new Rectangle(-1, 0, 1, 1)));
            Assert.ThrowsAny<ArgumentException>(() => _device.SetPipeline(GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 256));
            Assert.Empty(_fna.Take());
            Draw();
        }

        // ---- the check of FNA's state (FnaStateCheck.cs) ----

#if CUO_DEVTOOLS
        [Theory]
        [InlineData("target")]
        [InlineData("viewport")]
        [InlineData("scissor rectangle")]
        [InlineData("blend")]
        [InlineData("depth-stencil")]
        [InlineData("rasterizer")]
        [InlineData("scissor test")]
        [InlineData("texture 1")]
        [InlineData("sampler 0")]
        [InlineData("sampler 2")]
        [InlineData("index buffer")]
        [InlineData("vertex buffer")]
        [InlineData("number of vertex buffers")]
        [InlineData("instance buffer")]
        public void State_Changed_From_Outside_Without_A_Forget_Throws_With_Its_Name(string what)
        {
            bool instanced = what == "instance buffer";
            VertexBuffer other = _fna.CreateVertexBuffer(FnaStates.QuadVertex, 4, false);
            SetAll(instanced ? GfxProgram.HueInstanced : GfxProgram.Hue);
            void DrawIt()
            {
                if (instanced) _device.DrawInstanced(_instances, 0, 1); else Draw();
            }
            if (what == "scissor rectangle") _device.SetScissor(GfxClip.Rect, new Rectangle(1, 2, 3, 4));
            DrawIt();

            switch (what)
            {
                case "target": _fna.SetTarget(_fna.CreateTarget(8, 8, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents)); break;
                case "viewport": _fna.ChangeOutside(new Rectangle(0, 0, 5, 5), _fna.Scissor); break;
                case "scissor rectangle": _fna.ChangeOutside(_device.Viewport, new Rectangle(1, 2, 3, 5)); break;
                case "blend": _fna.SetBlend(BlendState.Additive); break;
                case "depth-stencil": _fna.SetDepthStencil(DepthStencilState.None); break;
                case "rasterizer": _fna.SetRasterizer(FnaStates.NewRasterizer()); break;
                case "scissor test": _fna.Rasterizer.ScissorTestEnable = true; break; // the old batcher's EnableScissorTest
                case "texture 1": _fna.SetTexture(1, ((IFnaTexture)_b).Native); break;
                case "sampler 0": _fna.SetSampler(0, SamplerState.LinearWrap); break;
                case "sampler 2": _fna.SetSampler(2, SamplerState.LinearWrap); break;
                case "index buffer": _fna.SetIndices(FakeFnaDevice.Fake<IndexBuffer>()); break;
                case "vertex buffer": _fna.SetVertices(other); break;
                case "number of vertex buffers": _fna.SetVertices(new VertexBufferBinding[2]); break;
                case "instance buffer": _fna.SetVertices(new[] { _fna.Streams[0], new VertexBufferBinding(other, 0, 1) }); break;
            }

            var error = Assert.Throws<InvalidOperationException>(DrawIt);
            Assert.Contains($"FNA's {what}", error.Message);

            _device.ForgetState();
            SetAll(instanced ? GfxProgram.HueInstanced : GfxProgram.Hue);
            DrawIt();
        }
#endif

        [Fact]
        public void The_State_Check_Is_Only_In_Builds_With_Devtools()
        {
            const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            string[] names = typeof(FnaGfxDevice).GetMethods(All).Concat(typeof(IFnaDevice).GetMethods(All)).Concat(typeof(FnaDevice).GetMethods(All))
                .Select(m => m.Name).Where(n => n.Contains("Held"))
                .Concat(typeof(GfxDevice).GetMembers(All).Select(m => m.Name).Where(n => n.Contains("Held")))
                .Concat(typeof(FnaGfxDevice).GetFields(All).Select(m => m.Name).Where(n => n.Contains("noted") || n is "_sentSlots" or "_clipped"))
                .ToArray();
#if CUO_DEVTOOLS
            Assert.Contains("_sentSlots", names);
            Assert.Contains("_notedTarget", names);
            Assert.Contains("get_HeldProgram", names);
            Assert.Contains("get_HeldBlend", names);
#else
            Assert.Empty(names);
#endif
        }

        // ---- resources ----

        [Fact]
        public void The_Device_Makes_Its_Quad_Once()
        {
            var fna = new FakeFnaDevice();
            var device = new FnaGfxDevice(fna, true);
            Assert.Equal(new[] { "new vertices 4x8 static", "new indices 6 static", "write vertices 0+32 None", "write indices 0+12 None" }, fna.Take());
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
        }

        [Fact]
        public void Buffer_Sizes_And_Write_Modes()
        {
            _device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true);
            _device.CreateBuffer(GfxBufferKind.SpriteInstances, 88, true);
            GfxBuffer dynamic = _device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            Assert.Equal(new[] { "new vertices 4x48 dynamic", "new vertices 2x44 dynamic", "new indices 6 dynamic" }, _fna.Take());

            _device.Write(_quads, 48, new byte[96], GfxWrite.Append);
            _device.Write(_quads, 0, new byte[96], GfxWrite.Discard);
            _device.Write(dynamic, 0, new byte[12], GfxWrite.Discard);
            _device.Write(_indices, 0, new byte[120], GfxWrite.Discard);
            _device.Write(_quads, 0, default, GfxWrite.Discard);
            Assert.Equal(new[]
            {
                "write vertices 48+96 NoOverwrite", "write vertices 0+96 Discard", "write indices 0+12 Discard", "write indices 0+120 None"
            }, _fna.Take());
        }

        [Fact]
        public void Updates_And_Reads()
        {
            _device.Update(_a, new Rectangle(1, 2, 3, 4), new byte[48]);
            Assert.Equal(new[] { "write texture 1,2,3,4 48" }, _fna.Take());
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _fna.Take();
            Assert.True(_device.ReadPixels(target, new Rectangle(1, 1, 2, 2), new byte[16]));
            Assert.True(_device.ReadPixels(null, new Rectangle(0, 0, 2, 2), new byte[16]));
            Assert.Equal(new[] { "read 1,1,2,2 16", "read back 0,0,2,2 16" }, _fna.Take());
        }

        // The rectangle has its origin at the top left on every driver; FNA3D's OpenGL counts y of the back buffer from the bottom
        [Fact]
        public void A_Read_Of_The_Back_Buffer_Counts_From_The_Top_On_Every_Driver()
        {
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _fna.BackBufferBounds = new Rectangle(0, 0, 100, 60);
            _fna.ReadsBackBufferFromBottom = true;
            _fna.Take();

            _device.ReadPixels(null, new Rectangle(3, 5, 10, 20), new byte[800]);
            _device.ReadPixels(null, new Rectangle(0, 59, 1, 1), new byte[4]);
            _device.ReadPixels(null, new Rectangle(0, 0, 100, 60), new byte[24000]);
            _device.ReadPixels(target, new Rectangle(1, 1, 2, 2), new byte[16]); // FNA draws targets upside down there, so they are right
            Assert.Equal(new[] { "read back 3,35,10,20 800", "read back 0,0,1,1 4", "read back 0,0,100,60 24000", "read 1,1,2,2 16" }, _fna.Take());
        }

        // a 4K screenshot is 33 MB: not twice
        [Fact]
        public void The_Back_Buffer_Is_Read_Straight_Into_The_Callers_Memory()
        {
            _fna.Record = false;
            _fna.BackBufferPixels = new byte[256 * 256 * 4];
            new Random(1).NextBytes(_fna.BackBufferPixels);
            var pixels = new byte[256 * 256 * 4];
            _device.ReadPixels(null, new Rectangle(0, 0, 1, 1), pixels);
            long before = GC.GetAllocatedBytesForCurrentThread();

            _device.ReadPixels(null, new Rectangle(0, 0, 256, 256), pixels);

            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024);
            Assert.Equal(_fna.BackBufferPixels, pixels);
        }

        // the resolve happens when another target is bound
        [Fact]
        public void A_Multisampled_Target_Is_Read_When_It_Is_Not_Current()
        {
            _fna.BackBufferSampleCount = 4;
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.BackBuffer, GfxDepthBuffer.None, true);
            _device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, default);
            Assert.Throws<InvalidOperationException>(() => _device.ReadPixels(target, new Rectangle(0, 0, 1, 1), new byte[4]));
            _device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            Assert.True(_device.ReadPixels(target, new Rectangle(0, 0, 1, 1), new byte[4]));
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
