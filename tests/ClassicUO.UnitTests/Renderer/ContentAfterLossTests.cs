// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Animations;
using ClassicUO.Renderer.Arts;
using ClassicUO.Renderer.Gumps;
using ClassicUO.Renderer.Lights;
using ClassicUO.Renderer.Texmaps;
using ClassicUO.UnitTests.Graphics;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    /// <summary>device_recreate: what the owners of ClassicUO.Renderer wrote is there again after a new device. The loss is made up in
    /// <see cref="FakeSdlGpu"/>.</summary>
    [Collection(nameof(DeviceLostStateCollection))] // GpuSuspend is process-wide
    public sealed class ContentAfterLossTests : IDisposable
    {
        private readonly FakeSdlGpu _gpu = new();
        private readonly SdlGpuHost _host;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "cuo-loss-" + Guid.NewGuid().ToString("N"));
        private int _window = 5;
        private long _now = 1000;

        public ContentAfterLossTests()
        {
            GpuSuspend.Exit();
            Directory.CreateDirectory(_dir);
            _host = new SdlGpuHost(_gpu, "vulkan", true, false, _ => { }, (stream, _, _, pixels) => stream.Write(pixels));
            _host.PrepareWindow();
            _host.BindWindow(_window);
            _host.CreateDevice(_window, 64, 32, null);
            _host.EndStart();
        }

        public void Dispose()
        {
            GpuSuspend.Exit();
            SolidColorTextureCache.Initialize(null);
            _host.Dispose();
            Directory.Delete(_dir, true);
        }

        private GfxDevice Device => _host.Gfx;

        private void Lose()
        {
            Device.NoteLoss("made up");
            _gpu.Lost = true;
            GpuSuspend.Enter();
        }

        private void Recreate()
        {
            Assert.True(_host.Recreate(++_window, false, null, null, out string reason), reason);
            GpuSuspend.Exit();
        }

        private static object Field(object owner, string name) =>
            owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);

        private static void Set(object owner, string name, object value) =>
            owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);

        private static GfxTexture Loaded(in SpriteInfo sprite, int width, int height)
        {
            Assert.NotNull(sprite.Texture);
            Assert.False(sprite.Texture.IsDisposed);
            Assert.True(sprite.Texture.HasContent);
            Assert.Equal((width, height), (sprite.UV.Width, sprite.UV.Height));

            return sprite.Texture;
        }

        private UOFileManager Files() => new(default, _dir, null);

        private Light Lights()
        {
            var loader = new LightsLoader(Files());
            Set(loader, "_lights", new[] { new LightEntry { Width = 4, Height = 3 }, new LightEntry { Width = 5, Height = 2 } });
            Set(loader, "_data", Enumerable.Repeat((byte)9, 12).ToArray());

            return new Light(loader, Device);
        }

        private Gump Gumps(out GumpsLoader loader)
        {
            var writer = new RecordStoreWriter(2);

            foreach ((int slot, int width, int height) in new[] { (0, 20, 10), (1, 7, 5) })
            {
                byte[] data = GumpCodec.Encode(GumpCodec.LayoutTexels, Enumerable.Repeat((ushort)0x8123, width * height).ToArray(), width, height);
                int record = writer.Add(data, (uint)data.Length, StoreConst.CodecRaw, (ushort)width, (ushort)height, GumpCodec.LayoutTexels);
                writer.Slots[slot] = new StoreSlot { Record = (uint)record + 1 };
            }

            string path = Path.Combine(_dir, "gumps.bin");
            writer.Write(path, StoreConst.MagicGumps, 0);
            loader = new GumpsLoader(Files());
            loader.LoadStore(path);

            return new Gump(loader, Device);
        }

        // ---- the GPU world ----

        // it refuses this device, so that the other driver has its turn; any other fault of the world means what it does at the start
        [Fact]
        public void NoMemoryForTheWorld_IsNoFailureOfTheWorld()
        {
            Settings before = Settings.GlobalSettings;
            Settings.GlobalSettings = new Settings();

            try
            {
                GameController controller = GameController.CreateForTests(null);
                var pack = (Uo.Render.PackSet)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.PackSet)); // of facet 0
                var host = new WorldHost(_host);
                object world = typeof(GpuWorldRenderer).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)[0].Invoke([host, pack]);
                Set(controller, "_gpuWorld", world);
                Set(controller, "_worldStartWaits", true);
                var again = typeof(GameController).GetMethod("MakeWorldAgain", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate<Func<GfxHost, string>>(controller);

                Assert.Throws<OutOfMemoryException>(() => again(host));
                Assert.Same(world, Field(controller, "_gpuWorld"));
                Assert.True((bool)Field(controller, "_worldStartWaits"));

                Set(controller, "_worldStartWaits", false);
                host.Fault = new InvalidOperationException("a fault");
                Assert.Contains("a fault", again(host));
            }
            finally
            {
                Settings.GlobalSettings = before;
            }
        }

        private sealed class WorldHost : SharedFrameTests.OwnFrames
        {
            public Exception Fault = new OutOfMemoryException();
            public WorldHost(SdlGpuHost host) : base(host) => Gfx = host.Gfx;
            public override IntPtr SdlGpuDevice => throw Fault;
        }

        // ---- the atlases ----

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnAtlas_LosesItsPages(bool openPageOnly)
        {
            using var atlas = new TextureAtlas(Device, 16, 16, GfxFormat.Rgba8);
            var pages = new List<GfxTexture> { atlas.AddSprite(new uint[196], 14, 14, out Rectangle first) };
            if (!openPageOnly) pages.Add(atlas.AddSprite(new uint[196], 14, 14, out _));
            PackSpriteMap.Register(pages[0], new Rectangle(0, 0, 14, 14), 1);
            Assert.False(atlas.ForgetLost());
            Lose();
            Assert.False(atlas.ForgetLost()); // not before there is a device
            Recreate();
            int freed = AtlasPageClock.FreedEpoch;
            Assert.True(atlas.ForgetLost());
            Assert.False(atlas.ForgetLost());

            Assert.All(pages, p => Assert.True(p.IsDisposed));
            Assert.False(PackSpriteMap.TryFind(pages[0], new Rectangle(0, 0, 14, 14), out _, out _));
            Assert.NotEqual(freed, AtlasPageClock.FreedEpoch); // who keeps a texture looks at it
            GfxTexture page = atlas.AddSprite(new uint[196], 14, 14, out Rectangle rect);
            Assert.Equal(first, rect); // the packer began anew
            Assert.True(page.HasContent);
            Assert.Equal(1, atlas.TexturesCount);
        }

        [Fact]
        public void AGump_IsLoadedAgain()
        {
            Gump gumps = Gumps(out GumpsLoader loader);
            using var _ = loader;
            GfxTexture before = Loaded(gumps.GetGump(0), 20, 10);
            Lose();
            Recreate();
            gumps.TickLru(++_now, false);
            Assert.NotSame(before, Loaded(gumps.GetGump(0), 20, 10));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)] // the atlas had no page yet
        public void SpritesFirstSeenDuringTheLoss_AreLoaded_AndHaveTheirSizeAtOnce(bool empty)
        {
            Gump gumps = Gumps(out GumpsLoader loader);
            using var _ = loader;
            if (!empty) gumps.GetGump(0);
            Lose();
            Assert.NotNull(gumps.GetGump(1).Texture); // a control without a texture closes
            Assert.Equal((7, 5), (gumps.GetGump(1).UV.Width, gumps.GetGump(1).UV.Height)); // and controls keep this size
            Assert.Empty(_gpu.AfterLoss);
            Recreate();
            gumps.TickLru(++_now, false);
            Loaded(gumps.GetGump(1), 7, 5);
        }

        [Fact]
        public void ALight_IsLoadedAgain()
        {
            Light lights = Lights();
            Loaded(lights.GetLight(0), 4, 3);
            Lose();
            Assert.Equal((5, 2), (lights.GetLight(1).UV.Width, lights.GetLight(1).UV.Height));
            Recreate();
            lights.TickLru(++_now, false);
            Assert.Same(Loaded(lights.GetLight(0), 4, 3), Loaded(lights.GetLight(1), 5, 2));
        }

        [Fact]
        public void ArtAndTexmaps_ForgetTheirSprites()
        {
            var sprites = new SpriteEntry[0x4000 + 0x10];
            var artLoader = new ArtLoader(Files());
            artLoader.SetTablesForTests(sprites);
            var art = new Art(artLoader, null, Device);
            var texmapLoader = new TexmapsLoader(Files());
            Set(texmapLoader, "_sprites", new SpriteEntry[4]);
            var texmaps = new Texmap(texmapLoader, Device);
            var sprite = new SpriteInfo { UV = new Rectangle(0, 0, 4, 4) };
            sprite.Texture = ((TextureAtlas)Field(art, "_atlas")).AddSprite(new uint[16], 4, 4, out _);
            art.SetResidentForTests(3, sprite.Texture, 4, 4);
            sprite.Texture = ((TextureAtlas)Field(texmaps, "_atlas")).AddSprite(new uint[16], 4, 4, out _);
            ((SpriteInfo[])Field(texmaps, "_spriteInfos"))[2] = sprite;
            Lose();
            Recreate();
            art.TickLru(++_now, false);
            texmaps.TickLru(_now, false);
            Assert.All((SpriteInfo[])Field(art, "_spriteInfos"), s => Assert.Null(s.Texture));
            Assert.All((SpriteInfo[])Field(texmaps, "_spriteInfos"), s => Assert.Null(s.Texture));
            Assert.Equal(0, ((TextureAtlas)Field(art, "_atlas")).TexturesCount);
            Assert.Equal(0, ((TextureAtlas)Field(texmaps, "_atlas")).TexturesCount);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Animations_ForgetTheirDirections(bool lru)
        {
            var loader = new AnimationsLoader(Files());
            var animations = new Animations(loader, Device);
            if (lru) animations.EnableLru(new AtlasLruPolicy(2, 1, 4));
            var cache = new SpriteInfo[1][][][];
            GfxTexture page = ((TextureAtlas)Field(animations, "_atlas")).AddSprite(new uint[16], 4, 4, out _);
            cache[0] = [[[new SpriteInfo { Texture = page }]]];
            Set(animations, "_cache", cache);
            ((Dictionary<uint, long>)Field(animations, "_evictedAt"))[7] = _now;
            animations.Tick(++_now, false);
            Assert.NotNull(cache[0]);
            Lose();
            Recreate();
            animations.Tick(++_now, false);
            Assert.Null(cache[0]);
            Assert.Equal(0, animations.AtlasPages);
            Assert.Empty((Dictionary<uint, long>)Field(animations, "_evictedAt"));
        }

        // with atlas_lru a sprite that was evicted before the loss is no reload that came too soon
        [Fact]
        public void TheEvictionsBeforeTheLoss_AreForgotten()
        {
            Light lights = Lights();
            lights.EnableLru(new AtlasLruPolicy(2, 1, 4));
            lights.GetLight(0);
            lights.Lru.Forgot(0, 4, 3);
            Assert.Equal(1, lights.Lru.RememberedEvictions);
            Lose();
            Recreate();
            lights.TickLru(++_now, false);
            Assert.Equal(0, lights.Lru.RememberedEvictions);
            lights.GetLight(0);
            Assert.Equal(0, lights.Lru.Policy.Reloads);
            Assert.IsType<ClassicUO.Renderer.Animations.AtlasPage>(lights.GetLight(0).Texture.Tag);
        }

        [Fact]
        public void Glyphs_AreRenderedAgain()
        {
            using var glyphs = new FontGlyphAtlas(null, Device);
            GfxTexture page = ((TextureAtlas)Field(glyphs, "_atlas")).AddSprite(new uint[16], 4, 4, out Rectangle rect);
            var entry = new GlyphAtlasEntry { Texture = page, UV = rect };
            ((Dictionary<long, GlyphAtlasEntry>)Field(glyphs, "_cache"))[1] = entry;
            ((Dictionary<(long, uint), GlyphAtlasEntry>)Field(glyphs, "_coloredCache"))[(1, 2)] = entry;
            glyphs.TickLru(++_now, false);
            Assert.Equal((1, 1), (glyphs.CachedGlyphs, glyphs.CachedColoredGlyphs));
            Lose();
            Recreate();
            glyphs.TickLru(++_now, false);
            Assert.Equal((0, 0), (glyphs.CachedGlyphs, glyphs.CachedColoredGlyphs));
            Assert.True(page.IsDisposed); // RenderedText and the recordings ask for it
        }

        // ---- fonts and colours ----

        [Fact]
        public void TheFonts_AreDecodedAgain_AndStayTheSameObjects()
        {
            Fonts.Initialize(Device);
            SpriteFont[] fonts = [Fonts.Regular, Fonts.Bold, Fonts.Map1, Fonts.Map2, Fonts.Map3, Fonts.Map4, Fonts.Map5, Fonts.Map6];
            GfxTexture texture = Fonts.Bold.Texture;
            Fonts.Tick();
            Assert.Same(texture, Fonts.Bold.Texture);
            Lose();
            Fonts.Tick();
            Recreate();
            Fonts.Tick();
            Assert.Equal(fonts, [Fonts.Regular, Fonts.Bold, Fonts.Map1, Fonts.Map2, Fonts.Map3, Fonts.Map4, Fonts.Map5, Fonts.Map6]);
            Assert.All(fonts, f => Assert.True(f.Texture.HasContent && !f.Texture.IsDisposed));
            Assert.True(texture.IsDisposed);
        }

        [Fact]
        public void TheColours_AreWrittenAgain()
        {
            SolidColorTextureCache.Initialize(Device);
            GfxTexture red = SolidColorTextureCache.GetTexture(Color.Red);
            Lose();
            SolidColorTextureCache.Tick();
            Recreate();
            Assert.False(red.HasContent);
            SolidColorTextureCache.Tick();
            Assert.Same(red, SolidColorTextureCache.GetTexture(Color.Red));
            Assert.True(red.HasContent);
        }

        // controls keep the texture they were made with
        [Fact]
        public void AColourFirstSeenDuringTheLoss_IsTheRightOne()
        {
            SolidColorTextureCache.Initialize(Device);
            GfxTexture red = SolidColorTextureCache.GetTexture(Color.Red);
            Lose();
            GfxTexture blue = SolidColorTextureCache.GetTexture(Color.Blue);
            Assert.NotSame(red, blue);
            Assert.Empty(_gpu.AfterLoss);
            Recreate();
            SolidColorTextureCache.Tick();
            Assert.Same(blue, SolidColorTextureCache.GetTexture(Color.Blue));
            Assert.True(blue.HasContent);
        }

        // ---- the batcher and what it recorded ----

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheBatchersOwnData_IsWrittenBeforeItIsUsed(bool instanced)
        {
            using var batcher = new UltimaBatcher2D(Device) { InstancedSprites = instanced };
            var data = (GfxBuffer)Field(batcher, instanced ? "_instanceBuffer" : "_vertexBuffer");
            using var atlas = new TextureAtlas(Device, 16, 16, GfxFormat.Rgba8);
            Draw();
            Lose();
            Recreate();
            Assert.True(atlas.ForgetLost());
            Assert.False(data.HasContent);
            Draw();
            Assert.Empty(_gpu.Errors);

            void Draw()
            {
                GfxTexture page = atlas.AddSprite(new uint[16], 4, 4, out Rectangle rect);
                Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0, 0, 0, 1)));
                batcher.Begin();
                batcher.Draw(page, new Vector2(3, 5), rect, Vector3.UnitZ, 0f);
                batcher.End();
                _host.Present();
                _gpu.Finish();
                Assert.True(data.HasContent);
            }
        }

        [Fact]
        public void ARecordingWithAnAtlasPage_IsNotReplayed()
        {
            using var atlas = new TextureAtlas(Device, 16, 16, GfxFormat.Rgba8);
            var recording = new SpriteFragment { Textures = [atlas.AddSprite(new uint[16], 4, 4, out _)], Count = 1, Valid = true };
            Lose();
            Recreate();
            Assert.True(recording.TexturesAlive());
            atlas.ForgetLost();
            Assert.False(recording.TexturesAlive());
        }

        // Compatibility rebuilds a chunk's mesh that holds a freed page, and with it the buffers of all its parts
        [Fact]
        public void AMesh_IsBuiltAndWrittenAgain()
        {
            using var atlas = new TextureAtlas(Device, 16, 16, GfxFormat.Rgba8);
            GfxTexture page = atlas.AddSprite(new uint[16], 4, 4, out Rectangle rect);
            var mesh = new ClassicUO.Game.Map.ChunkMesh();
            FieldInfo buckets = mesh.GetType().GetField("_landBuckets", BindingFlags.Instance | BindingFlags.NonPublic);
            object tracker = buckets.GetValue(mesh);
            tracker.GetType().GetMethod("Count").Invoke(tracker, [page, 1]);
            buckets.SetValue(mesh, tracker);
            Build(page);
            Lose();
            Recreate();
            Assert.False(mesh.HoldsFreedPage(AtlasPageClock.FreedEpoch));
            atlas.ForgetLost();
            Assert.NotEqual(mesh.AtlasEpoch, AtlasPageClock.FreedEpoch);
            Assert.True(mesh.HoldsFreedPage(AtlasPageClock.FreedEpoch));
            Assert.False(mesh.Land.VertexBuffer.HasContent);
            Build(atlas.AddSprite(new uint[16], 4, 4, out rect));
            Assert.True(mesh.Land.VertexBuffer.HasContent);
            mesh.Land.VertexBuffer.Dispose();

            void Build(GfxTexture texture)
            {
                mesh.Land.EnsureCapacity(1);
                mesh.Land.WriteQuadAt(0, texture, rect, 0, 0, Vector3.UnitZ, 0f);
                mesh.Land.Count = 1;
                mesh.Land.UploadVertexBuffer(Device);
            }
        }

        // ---- the targets ----

        [Theory]
        [InlineData(false)]
        [InlineData(true)] // the loss came while a world candidate was bound
        public void TheTargets_AreMadeAnew(bool candidate)
        {
            using var targets = new RenderTargets();
            var backgrounds = new List<GfxTexture>();
            targets.InitializeBackground(() =>
            {
                backgrounds.Add(Device.CreateTexture(8, 8, GfxFormat.Rgba8));

                return backgrounds[^1];
            });
            RenderGeometry geometry = RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480));
            targets.EnsureSizes(Device, geometry);
            GfxTarget ui = targets.UiRenderTarget, cache = targets.UiCacheRenderTarget, world = targets.WorldRenderTarget, light = targets.LightRenderTarget;
            targets.HasCompleteWorld = true;
            if (candidate) Assert.True(targets.TryBeginWorldCandidate(Device, _host));
            Lose();
            (int uiVersion, int worldVersion) = (targets.UiTargetsVersion, targets.WorldTargetsVersion);
            targets.EnsureSizes(Device, geometry);
            Assert.Equal(uiVersion, targets.UiTargetsVersion);
            Recreate();
            targets.EnsureSizes(Device, geometry);

            Assert.All([ui, cache, world, light, backgrounds[0]], t => Assert.True(t.IsDisposed));
            Assert.All([targets.UiRenderTarget, targets.UiCacheRenderTarget, targets.WorldRenderTarget, targets.LightRenderTarget], t => Assert.False(t.IsDisposed));
            Assert.False(targets.HasCompleteWorld);
            Assert.NotEqual(uiVersion, targets.UiTargetsVersion); // the UI cache and the border go by it
            Assert.NotEqual(worldVersion, targets.WorldTargetsVersion);
            Assert.Equal(0, targets.WorldCandidateBytes);
            Assert.Equal(2, backgrounds.Count);
            ui = targets.UiRenderTarget;
            targets.EnsureSizes(Device, geometry);
            Assert.Same(ui, targets.UiRenderTarget);
            Assert.Equal(2, backgrounds.Count);
        }
    }
}
