// SPDX-License-Identifier: BSD-2-Clause

using System.Linq;
using System.Reflection;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    // How the batcher's state reaches the device (Batcher2D.Device.cs): clips, forgotten state, tables, disposed textures.
    // LegacyFlushTests holds the draws themselves.
    public sealed class BatcherStateTests
    {
        private static readonly Vector3 Hue = new(0, 0, 1);
        private readonly RecordingGfxDevice _device = new() { Record = false };
        private readonly UltimaBatcher2D _batcher;
        private readonly GfxTexture _a;

        public BatcherStateTests()
        {
            _batcher = new UltimaBatcher2D(_device);
            _a = _device.Name(_device.CreateTexture(64, 64, GfxFormat.Rgba8), "a");
            _device.Name(typeof(UltimaBatcher2D).GetField("_vertexBuffer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_batcher), "vb");
            _device.Name(typeof(UltimaBatcher2D).GetField("_indexBuffer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_batcher), "idx");
            _device.RecordSeen = true;
        }

        private void Sprite(GfxTexture texture = null) => _batcher.Draw(texture ?? _a, new Vector2(1, 2), Hue, 0f);

        private string[] Draws() => _device.TakeSeen().Where(c => c.StartsWith("draw")).ToArray();

        private static string Quad(int n, string clip = "", string texture = "a,PointClamp") => $"draw:vb+idx@{n * 6}+6 Hue AlphaBlend Off {texture}{clip}";

#if CUO_DEVTOOLS
        // the clip outlives a change of target, so a missing ClipEnd would clip every later frame
        [Fact]
        public void A_Batch_Does_Not_Begin_Under_An_Open_Clip()
        {
            _batcher.Begin();
            Assert.True(_batcher.ClipBegin(1, 2, 30, 40));
            _batcher.End();
            Assert.Throws<System.InvalidOperationException>(_batcher.Begin);
            _batcher.ClipEnd();
            _batcher.Begin();
            _batcher.End();
        }
#endif

        // the direct draw itself ends the recording, and the replay's change of viewport drops the clip
        [Fact]
        public void A_Direct_Draw_That_Ends_A_Recording_Keeps_The_Clip()
        {
            GfxBuffer vertices = _device.Name(_device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true), "vb2");
            GfxBuffer indices = _device.Name(_device.CreateBuffer(GfxBufferKind.Indices16, 12, true), "idx2");
            _batcher.BeginRecording(new RecordedPass(), Color.Black);
            _device.SetViewport(new Rectangle(0, 0, 400, 300));
            _batcher.Begin();
            Sprite();
            _batcher.SetSampler(GfxSampler.LinearClamp); // closes the segment
            _batcher.SetSampler(GfxSampler.PointClamp);
            _device.SetViewport(new Rectangle(0, 0, 800, 600));
            Assert.True(_batcher.ClipBegin(10, 20, 30, 40));
            _batcher.DrawDirectIndexed(vertices, indices, _a, 0, 6);
            _batcher.ClipEnd();
            _batcher.End();
            Assert.Equal("draw:vb2+idx2@0+6 Hue AlphaBlend Off a,PointClamp clip:10,20,30,40", Draws().Last());
        }

        [Fact]
        public void A_Clip_Is_Inside_Its_Outer_Clip_And_The_Target()
        {
            _batcher.Begin();
            Sprite();
            Assert.True(_batcher.ClipBegin(100, 100, 5000, 200));
            Sprite();
            _batcher.ClipEnd();
            Sprite();
            _batcher.End();
            Assert.Equal(new[] { Quad(0), Quad(1, " clip:100,100,700,200"), Quad(2) }, Draws());
        }

        [Fact]
        public void The_Last_Sprites_Of_An_Inner_Clip_Keep_Their_Own_Clip()
        {
            _batcher.Begin();
            Assert.True(_batcher.ClipBegin(100, 100, 300, 300));
            Assert.True(_batcher.ClipBegin(200, 200, 50, 50));
            Sprite();
            _batcher.SetSampler(GfxSampler.LinearClamp);
            Sprite();
            _batcher.ClipEnd();
            _batcher.SetSampler(GfxSampler.PointClamp);
            Sprite();
            _batcher.ClipEnd();
            _batcher.End();
            Assert.Equal(new[]
            {
                Quad(0, " clip:200,200,50,50"), Quad(1, " clip:200,200,50,50", "a,LinearClamp"), Quad(2, " clip:100,100,300,300")
            }, Draws());
        }

        [Theory]
        [InlineData(2, false)]
        [InlineData(3, false)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        public void Nested_Clip_End_Flushes_Its_Own_Rectangle(int levels, bool recorded)
        {
            var pass = new RecordedPass();
            if (recorded) _batcher.BeginRecording(pass, Color.Black);
            _batcher.Begin();
            for (int i = 0; i < levels; i++)
                Assert.True(_batcher.ClipBegin(100 + i * 20, 100 + i * 20, 200 - i * 40, 200 - i * 40));
            for (int i = levels - 1; i >= 0; i--)
            {
                Sprite();
                _batcher.ClipEnd();
            }
            _batcher.End();
            if (recorded)
            {
                _batcher.StopRecording();
                Assert.Empty(Draws());
                _batcher.SubmitRecording(pass);
                Assert.Equal(levels, pass.Segments.Count);
                for (int i = 0; i < levels; i++)
                {
                    int n = levels - i - 1;
                    Assert.Equal(new Rectangle(100 + n * 20, 100 + n * 20, 200 - n * 40, 200 - n * 40), pass.Segments[i].Scissor);
                }
            }
            var expected = Enumerable.Range(0, levels).Select(i =>
            {
                int n = levels - i - 1;
                return Quad(i, $" clip:{100 + n * 20},{100 + n * 20},{200 - n * 40},{200 - n * 40}");
            }).ToArray();
            Assert.Equal(expected, Draws());
            if (recorded)
            {
                _batcher.ReplayPass(pass);
                Assert.Equal(expected.Select((s, i) => s.Replace($"@{i * 6}+", $"@{(i + levels) * 6}+")), Draws());
            }
        }

        [Theory]
        [InlineData(2, false)]
        [InlineData(3, false)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        public void Ending_Empty_Nested_Clips_Does_Not_Draw(int levels, bool recorded)
        {
            var pass = new RecordedPass();
            if (recorded) _batcher.BeginRecording(pass, Color.Black);
            _batcher.Begin();
            for (int i = 0; i < levels; i++) Assert.True(_batcher.ClipBegin(100 + i * 20, 100 + i * 20, 200 - i * 40, 200 - i * 40));
            for (int i = 0; i < levels; i++) _batcher.ClipEnd();
            _batcher.End();
            if (recorded)
            {
                _batcher.StopRecording();
                _batcher.SubmitRecording(pass);
                _batcher.ReplayPass(pass);
            }
            Assert.Empty(Draws());
        }

        [Fact]
        public void A_Clip_Outside_Of_The_Target_Is_Refused_And_Changes_Nothing()
        {
            _batcher.Begin();
            Assert.False(_batcher.ClipBegin(900, 100, 50, 50));
            Sprite();
            _batcher.End();
            Assert.Equal(new[] { Quad(0) }, Draws());
        }

        [Fact]
        public void A_Replay_Sets_Its_Viewport_And_Clip_And_Puts_Back_The_Own()
        {
            var pass = new RecordedPass();
            _batcher.Begin();
            _device.SetViewport(new Rectangle(0, 0, 400, 300));
            _batcher.BeginRecording(pass, Color.Black);
            Assert.True(_batcher.ClipBegin(10, 20, 30, 40));
            Sprite();
            _batcher.ClipEnd();
            _batcher.StopRecording();
            _device.SetViewport(new Rectangle(0, 0, 800, 600));
            _batcher.SubmitRecording(pass);
            Assert.Equal(new[] { Quad(0, " clip:10,20,30,40") }, Draws());
            Assert.Equal(new Rectangle(0, 0, 800, 600), _device.Viewport);
            Sprite();
            _batcher.End();
            Assert.Equal(new[] { Quad(1) }, Draws());
        }

        [Fact]
        public void The_Tables_Are_Bound_Again_After_The_Device_Forgot_Them()
        {
            GfxTexture hues = _device.CreateTexture(8, 8, GfxFormat.Rgba8), lights = _device.CreateTexture(8, 8, GfxFormat.Rgba8);
            _batcher.SetHueTables(hues, lights);

            for (int i = 0; i < 2; i++)
            {
                _batcher.Begin();
                Sprite();
                _batcher.End();
                Assert.Same(hues, _device.Textures[1]);
                Assert.Same(lights, _device.Textures[2]);
                _device.ForgetState(); // the GPU renderer ran
                _device.Textures[1] = _device.Textures[2] = null;
            }
        }

        // the GPU world's overlay: recorded before the pass it will be drawn in, while another target is current
        [Fact]
        public void A_Deferred_Recording_Is_For_The_Viewport_Of_Its_Pass_And_Leaves_The_Devices_Alone()
        {
            GfxTarget world = _device.CreateTarget(400, 300, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            var pass = new RecordedPass();
            _batcher.BeginDeferredWorld(pass, world.Bounds);
            Assert.Equal(world.Bounds, _batcher.Viewport);
            _batcher.Begin();
            Sprite();
            _batcher.End();
            Assert.Equal(RecordingResult.Changed, _batcher.StopRecording());
            Assert.Equal(new Rectangle(0, 0, 800, 600), _device.Viewport);
            Assert.Equal(_device.Viewport, _batcher.Viewport);
            Assert.Empty(Draws());

            _device.BeginPass(world, GfxLoad.Keep, GfxLoad.Clear, default);
            _device.Record = true;
            _device.Calls.Clear();
            _batcher.SubmitRecording(pass);

            Assert.Single(Draws());
            Assert.Equal(new Vector2(400, 300), _device.Uniforms.ViewportSize);
            Assert.DoesNotContain(_device.Calls, c => c.StartsWith("viewport"));
        }

        // GameController does not touch the batcher when the device was reset: it must notice by itself, also within a batch
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void After_A_Reset_Of_The_Device_The_Next_Draw_Sets_Everything(bool direct)
        {
            GfxTexture hues = _device.Name(_device.CreateTexture(8, 8, GfxFormat.Rgba8), "hues"), lights = _device.Name(_device.CreateTexture(8, 8, GfxFormat.Rgba8), "lights");
            GfxBuffer vertices = _device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true), indices = _device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            _batcher.SetHueTables(hues, lights);
            _batcher.Begin();
            Draw();
            _batcher.SetBlendState(GfxBlend.AlphaBlend); // flushes
            _device.RaiseReset();
            _device.Record = true;
            _device.Calls.Clear();

            Draw();
            _batcher.End();

            foreach (string call in new[] { "bind:1", "bind:2", "bind:0", "uniforms", "pipeline", "clip" })
            {
                Assert.Contains(_device.Calls, c => c.StartsWith(call));
            }

            void Draw()
            {
                if (direct) _batcher.DrawDirectIndexed(vertices, indices, _a, 0, 6);
                else Sprite();
            }
        }

        // the state of the device outlives a batch and a pass; only the clip does not
        [Fact]
        public void A_New_Batch_With_The_Same_States_Sets_Only_The_Clip()
        {
            var fna = new FakeFnaDevice();
            using var gfx = new FnaGfxDevice(fna, true);
            var batcher = new UltimaBatcher2D(gfx) { InstancedSprites = false };
            GfxTexture a = gfx.CreateTexture(8, 8, GfxFormat.Rgba8), hues = gfx.CreateTexture(8, 8, GfxFormat.Rgba8);
            batcher.SetHueTables(hues, hues);
            Batch();
            gfx.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            int forgets = gfx.Forgets;
            fna.Take();

            Batch();

            string[] calls = fna.Take();
            Assert.Single(calls, c => c.StartsWith("draw"));
            Assert.DoesNotContain(calls, c => c == "apply" || c.StartsWith("texture") || c.StartsWith("sampler") || c.StartsWith("uniforms") || c.StartsWith("technique"));
            Assert.Equal(forgets, gfx.Forgets);

            void Batch()
            {
                batcher.Begin();
                batcher.Draw(a, new Vector2(1, 2), Hue, 0f);
                batcher.End();
            }
        }

        // an atlas page freed between the call and the flush
        [Fact]
        public void A_Texture_Disposed_While_Queued_Draws_As_No_Texture()
        {
            GfxTexture page = _device.CreateTexture(8, 8, GfxFormat.Rgba8);
            _batcher.Begin();
            Sprite(page);
            page.Dispose();
            _batcher.End();
            Assert.Null(_device.Textures[0]);
            Assert.Single(Draws());
        }

        // What legacy_flush_lazy was for: runs of instance flushes with nothing changed apply the program once, with both states.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Equal_Flushes_Apply_The_Program_Once(bool lazy)
        {
            var fna = new FakeFnaDevice();
            using var gfx = new FnaGfxDevice(fna, true);
            var batcher = new UltimaBatcher2D(gfx) { LazyTechniqueRestore = lazy, InstancedSprites = true };
            GfxTexture a = gfx.CreateTexture(8, 8, GfxFormat.Rgba8), b = gfx.CreateTexture(8, 8, GfxFormat.Rgba8);
            batcher.Begin();
            Flush(a);
            fna.Take();

            for (int i = 0; i < 10; i++)
            {
                Flush(i % 2 == 0 ? b : a);
            }

            string[] calls = fna.Take();
            Assert.Equal(10, calls.Count(c => c == "draw instances 1"));
            Assert.DoesNotContain("apply", calls);
            Assert.DoesNotContain(calls, c => c.StartsWith("technique"));
            batcher.SetBrightlight(2f);
            Flush(a);
            Assert.Single(fna.Take(), "apply");

            void Flush(GfxTexture texture)
            {
                batcher.Draw(texture, new Vector2(1, 2), Hue, 0f);
                batcher.SetBlendState(GfxBlend.AlphaBlend);
            }
        }
    }
}
