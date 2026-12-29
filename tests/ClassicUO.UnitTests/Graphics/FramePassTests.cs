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
            _targets.InitializeBackground(() => _gfx.CreateTexture(256, 256, GfxFormat.Rgba8));
            Set(_targets, "_geometry", RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480)));
            Put("_worldRenderTarget", "world", true);
            Put("_lightRenderTarget", "light", false);
            Put("_uiRenderTarget", "ui", true);
            Put("_uiCacheRenderTarget", "cache", true);
            Put("_borderRenderTarget", "border", true);
            _targets.HasLightLayer = true;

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
                name == "land" ? GfxDepthBuffer.Depth : name is "light" or "border" ? GfxDepthBuffer.None : GfxDepthBuffer.DepthStencil, preserve);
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

        [Theory]
        [InlineData(1f, false)]
        [InlineData(2f, false)]
        [InlineData(0.5f, true)]
        [InlineData(2.5f, true)]
        public void The_Death_Screen_Waits_For_The_Composite_And_Preserves_The_World(float zoom, bool resize)
        {
            _scene.Camera.Zoom = zoom;
            Assert.Equal(zoom, _scene.Camera.Zoom);
            if (resize)
            {
                _fna.BackBufferBounds = new Rectangle(0, 0, 1080, 720);
                _targets.EnsureSizes(_gfx, RenderGeometry.Compute(1080, 720, 1080, 720, 1f, new Rectangle(120, 90, 720, 520)));
            }
            _world.PlayerState.DeathScreenTimer = long.MaxValue;
            _world.Writer.SetDead(_world.Player, true);
            UltimaOnline uo = _seam.Game.UO;
            Set(uo, "<FontGlyphAtlas>k__BackingField", new FontGlyphAtlas(uo.FileManager.Fonts, _gfx));
            _fna.Take();
            var world = _targets.WorldRenderTarget;
            var light = _targets.LightRenderTarget;

            Assert.True(DeathScreen());
            Assert.Empty(Take());
            var pass = new RecordedPass();
            _batcher.BeginRecording(pass, Color.Transparent);
            _batcher.Begin();
            Call(_targets, "DrawWorldLayers", _batcher);
            _batcher.End();
            _batcher.StopRecording();
            _batcher.SubmitRecording(pass);
            Assert.True(pass.SpriteCount > 1);
            Assert.DoesNotContain(world, pass.Textures.Take(pass.SpriteCount));
            Assert.DoesNotContain(light, pass.Textures.Take(pass.SpriteCount));
            var view = _targets.WorldSceneOnScreen;
            Assert.Equal(new Vector3(view.Left, view.Top, 0), pass.Vertices[0].Position0);
            Assert.Equal(new Vector3(view.Right, view.Bottom, 0), pass.Vertices[0].Position3);
            var glyphs = pass.Vertices.Skip(1).Take(pass.SpriteCount - 1).ToArray();
            Assert.InRange((glyphs.Min(v => v.Position0.X) + glyphs.Max(v => v.Position3.X)) / 2, view.Center.X - 4, view.Center.X + 4);
            Assert.InRange((glyphs.Min(v => v.Position0.Y) + glyphs.Max(v => v.Position3.Y)) / 2, view.Center.Y - 4, view.Center.Y + 4);
            Assert.Same(world, _targets.WorldRenderTarget);
            Assert.Same(light, _targets.LightRenderTarget);
            _world.PlayerState.DeathScreenTimer = 0;
            Assert.False(DeathScreen());
            Take();
            Final();
            var restored = new RecordedPass();
            _batcher.BeginRecording(restored, Color.Transparent);
            _batcher.Begin(); Call(_targets, "DrawWorldLayers", _batcher); _batcher.End();
            _batcher.StopRecording(); _batcher.SubmitRecording(restored);
            Assert.Contains(world, restored.Textures.Take(restored.SpriteCount));
            Assert.Equal(_targets.HasLightLayer, restored.Textures.Take(restored.SpriteCount).Contains(light));
        }

        private bool DeathScreen()
        {
            var method = typeof(GameScene).GetMethod("CheckDeathScreen", Members);
            return (bool)method.Invoke(_scene, new object[] { _targets });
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
        public void The_Day_Has_No_Light_Pass()
        {
            Lights();
            Assert.Empty(Take());
        }

        [Fact]
        public void Night_Day_Night_Never_Composites_The_Previous_Light_Image()
        {
            Night(true); Lights(); Take();
            Night(false); Lights(); Take();
            var pass = new RecordedPass();
            _batcher.BeginRecording(pass, Color.Transparent);
            _batcher.Begin(); Call(_targets, "DrawWorldLayers", _batcher); _batcher.End();
            _batcher.StopRecording(); _batcher.SubmitRecording(pass);
            Assert.DoesNotContain(_targets.LightRenderTarget, pass.Textures.Take(pass.SpriteCount));
            Night(true); Lights();
            Assert.Contains("clear Target 0.375,0.375,0.375,1 1 0", Take());
            _batcher.BeginRecording(pass, Color.Transparent);
            _batcher.Begin(); Call(_targets, "DrawWorldLayers", _batcher); _batcher.End();
            _batcher.StopRecording(); _batcher.SubmitRecording(pass);
            Assert.Contains(_targets.LightRenderTarget, pass.Textures.Take(pass.SpriteCount));
            Night(false); Lights();
            _batcher.BeginRecording(pass, Color.Transparent);
            _batcher.Begin(); Call(_targets, "DrawWorldLayers", _batcher); _batcher.End();
            _batcher.StopRecording(); _batcher.SubmitRecording(pass);
            Assert.DoesNotContain(_targets.LightRenderTarget, pass.Textures.Take(pass.SpriteCount));
        }

        private static bool Candidate(RenderTargets targets, GfxDevice device, GfxHost host, bool stencil)
        {
            var method = typeof(RenderTargets).GetMethod("TryBeginWorldCandidate");
            return (bool)method.Invoke(targets, method.GetParameters().Length == 3
                ? new object[] { device, host, stencil } : new object[] { device, host });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Candidate_Stencil_Is_Allocated_Inside_The_Guard(bool retained)
        {
            var api = new FakeSdlGpu();
            using var host = new SdlGpuHost(api, "vulkan", false, false);
            host.PrepareWindow(); host.BindWindow(1);
            var device = host.CreateDevice(1, 800, 600, null);
            using var targets = new RenderTargets { PreserveWorldContents = true };
            targets.EnsureSizes(device, _targets.Geometry);
            var shown = targets.WorldRenderTarget;
            if (retained)
            {
                Assert.True(Candidate(targets, device, host, false));
                targets.EndWorldCandidate(false);
            }
            else targets.ReleasePreservedWorld();
            int depths = 0;
            api.NoMemoryFor = info => info.format == SDL3.SDL.SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D24_UNORM_S8_UINT
                && ++depths == (retained ? 1 : 2);
            Assert.False(Candidate(targets, device, host, true));
            Assert.Same(retained ? shown : null, targets.WorldRenderTarget);
            Assert.Equal(0, targets.WorldCandidateBytes);
            api.NoMemoryFor = _ => false;
            Assert.True(Candidate(targets, device, host, true));
            Assert.Equal(GfxDepthBuffer.DepthStencil, targets.LightRenderTarget.DepthBuffer);
            var candidate = targets.LightRenderTarget;
            targets.EnsureLightStencil(device, false);
            Assert.Same(candidate, targets.LightRenderTarget);
            targets.EndWorldCandidate(true);
        }

        [Fact]
        public void The_Border_Has_No_Depth_While_Ui_And_World_Keep_Theirs()
        {
            var device = new RecordingGfxDevice();
            var targets = new RenderTargets();
            targets.EnsureSizes(device, RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480)));
            targets.InitializeBackground(() => device.CreateTexture(8, 8, GfxFormat.Rgba8));
            SolidColours(device);
            targets.Draw(new UltimaBatcher2D(device));
            Assert.Equal(GfxDepthBuffer.None, targets.BorderRenderTarget.DepthBuffer);
            Assert.Equal(GfxDepthBuffer.DepthStencil, targets.UiRenderTarget.DepthBuffer);
            Assert.Equal(GfxDepthBuffer.DepthStencil, targets.WorldRenderTarget.DepthBuffer);
        }

        [Fact]
        public void Light_Stencil_Changes_Only_With_Occlusion_And_Survives_Normal_Play()
        {
            _targets.EnsureSizes(_gfx, _targets.Geometry);
            Night(true); Lights();
            Assert.Equal(GfxDepthBuffer.None, _targets.LightRenderTarget.DepthBuffer);
            var light = _targets.LightRenderTarget;
            for (int i = 0; i < 4; i++)
            {
                Night((i & 1) == 0);
                _scene.Camera.Zoom = (i & 1) == 0 ? 0.5f : 2.5f;
                _targets.EnsureSizes(_gfx, _targets.Geometry);
                Lights();
                Assert.Same(light, _targets.LightRenderTarget);
            }
            LightOcclusion.OverrideForTests = true;
            Night(true); Lights();
            Assert.True(light.IsDisposed);
            Assert.Equal(GfxDepthBuffer.DepthStencil, _targets.LightRenderTarget.DepthBuffer);
            LightOcclusion.OverrideForTests = false;
            Lights();
            Assert.Equal(GfxDepthBuffer.None, _targets.LightRenderTarget.DepthBuffer);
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
            Same("new target light Color Depth24Stencil8 0 DiscardContents | target light | [clear all] | clear Target, DepthBuffer, Stencil 0.375,0.375,0.375,1 1 0 | target back | [clear all]", Take());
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
            _targets.EnsureLightStencil(_gfx, true);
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

        // The window's new size disposes the targets, the one of the last frame's passes too.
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
            Assert.True(shown.IsDisposed);

            // a host without SDL_GPU still has none to give
            Assert.False(targets.TryBeginWorldCandidate(device, new FnaHost(new FakeFnaHostDevice(), false, false)));
            Assert.Contains("native allocation", targets.LastCandidateError);
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        public void A_Light_Layer_Belongs_To_Its_World_Candidate(bool previous, bool next, bool commit)
        {
            using var host = new SdlGpuHost(new FakeSdlGpu(), "vulkan", false, false);
            host.PrepareWindow(); host.BindWindow(1);
            var device = host.CreateDevice(1, 800, 600, null);
            var targets = new RenderTargets { PreserveWorldContents = true };
            targets.EnsureSizes(device, _targets.Geometry);
            targets.HasLightLayer = previous;
            var light = targets.LightRenderTarget;
            Assert.True(targets.TryBeginWorldCandidate(device, host, true));
            Assert.False(targets.HasLightLayer);
            Assert.Equal(GfxDepthBuffer.DepthStencil, targets.LightRenderTarget.DepthBuffer);
            targets.EnsureLightStencil(device, true);
            targets.HasLightLayer = next;
            var candidate = targets.LightRenderTarget;
            targets.EnsureSizes(device, _targets.Geometry);
            Assert.Same(candidate, targets.LightRenderTarget);
            targets.EndWorldCandidate(commit);
            Assert.Equal(commit ? next : previous, targets.HasLightLayer);
            Assert.Same(commit ? candidate : light, targets.LightRenderTarget);
            Assert.Same(targets.HasLightLayer ? targets.LightRenderTarget : null, targets.LightLayer);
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
