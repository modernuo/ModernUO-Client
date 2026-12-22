// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    // What each load value makes FNA do, in order. FakeFnaDevice writes what FNA does by itself in brackets.
    public sealed class GfxPassTests
    {
        private static readonly GfxClear Values = new(new Vector4(1, 2, 3, 4), 0.5f, 7);

        private readonly FakeFnaDevice _fna = new();
        private readonly FnaGfxDevice _device;

        public GfxPassTests()
        {
            _device = new FnaGfxDevice(_fna, true);
            _fna.Take();
        }

        private GfxTarget Target(bool preserve, GfxDepthBuffer depth = GfxDepthBuffer.DepthStencil, int size = 64)
        {
            GfxTarget target = _device.CreateTarget(size, size, GfxFormat.Rgba8, depth, preserve);
            _fna.Take();

            return target;
        }

        private string[] Pass(GfxTarget target, GfxLoad colour, GfxLoad depthStencil)
        {
            _device.BeginPass(target, colour, depthStencil, Values);

            return _fna.Take();
        }

        [Theory]
        [InlineData(GfxLoad.Keep, GfxLoad.Keep, null)]
        [InlineData(GfxLoad.Discard, GfxLoad.Discard, null)]
        [InlineData(GfxLoad.Keep, GfxLoad.Discard, null)]
        [InlineData(GfxLoad.Clear, GfxLoad.Clear, "clear Target, DepthBuffer, Stencil 1,2,3,4 0.5 7")]
        [InlineData(GfxLoad.Clear, GfxLoad.Keep, "clear Target 1,2,3,4 0.5 7")]
        [InlineData(GfxLoad.Keep, GfxLoad.Clear, "clear DepthBuffer, Stencil 1,2,3,4 0.5 7")]
        [InlineData(GfxLoad.Discard, GfxLoad.Clear, "clear DepthBuffer, Stencil 1,2,3,4 0.5 7")]
        public void Preserving_Target(GfxLoad colour, GfxLoad depthStencil, string clear)
        {
            string[] expected = { "raster open", "target 64x64", "[viewport, scissor]", clear };
            Assert.Equal(expected.Where(c => c != null), Pass(Target(true), colour, depthStencil));
        }

        [Theory]
        [InlineData(GfxLoad.Discard, GfxLoad.Discard, null)]
        [InlineData(GfxLoad.Clear, GfxLoad.Clear, "clear Target, DepthBuffer, Stencil 1,2,3,4 0.5 7")]
        [InlineData(GfxLoad.Clear, GfxLoad.Discard, "clear Target 1,2,3,4 0.5 7")]
        public void Losing_Target_Gets_Fnas_Own_Clear_First(GfxLoad colour, GfxLoad depthStencil, string clear)
        {
            string[] expected = { "raster open", "target 64x64", "[viewport, scissor]", "[clear all]", clear };
            Assert.Equal(expected.Where(c => c != null), Pass(Target(false), colour, depthStencil));
        }

        [Theory]
        [InlineData(GfxLoad.Keep, GfxLoad.Keep)]
        [InlineData(GfxLoad.Keep, GfxLoad.Clear)]
        [InlineData(GfxLoad.Clear, GfxLoad.Keep)]
        public void Keep_Of_Lost_Contents_Throws_Before_Any_Call(GfxLoad colour, GfxLoad depthStencil)
        {
            GfxTarget target = Target(false);
            Assert.Throws<InvalidOperationException>(() => Pass(target, colour, depthStencil));
            Assert.Empty(_fna.Take());

            var recording = new RecordingGfxDevice();
            GfxTarget recorded = recording.CreateTarget(64, 64, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, false);
            Assert.Throws<InvalidOperationException>(() => recording.BeginPass(recorded, colour, depthStencil, Values));
        }

        [Fact]
        public void Keep_Of_A_Depth_Buffer_That_Is_Not_There_Is_Nothing_To_Lose()
        {
            Pass(Target(false, GfxDepthBuffer.None), GfxLoad.Clear, GfxLoad.Keep);

            var recording = new RecordingGfxDevice();
            recording.BeginPass(recording.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, false), GfxLoad.Clear, GfxLoad.Keep, Values);
        }

        // FNA returns early for the bound target: no reset and no clear of its own
        [Fact]
        public void The_Current_Target_Again_Keeps_Its_Contents_And_Still_Resets_Viewport_And_Clip()
        {
            GfxTarget target = Target(false);
            Pass(target, GfxLoad.Discard, GfxLoad.Discard);
            _device.SetViewport(new Rectangle(1, 2, 3, 4));
            _device.SetScissor(GfxClip.Rect, new Rectangle(1, 1, 2, 2));
            _fna.Take();

            Assert.Equal(new[] { "raster open", "target 64x64", "viewport 0,0,64,64", "scissor 0,0,64,64" }, Pass(target, GfxLoad.Keep, GfxLoad.Keep));
        }

        [Fact]
        public void Back_Buffer_Follows_Its_Own_Usage()
        {
            GfxTarget target = Target(true);
            Pass(target, GfxLoad.Clear, GfxLoad.Clear);
            Assert.Throws<InvalidOperationException>(() => Pass(null, GfxLoad.Keep, GfxLoad.Keep));
            Assert.Equal(new[] { "raster open", "target back", "[viewport, scissor]", "[clear all]" }, Pass(null, GfxLoad.Discard, GfxLoad.Discard));

            Pass(target, GfxLoad.Clear, GfxLoad.Clear);
            _fna.BackBufferPreserves = true;
            Assert.Equal(new[] { "raster open", "target back", "[viewport, scissor]" }, Pass(null, GfxLoad.Keep, GfxLoad.Keep));
        }

        // the viewport, the clip and the write masks are left as they are: FNA3D's clear does not look at them
        [Fact]
        public void Clear_Under_A_Clip_Is_Only_The_Clear()
        {
            Pass(Target(true), GfxLoad.Keep, GfxLoad.Keep);
            _device.SetScissor(GfxClip.Rect, new Rectangle(5, 6, 7, 8));
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.NoColour, GfxDepth.StencilNotEqual, 3);
            _fna.Take();

            _device.Clear(GfxClearParts.Stencil, new GfxClear(Vector4.Zero, 0f));
            _device.Clear(GfxClearParts.Colour | GfxClearParts.Depth, Values);
            Assert.Equal(new[] { "clear Stencil 0,0,0,0 0 0", "clear Target, DepthBuffer 1,2,3,4 0.5 7" }, _fna.Take());
            Assert.True(_fna.Rasterizer.ScissorTestEnable);
            Assert.Equal(new Rectangle(5, 6, 7, 8), _fna.Scissor);
        }

        [Fact]
        public void Clip_Sets_The_Rectangle_Before_It_Turns_It_On()
        {
            _device.SetScissor(GfxClip.Rect, new Rectangle(5, 6, 7, 8));
            _device.SetScissor(GfxClip.None, default);
            Assert.Equal(new[] { "scissor 5,6,7,8", "raster clip", "raster open" }, _fna.Take());
        }

        [Fact]
        public void Bounds_And_Viewport_Are_The_Devices()
        {
            Assert.Equal(new Rectangle(0, 0, 800, 600), _device.TargetBounds);
            Pass(Target(true), GfxLoad.Keep, GfxLoad.Keep);
            Assert.Equal(new Rectangle(0, 0, 64, 64), _device.TargetBounds);
            _device.SetViewport(new Rectangle(1, 2, 3, 4));
            Assert.Equal(new Rectangle(1, 2, 3, 4), _device.Viewport);
        }
    }
}
