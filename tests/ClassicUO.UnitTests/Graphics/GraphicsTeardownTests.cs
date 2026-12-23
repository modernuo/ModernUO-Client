// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClassicUO.Game;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    // Who releases what at the end, and in which order (GameController.DisposeGraphics). Not here: FNA calling UnloadContent,
    // its release of what is left, and the GPU renderer; those need a device.
    public sealed class GraphicsTeardownTests
    {
        private readonly FakeFnaHostDevice _fna = new();
        private readonly GameController _game = GameController.CreateForTests(new UltimaOnline());
        private readonly RenderTargets _targets = new();

        private RecordingGfxDevice Device => _fna.Recording;

        // as far as the start got: 0 the constructor, 1 the device, 2 the batcher, 3 the content (the login screen)
        private void Start(int steps)
        {
            var host = new FnaHost(_fna, true, false);
            Set("<GraphicsHost>k__BackingField", host);
            Set("_renderTargets", _targets);
            if (steps < 1) return;
            _fna.GameCreatesDevice();
            Set("<Gfx>k__BackingField", host.CreateDevice(new byte[1]));
            if (steps < 2) return;
            Set("_uoSpriteBatch", new UltimaBatcher2D(host.Gfx));
            if (steps < 3) return;
            _targets.InitializeBackground(host.Gfx.CreateTexture(8, 8, GfxFormat.Rgba8));
            Frame(1024, 768);
        }

        private void Frame(int width, int height)
        {
            _targets.EnsureSizes(Device, RenderGeometry.Compute(width, height, width, height, 1f, new Rectangle(10, 10, 640, 480)));
        }

        private void Set(string field, object value) =>
            typeof(GameController).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_game, value);

        private IEnumerable<GfxTexture> Textures() => typeof(RenderTargets).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(f => typeof(GfxTexture).IsAssignableFrom(f.FieldType)).Select(f => (GfxTexture)f.GetValue(_targets)).Where(t => t != null);

        private static IEnumerable<GfxBuffer> Buffers(UltimaBatcher2D batcher) => typeof(UltimaBatcher2D)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Select(f => f.GetValue(batcher)).OfType<GfxBuffer>();

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void What_The_Start_Has_Made_Is_Released_Once(int steps)
        {
            Start(steps);
            GfxTexture[] textures = Textures().ToArray();
            GfxBuffer[] buffers = _game.Batcher == null ? Array.Empty<GfxBuffer>() : Buffers(_game.Batcher).ToArray();
            Assert.Equal(steps == 3, textures.Length >= 5); // UI, its cache, world, lights, background
            Assert.Equal(steps >= 2, buffers.Length >= 2);

            _game.DisposeGraphics();
            _game.DisposeGraphics();

            Assert.All(textures, t => Assert.True(t.IsDisposed));
            Assert.All(buffers, b => Assert.True(b.IsDisposed));
            Assert.Equal(steps >= 1 ? 1 : 0, Device.Disposals);
            Assert.Null(_game.Gfx);
            Assert.Null(_game.Batcher);
            Assert.Null(_game.GraphicsHost.Gfx);
        }

        // in the world: targets that keep their contents, and a candidate pair for the next world frame
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_Exit_From_The_World_Releases_Its_Targets_Too(bool bound)
        {
            Start(3);
            _targets.PreserveWorldContents = true;
            Frame(1024, 768);
            GfxTarget world = Device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            GfxTarget light = Device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, false);

            if (bound)
            {
                Field("_savedWorld", _targets.WorldRenderTarget);
                Field("_savedLight", _targets.LightRenderTarget);
                Field("_worldRenderTarget", world);
                Field("_lightRenderTarget", light);
                Field("_candidateBound", true);
            }
            else
            {
                Field("_candidateWorld", world);
                Field("_candidateLight", light);
            }

            GfxTexture[] textures = Textures().ToArray();

            _game.DisposeGraphics();
            _game.DisposeGraphics();

            Assert.True(textures.Length >= 7);
            Assert.All(textures, t => Assert.True(t.IsDisposed));
            Assert.Empty(Textures());

            void Field(string name, object value) => typeof(RenderTargets).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_targets, value);
        }

        [Fact]
        public void The_Device_Goes_Last()
        {
            Start(3);
            GfxTexture[] textures = Textures().ToArray();
            GfxBuffer[] buffers = Buffers(_game.Batcher).ToArray();
            bool all = false;
            Device.OnDispose = () => all = textures.All(t => t.IsDisposed) && buffers.All(b => b.IsDisposed);

            _game.DisposeGraphics();

            Assert.True(all);
        }

        [Fact]
        public void The_Unload_After_A_Failed_Start_Does_Not_Throw() => new UltimaOnline().Unload();
    }
}
