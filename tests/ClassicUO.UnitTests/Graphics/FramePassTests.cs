// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Game.Scenes;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using Target = ClassicUO.Graphics.GfxTarget;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// The passes of a frame, from the client's own code over the FNA backend without a device. The expected lists were
    /// recorded from the code before the targets went through GfxDevice, so they say what FNA is told: the target, the clear
    /// FNA makes itself for a target that does not preserve ("[clear all]"), the clears of the client, and how many draws
    /// follow. Where the passes differ from that code the test says how.
    /// </summary>
    /// <remarks>
    /// Not covered, because they need lights with occluders found in a loaded map, or the GPU renderer: the choice between a
    /// kept and a cleared pass on the atlas of the baked lights (LightBakePrepass); every pass with the GPU world (the overlay,
    /// deferred and direct, and held frames); the read-backs of the checkers. The whole-frame test calls the parts itself, so
    /// it does not prove their order in GameController.Draw.
    /// </remarks>
    [Collection(nameof(DepthModelSwitchCollection))]
    public sealed class FramePassTests : IDisposable
    {
        private const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        // sizes tell the targets apart in FNA's calls
        private static readonly (string Name, int Width, int Height)[] Sizes =
        {
            ("world", 640, 480), ("light", 641, 480), ("land", 642, 480), ("ui", 799, 600), ("cache", 801, 600), ("border", 800, 600), ("atlas", LightOcclusionBake.AtlasSize, LightOcclusionBake.AtlasSize)
        };

        private readonly GameSeam _seam = new(mapBlocks: 8);
        private readonly FakeFnaDevice _fna = new();
        private readonly GfxDevice _gfx;
        private readonly UltimaBatcher2D _batcher;
        private readonly RenderTargets _targets = new();
        private readonly GameScene _scene;
        private readonly World _world = new();
        private readonly Dictionary<string, Target> _made = new();

        public FramePassTests()
        {
            _gfx = new FnaGfxDevice(_fna, true);
            _batcher = new UltimaBatcher2D(_gfx);
            GfxTexture any = _gfx.CreateTexture(8, 8, GfxFormat.Rgba8);
            _batcher.SetHueTables(any, any);
            _targets.InitializeBackground(_gfx.CreateTexture(256, 256, GfxFormat.Rgba8));
            Set(_targets, "_geometry", RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480)));
            Put("_worldRenderTarget", "world", true);
            Put("_lightRenderTarget", "light", false);
            Put("_uiRenderTarget", "ui", true);
            Put("_uiCacheRenderTarget", "cache", true);
            Put("_borderRenderTarget", "border", true);

            _world.MapIndex = 0;
            _world.CreatePlayer(1);
            _scene = new GameScene(_world);
            _scene.Camera.Bounds = new Rectangle(80, 60, 640, 480);
            Set(_seam.Game, "_uoSpriteBatch", _batcher);
            Set(_seam.Game, "_renderTargets", _targets);
            Set(_seam.Game, "_uiCache", new GameController.UiCacheState());
            Set(_seam.Game, "<Scene>k__BackingField", _scene);
            SolidColours(_gfx);
            Set(_seam.Game, "<Gfx>k__BackingField", _gfx);
            Night(false);
            LightOcclusion.OverrideForTests = LightBatch.OverrideForTests = LightOcclusionBake.OverrideForTests = LightAlphaFade.OverrideForTests = false;
            LandSurfaceClip.OverrideForTests = false;
            _fna.Take();
        }

        public void Dispose()
        {
            LightOcclusion.OverrideForTests = LightBatch.OverrideForTests = LightOcclusionBake.OverrideForTests = LightAlphaFade.OverrideForTests = null;
            LandSurfaceClip.OverrideForTests = null;
            SolidColours(null);
            _seam.Dispose();
        }

        private static void SolidColours(GfxDevice device)
        {
            ((System.Collections.IDictionary)typeof(SolidColorTextureCache).GetField("_textures", Members).GetValue(null)).Clear();
            SolidColorTextureCache.Initialize(device);
        }

        private void Put(string field, string name, bool preserve) => Set(_targets, field, Make(name, preserve));

        private Target Make(string name, bool preserve)
        {
            (_, int width, int height) = Sizes.Single(s => s.Name == name);
            return _made[name] = _gfx.CreateTarget(width, height, name == "land" ? GfxFormat.R32F : GfxFormat.Rgba8,
                name == "land" ? GfxDepthBuffer.Depth : GfxDepthBuffer.DepthStencil, preserve);
        }

        private static void Set(object target, string name, object value)
        {
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                if (t.GetField(name, Members | BindingFlags.DeclaredOnly) is { } field)
                {
                    field.SetValue(target, value);

                    return;
                }
            }

            throw new MissingFieldException(name);
        }

        private static object Call(object target, string name, params object[] args)
        {
            MethodInfo method = target.GetType().GetMethods(Members).Single(m => m.Name == name && !m.IsGenericMethod && m.GetParameters().Length == args.Length);

            return method.Invoke(target, args);
        }

        // "Light.RealOverall" etc. are private-set or not, by version of the world: the level the scene compares
        private void Night(bool night)
        {
            _world.Light.RealOverall = _world.Light.Overall = night ? 20 : 0;
            _world.Light.RealPersonal = _world.Light.Personal = 0;
        }

        // ---- the parts of a frame, as GameController.Draw calls them ----

        private void World() => Call(_scene, "DrawWorld", _batcher, _scene.Camera.ViewTransformMatrix, _targets);

        private void Lights() => Call(_scene, "PrepareLightsRendering", _batcher, _scene.Camera.ViewTransformMatrix, _targets);

        private void Ui(bool cached)
        {
            if (cached)
            {
                Call(_seam.Game, "DrawUiCached");

                return;
            }
            Call(_seam.Game, "DrawUiDirect", true);
        }

        private void Final()
        {
            _targets.Draw(_batcher);
        }

        private List<string> Take()
        {
            var list = new List<string>();
            int draws = 0;

            foreach (string call in _fna.Take())
            {
                if (call.StartsWith("draw"))
                {
                    draws++;

                    continue;
                }

                bool pass = call.StartsWith("target ") || call.StartsWith("clear ") || call == "[clear all]" || call.StartsWith("new target") || call.StartsWith("read");

                if (!pass)
                {
                    continue;
                }

                if (draws != 0)
                {
                    list.Add($"{draws} draws");
                    draws = 0;
                }

                string text = call;

                foreach ((string name, int width, int height) in Sizes)
                {
                    text = text.Replace($"target {width}x{height}", "target " + name);
                }

                list.Add(text);
            }

            if (draws != 0)
            {
                list.Add($"{draws} draws");
            }

            return list;
        }

        private static void Same(string expected, List<string> actual) =>
            Assert.Equal(string.Join('\n', expected.Split('|').Select(s => s.Trim())), string.Join('\n', actual));

        private const string WorldPass = "target world | clear Target, DepthBuffer, Stencil 0,0,0,1 1 0 | target back | [clear all]";
        private const string CachedUi = "target cache | target ui";
        private const string ChangedUi = "target cache | clear Target, DepthBuffer, Stencil 0,0,0,0 1 0 | target ui | clear Target, DepthBuffer, Stencil 0,0,0,0 1 0 | 1 draws";

        // Before: a pass on the back buffer in front of these, which nothing was drawn in.
        private const string BakedFinal = "target border | 6 draws | target back | [clear all] | 4 draws";
        private const string CurrentFinal = "target back | [clear all] | 4 draws";

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_World_Is_One_Cleared_Pass(bool night)
        {
            Night(night);
            World();
            Same(WorldPass, Take());
        }

        // "You are dead" is drawn under the composite and is not seen; it needs a pass all the same. The back buffer is current
        // at the start of a frame, so FNA is asked for nothing new
        [Fact]
        public void The_Death_Screen_Is_A_Pass_On_The_Back_Buffer()
        {
            _world.PlayerState.DeathScreenTimer = long.MaxValue;
            _world.Writer.SetDead(_world.Player, true);
            var recording = new RecordingGfxDevice();
            var batcher = new UltimaBatcher2D(recording);
            UltimaOnline uo = _seam.Game.UO;
            Set(uo, "<FontGlyphAtlas>k__BackingField", new FontGlyphAtlas(uo.FileManager.Fonts, recording));
            recording.Take();

            Assert.Equal(true, Call(_scene, "CheckDeathScreen", batcher));

            string[] calls = recording.Take().Where(c => c.StartsWith("pass") || c.StartsWith("draw") || c.StartsWith("instances")).ToArray();
            Assert.Equal("pass:null,Discard,Discard", calls[0]);
            Assert.True(calls.Length > 1);
            Assert.Single(calls, c => c.StartsWith("pass"));
        }

        // the last complete world stays on the screen
        [Fact]
        public void A_World_Whose_Chunks_Are_Not_Ready_Has_No_Pass()
        {
            bool before = Settings.GlobalSettings.LandReady;

            try
            {
                Settings.GlobalSettings.LandReady = true;
                World();
                Assert.Empty(Take());
            }
            finally
            {
                Settings.GlobalSettings.LandReady = before;
            }
        }

        [Fact]
        public void The_Day_Has_An_Empty_Light_Pass()
        {
            Lights();
            Same("target light | [clear all] | clear Target 0,0,0,0 0 0 | target back | [clear all]", Take());
        }

        // Before: a clear to black in front of the one to the ambient level.
        [Fact]
        public void The_Night_Starts_At_The_Ambient_Level()
        {
            Night(true);
            Lights();
            Same("target light | [clear all] | clear Target 0.375,0.375,0.375,1 1 0 | target back | [clear all]", Take());
        }

        [Fact]
        public void The_Alternative_Lights_Start_At_Black()
        {
            Night(true);
            ProfileManager.CurrentProfile.UseAlternativeLights = true;
            Lights();
            Same("target light | [clear all] | clear Target 0,0,0,1 1 0 | target back | [clear all]", Take());
        }

        // Before: the stencil was cleared by a call of its own, and the depth, which the lights do not use, was not.
        [Fact]
        public void The_Light_Occlusion_Starts_With_An_Empty_Stencil()
        {
            Night(true);
            LightOcclusion.OverrideForTests = LightBatch.OverrideForTests = true;
            Lights();
            Same("target light | [clear all] | clear Target, DepthBuffer, Stencil 0.375,0.375,0.375,1 1 0 | target back | [clear all]", Take());
        }

        // The world target is entered a second time: its colour stays. Before: the first clear did not name the stencil, which
        // the land target does not have; the clear colour of the second one, which clears no colour, was black.
        [Fact]
        public void The_Land_Surface_Interrupts_The_World()
        {
            Set(_scene, "_landSurface", Make("land", true));
            Set(_scene, "_landWorld", _targets.WorldRenderTarget);
            World();
            Take();
            _batcher.Begin();
            Call(_scene, "RecordLandSurface", _batcher, typeof(GameScene).GetField("_renderLists", Members).GetValue(_scene));
            _batcher.EndLandClip();
            Same("target land | clear Target, DepthBuffer, Stencil -32768,0,0,0 1 0 | target world | clear DepthBuffer, Stencil 0,0,0,0 1 0", Take());
        }

        [Fact]
        public void A_Cached_Ui_Is_Cleared_Only_When_It_Changed()
        {
            Ui(true);
            Same(ChangedUi, Take());
            Final();
            Same(BakedFinal, Take());
            Ui(true);
            Same(ChangedUi, Take()); // the uploads of the first frame count as a change
            Final();
            Take();
            Ui(true);
            Same(CachedUi, Take());
            Final();
            Same(CurrentFinal, Take());
        }

        [Fact]
        public void The_Ui_Without_The_Cache_Is_Cleared_Every_Frame()
        {
            for (int frame = 0; frame < 3; frame++)
            {
                Ui(false);
                Same("target ui | clear Target, DepthBuffer, Stencil 0,0,0,0 1 0", Take());
                Final();
                Same(frame == 0 ? BakedFinal : CurrentFinal, Take());
            }
        }

        // a window without a size
        [Fact]
        public void The_Ui_Without_A_Target_Is_Drawn_On_The_Back_Buffer()
        {
            Set(_targets, "_uiRenderTarget", null);
            Ui(false);
            Same("target back | clear Target, DepthBuffer, Stencil 0,0,0,0 1 0", Take());
        }

        // Neither pass needs the depth and stencil of the last frame: what draws clears them first.
        [Fact]
        public void The_Cached_Ui_Clears_Depth_And_Stencil_Before_It_Draws()
        {
            var device = new RecordingGfxDevice();
            var batcher = new UltimaBatcher2D(device);
            GfxTexture any = device.CreateTexture(8, 8, GfxFormat.Rgba8);
            batcher.SetHueTables(any, any);
            GfxTarget Target(string name) => device.Name(device.CreateTarget(800, 600, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true), name);
            Set(_targets, "_uiCacheRenderTarget", Target("cache"));
            Set(_targets, "_uiRenderTarget", Target("ui"));
            Set(_seam.Game, "_uoSpriteBatch", batcher);
            Set(_seam.Game, "<Gfx>k__BackingField", device);

            string[] Passes() => device.Take().Where(c => c.StartsWith("pass:") || c.StartsWith("clear:") || c.StartsWith("draw:") || c.StartsWith("instances:"))
                .Select(c => c.StartsWith("draw:") || c.StartsWith("instances:") ? "draw" : c).ToArray();

            // the whole call, with all its parts and values: a clear of the colour alone must not pass
            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            device.Take();
            device.Clear(GfxClearParts.Colour | GfxClearParts.Depth | GfxClearParts.Stencil, new GfxClear(Vector4.Zero));
            string clear = Assert.Single(device.Take());
            Assert.StartsWith("clear:Colour, Depth, Stencil,", clear);
            Ui(true);
            Assert.Equal(new[] { "pass:cache,Keep,Discard", clear, "pass:ui,Keep,Discard", clear, "draw" }, Passes());
            Ui(true);
            Passes();
            Ui(true);
            Assert.Equal(new[] { "pass:cache,Keep,Discard", "pass:ui,Keep,Discard" }, Passes());

            // a direct draw ends a recording
            GfxBuffer vertices = device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            device.BeginPass(_targets.UiCacheRenderTarget, GfxLoad.Keep, GfxLoad.Discard, default);
            batcher.BeginRecording(new RecordedPass(), Color.Transparent);
            batcher.Begin();
            batcher.Draw(any, new Vector2(1, 1), Vector3.UnitZ, 0f);
            batcher.SetWorldOffset(0, 0);
            batcher.DrawDirectIndexed(vertices, indices, any, 0, 6);
            batcher.ResetWorldOffset();
            batcher.End();
            batcher.StopRecording();
            string[] aborted = Passes();
            Assert.Equal(new[] { "pass:cache,Keep,Discard", clear }, aborted.Take(2));
            Assert.All(aborted.Skip(2), c => Assert.Equal("draw", c));
            Assert.True(aborted.Length > 2);
        }

        // 255 stencil references, then the stencil is cleared in the middle of the pass and they start over
        [Fact]
        public void The_Baked_Lights_Clear_The_Stencil_Of_The_Atlas_When_The_References_Are_Used_Up()
        {
            Assert.Equal(true, Call(_scene, "EnsureAtlas", _gfx));
            Assert.Equal(false, Call(_scene, "EnsureAtlas", _gfx));
            Same("new target atlas Color Depth24Stencil8 0 PreserveContents", Take());
            _gfx.BeginPass((GfxTarget)typeof(GameScene).GetField("_lkAtlas", Members).GetValue(_scene), GfxLoad.Keep, GfxLoad.Keep, default);
            var light = new SpriteInfo { Texture = _gfx.CreateTexture(8, 8, GfxFormat.Rgba8), UV = new Rectangle(0, 0, 8, 8) };

            for (int i = 0; i < 256; i++)
            {
                Call(_scene, "BakeOne", _batcher, Matrix.Identity, 0, light, Vector2.Zero, Vector3.UnitZ, 0, 0);
            }

            Same("target atlas | 255 draws | clear Stencil 0,0,0,0 0 0 | 1 draws", Take());
        }

        [Fact]
        public void The_Light_Pass_Clears_Its_Stencil_When_The_References_Are_Used_Up()
        {
            LightOcclusion.OverrideForTests = LightBatch.OverrideForTests = true;
            _gfx.BeginPass(_targets.LightRenderTarget, GfxLoad.Clear, GfxLoad.Clear, default);
            Take();
            var light = new SpriteInfo { Texture = _gfx.CreateTexture(8, 8, GfxFormat.Rgba8), UV = new Rectangle(0, 0, 8, 8) };
            object entry = Activator.CreateInstance(typeof(FrameLights).GetNestedType("Entry", Members));
            _batcher.Begin(Matrix.Identity);

            for (int i = 0; i < 256; i++)
            {
                Call(_scene, "DrawMasked", _batcher, Matrix.Identity, entry, 0, 0, light, Vector2.Zero, Vector3.UnitZ);
            }

            _batcher.SetStencil(GfxDepth.Off);
            _batcher.End();
            Same("255 draws | clear Stencil 0,0,0,0 0 0 | 1 draws", Take());
        }

        [Fact]
        public void The_Composite_Without_A_Border_Clears_The_Back_Buffer()
        {
            Set(_targets, "_uiRenderTarget", null);
            _targets.WorldFade = 0.5f;
            _gfx.BeginPass(_targets.WorldRenderTarget, GfxLoad.Clear, GfxLoad.Clear, default);
            Take();
            Final();
            Same("target back | [clear all] | clear Target 0,0,0,1 1 0 | 5 draws", Take());
        }

        [Fact]
        public void The_Parts_Of_A_Frame_Follow_Each_Other()
        {
            Night(true);
            World();
            Lights();
            Ui(true);
            Final();
            Same(WorldPass + " | target light | [clear all] | clear Target 0.375,0.375,0.375,1 1 0 | target back | [clear all] | " + ChangedUi + " | " + BakedFinal, Take());
        }

        // The window's new size disposes the targets, the one of the last frame's passes too. The fake FNA cannot dispose.
        [Fact]
        public void A_Resize_Between_Frames_Makes_New_Targets()
        {
            var device = new RecordingGfxDevice();
            var targets = new RenderTargets { PreserveWorldContents = true };
            targets.EnsureSizes(device, RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480)));
            GfxTarget ui = targets.UiRenderTarget, light = targets.LightRenderTarget, world = targets.WorldRenderTarget;
            device.BeginPass(ui, GfxLoad.Keep, GfxLoad.Keep, default);
            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            targets.EnsureSizes(device, RenderGeometry.Compute(1000, 700, 1000, 700, 1f, new Rectangle(80, 60, 650, 490)));
            Assert.True(ui.IsDisposed && light.IsDisposed && world.IsDisposed);
            Assert.Equal((1000, 700, true), (targets.UiRenderTarget.Width, targets.UiRenderTarget.Height, targets.UiRenderTarget.Preserves));
            Assert.Equal((650, 490, true), (targets.WorldRenderTarget.Width, targets.WorldRenderTarget.Height, targets.WorldRenderTarget.Preserves));
            Assert.Equal((650, 490, false), (targets.LightRenderTarget.Width, targets.LightRenderTarget.Height, targets.LightRenderTarget.Preserves));
            ui = targets.UiRenderTarget;
            targets.EnsureSizes(device, RenderGeometry.Compute(1000, 700, 1000, 700, 1f, new Rectangle(80, 60, 650, 490)));
            Assert.Same(ui, targets.UiRenderTarget);
        }

        // the kept state is forgotten in a reset (display change, vsync); the passes do not depend on it
        [Fact]
        public void The_Passes_After_A_Reset_Are_The_Same()
        {
            Ui(true);
            Final();
            Ui(true);
            Final();
            Take();
            _fna.RaiseReset();
            Ui(true);
            Same(CachedUi, Take());
            Final();
            Same(CurrentFinal, Take());
            Assert.Null(_fna.Target);
        }

        // A failed target throws with the reason; the old one is gone already, as before. Another call would try again, but in the
        // client nothing catches the exception in Draw: it ends the client.
        [Fact]
        public void A_Target_That_Cannot_Be_Made_Leaves_No_Half_Of_One()
        {
            var device = new RecordingGfxDevice();
            var targets = new RenderTargets();
            targets.EnsureSizes(device, RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480)));
            RenderGeometry larger = RenderGeometry.Compute(1000, 700, 1000, 700, 1f, new Rectangle(80, 60, 640, 480));
            device.FailTargets = true;
            Assert.Equal("no memory", Assert.Throws<OutOfMemoryException>(() => targets.EnsureSizes(device, larger)).Message);
            Assert.True(targets.UiRenderTarget.IsDisposed);
            device.FailTargets = false;
            targets.EnsureSizes(device, larger);
            Assert.Equal((1000, false), (targets.UiRenderTarget.Width, targets.UiRenderTarget.IsDisposed));
        }

        // the displayed world is not touched, and no candidate stays
        [Fact]
        public void A_World_Candidate_That_Cannot_Be_Made_Keeps_The_World()
        {
            GfxTarget world = _targets.WorldRenderTarget, light = _targets.LightRenderTarget;
            _fna.FailTargets = true;
            Assert.False(_targets.TryBeginWorldCandidate(_gfx, null));
            Assert.Equal("no memory", _targets.LastCandidateError);
            Assert.Same(world, _targets.WorldRenderTarget);
            Assert.Same(light, _targets.LightRenderTarget);
            Assert.False(world.IsDisposed || light.IsDisposed);
            Assert.Equal(0, _targets.WorldCandidateBytes);
            Assert.Null(typeof(RenderTargets).GetField("_candidateWorld", Members).GetValue(_targets));
        }

        // The art recovery's way out and back: with the wrong host's question every candidate was refused, and the client ended.
        [Fact]
        public void A_World_Candidate_On_Our_Device_Is_Taken()
        {
            using var host = new SdlGpuHost(new FakeSdlGpu(), "vulkan", false, false);
            host.PrepareWindow();
            host.BindWindow(1);
            GfxDevice device = host.CreateDevice(1, 64, 32, null);
            var targets = new RenderTargets();
            targets.EnsureSizes(device, RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480)));
            GfxTarget shown = targets.WorldRenderTarget;
            Assert.True(targets.TryBeginWorldCandidate(device, host), targets.LastCandidateError);
            Assert.NotSame(shown, targets.WorldRenderTarget);
            targets.EndWorldCandidate(true);
            Assert.False(shown.IsDisposed); // the frame that draws the new one may still be lost
            targets.EndFrame(false);
            Assert.True(shown.IsDisposed);
            Assert.True(targets.HasCompleteWorld);

            // a host without SDL_GPU still has none to give
            Assert.False(targets.TryBeginWorldCandidate(device, new FnaHost(new FakeFnaHostDevice(), false, false)));
            Assert.Contains("native allocation", targets.LastCandidateError);
        }

        // The new pair was drawn in the lost frame alone: shown, it would be an empty picture.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_Candidate_Whose_Frame_Is_Lost_Gives_The_Old_World_Back(bool hasOld)
        {
            using var host = new SdlGpuHost(new FakeSdlGpu(), "vulkan", false, false);
            host.PrepareWindow();
            host.BindWindow(1);
            GfxDevice device = host.CreateDevice(1, 64, 32, null);
            var targets = new RenderTargets();
            RenderGeometry geometry = RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480));
            targets.EnsureSizes(device, geometry);
            targets.HasCompleteWorld = true;
            targets.EndFrame(false);

            if (!hasOld)
            {
                targets.ReleasePreservedWorld();
            }

            GfxTarget world = targets.WorldRenderTarget, light = targets.LightRenderTarget;
            targets.WorldFade = 0.5f;
            Assert.True(targets.TryBeginWorldCandidate(device, host), targets.LastCandidateError);
            GfxTarget next = targets.WorldRenderTarget;
            targets.WorldFade = 1f;
            targets.EndWorldCandidate(true);
            Assert.Equal((true, false), (targets.HasCompleteWorld, targets.WorldLoading));
            targets.EndFrame(true);

            Assert.Equal((world, light, hasOld, !hasOld, 0.5f), (targets.WorldRenderTarget, targets.LightRenderTarget, targets.HasCompleteWorld, targets.WorldLoading, targets.WorldFade));
            Assert.False(next.IsDisposed);
            Assert.NotEqual(0, targets.WorldCandidateBytes);
            targets.EnsureSizes(device, geometry); // as each frame begins
            Assert.Same(world, targets.WorldRenderTarget);

            Assert.True(targets.TryBeginWorldCandidate(device, host), targets.LastCandidateError);
            Assert.Same(next, targets.WorldRenderTarget); // the memory is not asked for again
            targets.EndWorldCandidate(true);
            targets.EndFrame(false);
            Assert.True(world?.IsDisposed ?? true);
            Assert.Equal((next, true, false), (targets.WorldRenderTarget, targets.HasCompleteWorld, targets.WorldLoading));
            targets.Dispose();
            Assert.True(next.IsDisposed);
        }

        [Fact]
        public void A_Lost_Frame_Completes_No_World_But_Keeps_An_Older_One()
        {
            _targets.HasCompleteWorld = false;
            _targets.EndFrame(false);
            _targets.HasCompleteWorld = true; // this frame's
            _targets.EndFrame(true);
            Assert.False(_targets.HasCompleteWorld);

            _targets.HasCompleteWorld = true;
            _targets.EndFrame(false);
            _targets.HasCompleteWorld = true;
            _targets.EndFrame(true); // the target keeps the picture of the frame before
            Assert.True(_targets.HasCompleteWorld);
        }

        /// <summary>The first frame into a new world target was lost, and the next one is held: black, not the empty target.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_Hold_After_A_Lost_Frame_Is_Black_Only_When_The_Target_Was_New(bool newTarget)
        {
            using var host = new SdlGpuHost(new FakeSdlGpu(), "vulkan", false, false);
            Set(_seam.Game, "<GraphicsHost>k__BackingField", host);
            var pass = new object();
            var gate = (WorldSettleGate)typeof(GameScene).GetField("_settle", Members).GetValue(_scene);
            Target target = _targets.WorldRenderTarget;

            for (int i = 0; i < 2; i++) // the entry
            {
                Begin(0);
                gate.End(true);
                _scene.EndWorldFrame(_targets, false);
            }

            if (newTarget)
            {
                target = _targets.LightRenderTarget; // any other one
            }

            Assert.False(Begin(0));
            gate.End(true);
            _scene.EndWorldFrame(_targets, true);

            Assert.True(Begin(100_000)); // a teleport
            Assert.Equal(newTarget ? 0f : 1f, gate.Fade);

            // GameScene.Draw calls it: TieReadyAdmissionTests
            bool Begin(double x) => (bool)typeof(GameScene).GetMethod("BeginSettle", Members).Invoke(_scene, [pass, target, x, 0d, 0L]);
        }

        /// <summary>A complete world, then a lost frame that is not complete, or one with other lights: the targets still hold the
        /// picture of the frame before.</summary>
        [Fact]
        public void A_Lost_Incomplete_Frame_Gives_The_Complete_World_And_Its_Lights_Back()
        {
            Func<Vector3> hue = static () => Vector3.One, otherHue = static () => Vector3.Zero;
            Func<GfxBlend> blend = static () => GfxBlend.Multiply, otherBlend = static () => GfxBlend.Additive;
            _targets.SetLightsConfiguration(blend, hue);
            _targets.HasCompleteWorld = true;
            _targets.EndFrame(false);

            _targets.SetLightsConfiguration(otherBlend, otherHue);
            _targets.HasCompleteWorld = false;
            _targets.EndFrame(true);
            Assert.True(_targets.HasCompleteWorld);
            Assert.Equal((hue, blend), Lights());

            _targets.SetLightsConfiguration(otherBlend, otherHue);
            _targets.HasCompleteWorld = false;
            _targets.EndFrame(false);
            _targets.EndFrame(true);
            Assert.False(_targets.HasCompleteWorld);
            Assert.Equal((otherHue, otherBlend), Lights());

            _targets.HasCompleteWorld = true;
            _targets.EndFrame(false);
            _targets.LoseWorldPicture();
            _targets.EndFrame(true);
            Assert.False(_targets.HasCompleteWorld);

            (Func<Vector3>, Func<GfxBlend>) Lights() => ((Func<Vector3>)Field("_lightsHue"), (Func<GfxBlend>)Field("_lightsBlendState"));
            object Field(string name) => typeof(RenderTargets).GetField(name, Members).GetValue(_targets);
        }

        /// <summary>The bakes of a lost frame are not in the atlas, whose picture stays from frame to frame: all are made again. A lost frame
        /// without a bake costs none.</summary>
        [Fact]
        public void A_Lost_Frame_Takes_Its_Baked_Lights_Back()
        {
            var shelf = (LightBakeShelf)typeof(GameScene).GetField("_lkShelf", Members).GetValue(_scene);
            int generation = shelf.Generation;
            Bake();
            _scene.EndWorldFrame(_targets, false);
            _scene.EndWorldFrame(_targets, true); // it had none
            Assert.Equal((generation, false), (shelf.Generation, Clear()));

            Bake();
            _scene.EndWorldFrame(_targets, true);
            Assert.True(shelf.Generation > generation); // no light's bake is taken for a good one
            Assert.True(Clear()); // the clear of the lost frame may be missing too

            generation = shelf.Generation;
            _scene.EndWorldFrame(_targets, true);
            Assert.Equal(generation, shelf.Generation);

            void Bake()
            {
                Set(_scene, "_lkClear", false);
                Set(_scene, "_lkBakes", (long)typeof(GameScene).GetField("_lkBakes", Members).GetValue(_scene) + 1); // LightBakePrepass
            }

            bool Clear() => (bool)typeof(GameScene).GetField("_lkClear", Members).GetValue(_scene);
        }

        /// <summary>The way back to the GPU renderer ends only when its first complete frame was sent; FNA cannot tell, so there it
        /// ends at once. In a process of its own: the end of a frame ends the client when any test before it left a failure in
        /// <see cref="GpuDeviceLost"/>.</summary>
        [Fact]
        public void An_Art_Retry_Ends_With_A_Frame_That_Is_Not_Lost()
        {
            string output = ChildProcess.Run(typeof(FramePassTests), nameof(ArtRetry), new Dictionary<string, string>(), TimeSpan.FromMinutes(1));
            Assert.Contains($"{nameof(ArtRetry)} done", output);
        }

        internal static void ArtRetry()
        {
            foreach (bool shares in new[] { true, false })
            {
                using var tests = new FramePassTests();
                tests.EndArtRetry(shares);
            }

            Console.WriteLine($"{nameof(ArtRetry)} done");
        }

        private void EndArtRetry(bool shares)
        {
            var gpu = new FakeSdlGpu();
            using var sdlGpu = new SdlGpuHost(gpu, "vulkan", false, false);
            sdlGpu.PrepareWindow();
            sdlGpu.BindWindow(1);
            sdlGpu.CreateDevice(1, 64, 32, null);
            GameController game = _seam.Game;
            Set(game, "<GraphicsHost>k__BackingField", shares ? sdlGpu : new FnaHost(new FakeFnaHostDevice(), false, false));
            Set(game, "<ArtRetry>k__BackingField", new Uo.Render.ArtRetryPolicy());
            Set(game, "<ArtFallbackActive>k__BackingField", true);
            Set(game, "<ArtRetryActive>k__BackingField", true);

            Call(_scene, "CompleteArtRetry", _targets);
            Assert.Equal((shares, shares), (game.ArtRetryActive, game.ArtFallbackActive));

            if (!shares)
            {
                // FNA never tells of a lost frame, so nothing is kept for one
                _targets.HasCompleteWorld = true;
                Set(_scene, "_hadWorldFrame", false);
                ((ClassicUO.Host.IHostedGame)game).EndFrame();
                Assert.Equal((false, false), (Is(_targets, "_shownComplete"), Is(_scene, "_hadWorldFrame")));

                static bool Is(object owner, string field) => (bool)owner.GetType().GetField(field, Members).GetValue(owner);
            }

            if (shares)
            {
                Set(game, "<ArtRetryStartedMs>k__BackingField", long.MinValue);
                Present(lost: true);
                Assert.NotEqual(long.MinValue, game.ArtRetryStartedMs); // now: the whole time again
                long started = game.ArtRetryStartedMs;
                Present(lost: false); // of a frame that completed nothing
                Assert.Equal((true, started), (game.ArtRetryActive, game.ArtRetryStartedMs));
                Call(_scene, "CompleteArtRetry", _targets);
                Present(lost: false);
                Assert.Equal((false, false), (game.ArtRetryActive, game.ArtFallbackActive));
            }

            void Present(bool lost)
            {
                gpu.FailSubmits = lost;
                sdlGpu.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
                ((ClassicUO.Host.IHostedGame)game).EndFrame();
                Assert.Equal(lost, sdlGpu.FrameLost);
            }
        }

        /// <summary>The change to Compatibility, with all that draws it: a lost frame keeps the old world on the screen, and the
        /// next one completes the change.</summary>
        [Fact]
        public void A_Lost_Frame_Does_Not_End_The_Change_To_Compatibility()
        {
            var gpu = new FakeSdlGpu();
            using var host = new SdlGpuHost(gpu, "vulkan", false, false);
            host.PrepareWindow();
            host.BindWindow(1);
            GfxDevice device = host.CreateDevice(1, 800, 600, null);
            Set(_seam.Game, "<GraphicsHost>k__BackingField", host);
            Set(_seam.Game, "<Gfx>k__BackingField", device);
            SolidColours(device);
            var batcher = new UltimaBatcher2D(device);
            GfxTexture any = device.CreateTexture(8, 8, GfxFormat.Rgba8);
            batcher.SetHueTables(any, any);
            var targets = new RenderTargets();
            targets.EnsureSizes(device, RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480)));
            targets.HasCompleteWorld = true;
            targets.EndFrame(false);
            GfxTarget old = targets.WorldRenderTarget;
            Call(_scene, "InvalidateRendererState");
            Set(_scene, "_artTargetsVersion", targets.WorldTargetsVersion);
            var recovery = (WorldRecovery)typeof(GameScene).GetField("_artCompatibility", Members).GetValue(_scene);
            recovery.Begin(0, true);
            _world.Player.X = _world.Player.Y = 500; // far from the map: no chunk to wait for

            Draw(lost: true);
            Assert.True(recovery.Active);
            Assert.Same(old, targets.WorldRenderTarget);
            Assert.False(old.IsDisposed);
            Assert.True(targets.HasCompleteWorld);

            Draw(lost: false);
            Assert.False(recovery.Active);
            Assert.NotSame(old, targets.WorldRenderTarget);
            Assert.True(old.IsDisposed);
            Assert.True(targets.HasCompleteWorld);
            targets.Dispose();

            void Draw(bool lost)
            {
                gpu.FailSubmits = lost;
                ClassicUO.Game.LookPrefetch.BeginDraw(); // as GameController.Draw does; its counts are static
                Call(_scene, "DrawArtCompatibility", batcher, _scene.Camera.ViewTransformMatrix, targets);
                Assert.False(recovery.Active); // the frame is complete
                host.Present();
                Assert.Equal(lost, host.FrameLost);
                targets.EndFrame(host.FrameLost); // as GameController.EndFrame does
                _scene.EndWorldFrame(targets, host.FrameLost);
            }
        }

        // the world is made and its light target is not: the world must not stay behind
        [Fact]
        public void A_World_Candidate_Without_Its_Light_Target_Is_Disposed()
        {
            var device = new RecordingGfxDevice { TargetsLeft = 1 };
            GfxTarget world = _targets.WorldRenderTarget, light = _targets.LightRenderTarget;
            Assert.False(_targets.TryBeginWorldCandidate(device, null));
            Assert.NotNull(device.LastTarget);
            Assert.True(device.LastTarget.IsDisposed);
            Assert.Equal("no memory", _targets.LastCandidateError);
            Assert.Equal((world, light, 0L), (_targets.WorldRenderTarget, _targets.LightRenderTarget, _targets.WorldCandidateBytes));
            Assert.Null(typeof(RenderTargets).GetField("_candidateWorld", Members).GetValue(_targets));
        }
    }
}
