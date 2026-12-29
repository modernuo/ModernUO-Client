// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.Host;
using ClassicUO.Network;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using static SDL3.SDL;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    /// <summary>device_recreate: what the owners in the client wrote is there again after a new device. The loss is made up in
    /// <see cref="FakeSdlGpu"/>; <see cref="ContentAfterLossTests"/> has the owners of ClassicUO.Renderer.</summary>
    [Collection(nameof(DeviceLostStateCollection))]
    public sealed class ClientContentAfterLossTests : IDisposable
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const ushort Pic = 5, SmallMap = 5010;

        private readonly Settings _oldSettings = Settings.GlobalSettings;
        private readonly NetClient _oldSocket = NetClient.Socket;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "cuo-client-loss-" + Guid.NewGuid().ToString("N"));
        private readonly FakeSdlGpu _gpu = new();
        private readonly SdlGpuHost _host;
        private readonly GameSeam _seam;
        private readonly UltimaBatcher2D _batcher;
        private int _window = 5;

        public ClientContentAfterLossTests()
        {
            GpuSuspend.Exit();
            Settings.GlobalSettings = new Settings();
            Directory.CreateDirectory(_dir);
            _host = new SdlGpuHost(_gpu, "vulkan", true, false, _ => { }, (stream, _, _, pixels) => stream.Write(pixels));
            _host.PrepareWindow();
            _host.BindWindow(_window);
            _host.CreateDevice(_window, 64, 32, null);
            _host.EndStart();
            _batcher = new UltimaBatcher2D(Device);
            var socket = new NetClient(); // never connected; the world map asks it for the guild
            socket.Load(PacketPipe.Version, 0);
            Set(typeof(NetClient), "Socket", socket);
            _seam = new GameSeam(mapBlocks: 16);
            Set(_seam.Game, "Gfx", Device);
            Set(_seam.Game, "GraphicsHost", _host);
            Set(_seam.Game, "_uoSpriteBatch", _batcher);
        }

        public void Dispose()
        {
            GpuSuspend.Exit();
            _seam.Game.UO.FileManager.Gumps.Dispose();
            _seam.Game.UO.FileManager.MultiMaps.Dispose();
            _seam.Dispose();
            SolidColorTextureCache.Initialize(null);
            _host.Dispose();
            Set(typeof(NetClient), "Socket", _oldSocket);
            Settings.GlobalSettings = _oldSettings;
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

        private void LoseAndRecreate()
        {
            Lose();
            Recreate();
        }

        private static MemberInfo Member(Type type, string name) =>
            type == null ? throw new MissingMemberException(name) : (MemberInfo)type.GetField(name, Any) ?? type.GetProperty(name, Any) ?? Member(type.BaseType, name);

        private static object Get(object of, string name) => Member(of as Type ?? of.GetType(), name) is FieldInfo f ? f.GetValue(of is Type ? null : of) : ((PropertyInfo)Member(of as Type ?? of.GetType(), name)).GetValue(of is Type ? null : of);

        private static void Set(object of, string name, object value)
        {
            object on = of is Type ? null : of;
            if (Member(of as Type ?? of.GetType(), name) is FieldInfo f) f.SetValue(on, value);
            else ((PropertyInfo)Member(of as Type ?? of.GetType(), name)).SetValue(on, value);
        }

        private static object Call(object of, string name, params object[] with) =>
            of.GetType().GetMethod(name, Any).Invoke(of, BindingFlags.DoNotWrapExceptions, null, with, null);

        // a store with these gumps, each of one colour
        private void Gumps(params (int Id, int Width, int Height)[] gumps)
        {
            var writer = new RecordStoreWriter(gumps.Max(g => g.Id) + 1);

            foreach ((int id, int width, int height) in gumps)
            {
                byte[] data = GumpCodec.Encode(GumpCodec.LayoutTexels, Enumerable.Repeat((ushort)0x8421, width * height).ToArray(), width, height);
                writer.Slots[id] = new StoreSlot { Record = (uint)writer.Add(data, (uint)data.Length, StoreConst.CodecRaw, (ushort)width, (ushort)height, GumpCodec.LayoutTexels) + 1 };
            }

            string path = Path.Combine(_dir, "gumps.bin");
            writer.Write(path, StoreConst.MagicGumps, 0);
            GumpsLoader loader = _seam.Game.UO.FileManager.Gumps;
            loader.LoadStore(path);
            _seam.Game.UO.SetRendererForTests(new ClassicUO.Renderer.Gumps.Gump(loader, Device));
        }

        private World InGame()
        {
            World world = _seam.Game.UO.World ?? new World();
            Set(_seam.Game.UO, "World", world);
            world.WarmupDone = true;
            Chunk(world);
            world.CreatePlayer(1, new List<SkillEntry>());
            world.MapIndex = 0;

            return world;
        }

        private void Chunk(World world) => Set(_seam.Game.UO, "Texmaps", new ClassicUO.Renderer.Texmaps.Texmap(_seam.Game.UO.FileManager.Texmaps, null));

        private void Draws(Action draw)
        {
            Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero));
            _batcher.Begin();
            draw();
            _batcher.End();
        }

        // ---- tables and single pictures ----

        [Fact]
        public void TheHueAndLightTables_AreWrittenAgain()
        {
            GfxTexture hues = Device.CreateTexture(512, 1024, GfxFormat.Rgba8), lights = Device.CreateTexture(32, 63, GfxFormat.Rgba8);
            _batcher.SetHueTables(hues, lights);
            Set(_seam.Game.UO.FileManager.Hues, "_lut", new uint[16]);
            _seam.Game.UO.TickHueTables(Device, _batcher);
            Assert.False(hues.HasContent); // Load has written them
            Lose();
            _seam.Game.UO.TickHueTables(Device, _batcher);
            Recreate();
            int uploads = TextureUploads.Epoch;
            _seam.Game.UO.TickHueTables(Device, _batcher);
            Assert.True(hues.HasContent && lights.HasContent);
            Assert.Equal((hues, lights), (_batcher.HueTable, _batcher.LightTable));
            Assert.Equal(uploads + 2, TextureUploads.Epoch); // the recorded UI goes by it
            _seam.Game.UO.TickHueTables(Device, _batcher);
            Assert.Equal(uploads + 2, TextureUploads.Epoch);
        }

        [Fact]
        public void TheAura_IsMadeAgain()
        {
            GfxTexture white = Device.CreateTexture(1, 1, GfxFormat.Rgba8);
            _batcher.SetHueTables(white, white);
            var aura = new Aura(4);
            MadeAgain(() =>
            {
                Draws(() => aura.Draw(_batcher, 0, 0, 0, 0f));

                return (GfxTexture)Get(aura, "_texture");
            });
        }

        [Fact]
        public void TheOptionsLogo_IsMadeAgain() => MadeAgain(() => (GfxTexture)typeof(OptionsGump).GetProperty("LogoTexture", Any).GetValue(RuntimeHelpers.GetUninitializedObject(typeof(OptionsGump))));

        [Fact]
        public void TheMapsLabelSheet_IsMadeAgain() => MadeAgain(() => WorldMapLabelSheet.GetTexture(Device));

        private void MadeAgain(Func<GfxTexture> look)
        {
            GfxTexture first = look();
            Assert.Same(first, look());
            LoseAndRecreate();
            GfxTexture second = look();
            Assert.True(second.HasContent);
            Assert.False(second.IsDisposed);
            Assert.Same(second, look());
        }

        // ---- the world ----

        [Fact]
        public void TheLandSurface_IsPreparedAgain()
        {
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            using var targets = new RenderTargets();
            targets.EnsureSizes(Device, RenderGeometry.Compute(800, 600, 800, 600, 1f, new Rectangle(80, 60, 640, 480)));
            Prepare();
            var first = (GfxTarget)Get(scene, "_landSurface");
            Assert.NotNull(first);
            Prepare();
            Assert.Same(first, Get(scene, "_landSurface"));
            Set(scene, "_landAllocationFailure", "of the earlier device");
            LoseAndRecreate();
            Prepare(); // the world's target is the same object, so that its change is not what does it
            Assert.True(first.IsDisposed);
            Assert.False(((GfxTarget)Get(scene, "_landSurface")).IsDisposed);
            Assert.Null(Get(scene, "_landAllocationFailure"));

            void Prepare() => Call(scene, "PrepareLandClip", targets, _batcher, true, false, true, null);
        }

        [Fact]
        public void TheBakedLights_AreForgotten()
        {
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            var shelf = new LightBakeShelf(64, 64);
            Set(scene, "_lkShelf", shelf);
            Set(scene, "_lkBaked", new bool[4]);
            GfxTarget target = Device.CreateTarget(64, 64, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            Assert.True((bool)Call(scene, "EnsureAtlas", Device));
            var atlas = (GfxTarget)Get(scene, "_lkAtlas");
            Pass();
            Assert.Same(atlas, Get(scene, "_lkAtlas"));
            int generation = shelf.Generation;
            LoseAndRecreate();
            Pass();
            Assert.True(atlas.IsDisposed);
            Assert.NotEqual(generation, shelf.Generation); // no light finds its bake
            generation = shelf.Generation;
            Pass();
            Assert.Equal(generation, shelf.Generation);

            void Pass() => Call(scene, "ForgetLostBakes", Device);
        }

        [Fact]
        public void TheItemInstances_AreUploadedAgain()
        {
            using var mesh = new LegacyItemCache();
            Set(mesh, "Valid", true);
            Set(mesh, "Dirty", false);
            mesh.Reserve(16, 1);
            Set(mesh, "InstanceCount", 1);
            Assert.True(mesh.EnsureBuffer(Device));
            GfxBuffer first = mesh.Buffer;
            Assert.True(mesh.EnsureBuffer(Device));
            Assert.Same(first, mesh.Buffer);
            LoseAndRecreate();
            Assert.True(mesh.EnsureBuffer(Device));
            Assert.True(first.IsDisposed);
            Assert.True(mesh.Buffer.HasContent);
        }

        // ---- gumps ----

        [Fact]
        public void ControlsSizedDuringTheLoss_GetTheirSize()
        {
            Gumps((Pic, 20, 10), (Pic + 1, 7, 5));
            Lose();
            var pic = new GumpPic(0, 0, Pic, 0);
            var button = new Button(1, Pic + 1, Pic + 1);
            var tiled = new GumpPicTiled(Pic);
            Assert.Equal((20, 10, 7, 5, 20, 10), (pic.Width, pic.Height, button.Width, button.Height, tiled.Width, tiled.Height));
            Recreate();
            _seam.Game.UO.Gumps.TickLru(1000, false);
            ref readonly SpriteInfo sprite = ref _seam.Game.UO.Gumps.GetGump(Pic);
            Assert.True(sprite.Texture.HasContent);
            Assert.Equal((20, 10), (sprite.UV.Width, sprite.UV.Height));
        }

        [Fact]
        public void TheMinimap_IsDrawnAgain()
        {
            Gumps((SmallMap, 64, 64));
            var gump = new MiniMapGump(InGame());
            gump.Update();
            Assert.Equal(0, Get(gump, "_lastMap"));
            int still = Uploads();
            LoseAndRecreate(); // in one update, so that the gump never sees the loss
            _seam.Game.UO.Gumps.TickLru(1000, false);
            _seam.Game.UO.Gumps.GetGump(SmallMap);
            Assert.Equal((0, 1), (still, Uploads()));
            Assert.Equal(0, Uploads());

            int Uploads()
            {
                int before = TextureUploads.Epoch;
                gump.Update();

                return TextureUploads.Epoch - before;
            }
        }

        // 0x90, with the picture of a store of the test
        private MapGump PacketMap(World world)
        {
            var images = _seam.Game.UO.FileManager.MultiMaps;
            var facet = new MemoryStream();
            var to = new BinaryWriter(facet);
            to.Write((short)60);
            to.Write((short)40);

            for (int y = 0; y < 40; y++)
            {
                to.Write(3);
                to.Write((byte)60);
                to.Write((ushort)0x7C1F);
            }

            var writer = new RecordStoreWriter(2);
            writer.Slots[0] = new StoreSlot { Record = (uint)writer.Add([1, 0, 0, 0, 1, 0, 0, 0, 0x81], 9, StoreConst.CodecRaw, 0, 0) + 1 }; // no facet is read without it
            writer.Slots[1] = new StoreSlot { Record = (uint)writer.Add(facet.ToArray(), (uint)facet.Length, StoreConst.CodecRaw, 0, 0) + 1 };
            string path = Path.Combine(_dir, "maps.bin");
            writer.Write(path, MiscConst.MagicMultiMap, 0);
            Set(images, "_store", MiscConst.OpenMultiMapStore(path));
            Set(_seam.Game.UO, "MultiMaps", new ClassicUO.Renderer.MultiMaps.MultiMap(images, Device));

            return GumpFactory.OpenMap(world, 1, 0, 60, 40, 0, 0, 0, 60, 40);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMapOfThePacket_IsLoadedAgain(bool openedDuringTheLoss)
        {
            World world = InGame();
            if (openedDuringTheLoss) Lose();
            MapGump gump = PacketMap(world);
            var first = (GfxTexture)Get(gump, "_mapTexture");
            Assert.Equal(openedDuringTheLoss, first == null);
            gump.Update();
            if (!openedDuringTheLoss) Lose();
            gump.Update();
            Assert.Same(first, Get(gump, "_mapTexture"));
            int width = gump.Width; // of all of the gump, after the layout
            Recreate();
            gump.Update();
            var second = (GfxTexture)Get(gump, "_mapTexture");
            Assert.True(second.HasContent);
            if (!openedDuringTheLoss) Assert.Equal((true, width), (first.IsDisposed, gump.Width));
            gump.Update();
            Assert.Same(second, Get(gump, "_mapTexture"));
        }

        // UIManager takes a closed gump off its list after one more Update
        [Fact]
        public void AClosedMapOfThePacket_LoadsNothing()
        {
            MapGump gump = PacketMap(InGame());
            LoseAndRecreate();
            gump.Dispose();
            int textures = Device.LiveTextures.Count;
            gump.Update();
            Assert.Equal(textures, Device.LiveTextures.Count);
        }

        // the icon of a file of the test, and a second file of the same name, which is never used
        private static void WithIcon(Action<string> use)
        {
            var icons = (string)Get(typeof(WorldMapGump), "_mapIconsPath");
            Directory.CreateDirectory(icons);
            Directory.CreateDirectory(Path.Combine(icons, "..", "MapFiles"));
            string name = "loss" + Guid.NewGuid().ToString("N"), icon = Path.Combine(icons, name + ".png"), second = Path.Combine(icons, name + ".jpg");
            using (FileStream file = File.Create(icon)) ClassicUO.Graphics.Images.SavePng(file, 3, 2, new byte[24]);
            using (FileStream file = File.Create(second)) ClassicUO.Graphics.Images.SavePng(file, 5, 5, new byte[100]);

            try
            {
                use(name);
            }
            finally
            {
                File.Delete(icon);
                File.Delete(second);
                WorldMapGump._markerIcons.Remove(name);
            }
        }

        private static object Loads(WorldMapGump gump) => Get(Get(gump, "_mapImages"), "_latest");

        [Fact]
        public void TheWorldMap_LoadsItsMapAndItsIconsAgain()
        {
            World world = InGame();
            WithIcon(name =>
            {
                var gump = new WorldMapGump(world);
                GfxTexture texture = WorldMapGump._markerIcons[name];
                Assert.True(texture.HasContent);
                (object tiles, object loads) = (Get(gump, "_tiles"), Loads(gump));
                gump.Update();
                Assert.Equal((tiles, loads), (Get(gump, "_tiles"), Loads(gump)));
                LoseAndRecreate();
                gump.Update();
                Assert.NotEqual((tiles, loads), (Get(gump, "_tiles"), Loads(gump))); // another store, or another load
                if (tiles != null) Assert.NotSame(tiles, Get(gump, "_tiles"));
                Assert.Same(texture, WorldMapGump._markerIcons[name]); // markers and other gumps keep it
                Assert.True(texture.HasContent && !texture.IsDisposed);
                gump.Dispose();
            });
        }

        [Fact]
        public void TheMarkersManager_WritesTheIconsAgain_WithoutAWorldMap()
        {
            World world = InGame();
            WithIcon(name =>
            {
                new WorldMapGump(world).Dispose();
                GfxTexture texture = WorldMapGump._markerIcons[name];
                var manager = new MarkersManagerGump(world);
                LoseAndRecreate();
                Assert.False(texture.HasContent);
                manager.Update();
                Assert.True(texture.HasContent);
                int uploads = TextureUploads.Epoch;
                manager.Update();
                Assert.Equal(uploads, TextureUploads.Epoch);

                // lost again before its Update: it waits
                LoseAndRecreate();
                Lose();
                long skipped = GpuSuspend.SkippedUploads;
                manager.Update();
                Assert.Equal(skipped, GpuSuspend.SkippedUploads);
                Recreate();
                manager.Update();
                Assert.True(texture.HasContent);
                manager.Dispose();
            });
        }

        // the user's markers of the test in place of those that are there
        private static void WithUserMarkers(string markers, Action<string> use)
        {
            var path = (string)Get(typeof(WorldMapGump), "UserMarkersFilePath");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] before = File.Exists(path) ? File.ReadAllBytes(path) : null;
            File.WriteAllText(path, markers);

            try
            {
                use(path);
            }
            finally
            {
                if (before == null) File.Delete(path);
                else File.WriteAllBytes(path, before);
                WorldMapGump._markerFiles.Clear();
            }
        }

        // a change in the manager before the loss, and one on the map after it: both are in the file
        [Fact]
        public void TheMarkers_StayTheSameLists_AndEveryChangeIsSaved()
        {
            World world = InGame();
            WithUserMarkers("10,20,0,Removed,,red,4\n30,40,0,Kept,,blue,4\n", path =>
            {
                var gump = new WorldMapGump(world);
                var manager = new MarkersManagerGump(world);
                Call(manager, "MarkerRemoveEventHandler", WorldMapGump._markerFiles[0].Markers[0], null);
                WorldMapGump.WMapMarkerFile[] files = WorldMapGump._markerFiles.ToArray();
                List<WorldMapGump.WMapMarker>[] lists = files.Select(f => f.Markers).ToArray();
                LoseAndRecreate();
                gump.Update();
                manager.Update();
                Assert.Equal(files, WorldMapGump._markerFiles);
                Assert.All(lists.Zip(files), pair => Assert.Same(pair.First, pair.Second.Markers));
                Call(gump, "SaveMakerOnPlayer", "Added");
                manager.Dispose();
                Assert.Equal(new[] { "Kept", "Added" }, File.ReadAllLines(path).Select(line => line.Split(',')[3]));
                Assert.Equal(new[] { "Kept", "Added" }, files[0].Markers.Select(m => m.Name));
                gump.Dispose();
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MarkersReadDuringTheLoss_GetTheirIcons(bool managerFirst)
        {
            World world = InGame();
            WithIcon(name => WithUserMarkers($"10,20,0,Marker,{name},red,4\n30,40,0,Plain,,red,4\n", _ =>
            {
                Set(typeof(WorldMapGump), "_iconLosses", Device.Losses); // of the process, and another test's device was lost too
                Lose();
                var gump = new WorldMapGump(world);
                List<WorldMapGump.WMapMarker> markers = WorldMapGump._markerFiles[0].Markers;
                markers.Add(new WorldMapGump.WMapMarker { Name = "Without an icon's name" });
                var manager = new MarkersManagerGump(world);
                Assert.Null(markers[0].MarkerIcon);
                Recreate();
                if (managerFirst) manager.Update();
                gump.Update();
                Assert.Same(markers, WorldMapGump._markerFiles[0].Markers);
                Assert.Same(WorldMapGump._markerIcons[name], markers[0].MarkerIcon);
                Assert.True(markers[0].MarkerIcon.HasContent);
                Assert.Null(markers[1].MarkerIcon);
                Assert.Null(markers[2].MarkerIcon);
                manager.Dispose();
                gump.Dispose();
            }));
        }

        // an image of the earlier device waits, and the player is on another map by now
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AWaitingImageOfTheWorldMap_IsNotTaken(bool sameFormats)
        {
            bool before = WorldMapImage.Use16Bit;
            WorldMapImage.ChooseFormat(Device);
            Assert.True(WorldMapImage.Use16Bit);
            Settings.GlobalSettings.WorldMapTiles = false;

            try
            {
                var gump = new WorldMapGump(InGame());
                Assert.True(SpinWait.SpinUntil(() => (bool)Get(Get(gump, "_mapImages"), "HasPending"), 30_000));
                if (!sameFormats) _gpu.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G5R5A1_UNORM);
                LoseAndRecreate();
                WorldMapImage.ChooseFormat(Device);
                Set(gump, "_map", new ClassicUO.Game.Map.FacetView(1));
                var loads = (int)Loads(gump);
                int textures = Made();
                gump.Update();
                Assert.Equal(loads + 1, (int)Loads(gump));
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    gump.Update();

                    return Texture(gump) != null;
                }, 30_000));
                Assert.Equal(sameFormats ? GfxFormat.Bgra5551 : GfxFormat.Rgba8, Texture(gump).Format);
                Assert.Equal(sameFormats ? 1 : 0, Made() - textures);
                gump.Dispose();
            }
            finally
            {
                WorldMapImage.Use16Bit = before;
            }

            static GfxTexture Texture(WorldMapGump gump) => (GfxTexture)Get(Get(gump, "_mapTexture"), "Texture");
            int Made() => _gpu.Calls.Count(c => c.StartsWith("create:") && c.Contains("B5G5R5A1"));
        }

        // ---- the first picture ----

        // The client's own drawing in Compatibility, over an empty map. Whether a frame is black, and whether the world is in it, is
        // read off the passes on the window.
        private sealed class FirstPicture : IDisposable
        {
            private const ushort Body = 0x190;
            private readonly ClientContentAfterLossTests _test;
            private readonly GameController _game;
            private readonly SpriteInfo[] _direction = new SpriteInfo[1];
            private readonly uint _ticks = Time.Ticks;
            private readonly object _setupError = Get(typeof(GpuDeviceLost), "_worldSetupError");
            public readonly World World;
            public readonly RenderTargets Targets = new();

            public FirstPicture(ClientContentAfterLossTests test, bool landReady = false)
            {
                (_test, _game) = (test, test._seam.Game);
                // EndFrame ends the process for a loss or a failed setup that another test left there
                GpuDeviceLost.ResetForTests();
                Set(typeof(GpuDeviceLost), "_worldSetupError", null);
                SDL_ClearError();
                Settings.GlobalSettings.LandReady = landReady;
                Settings.GlobalSettings.WorldRenderer = "legacy";
                World = test.InGame();
                World.Writer.MoveMobile(World.Player, 40, 40, 0);
                Animations();
                World.Writer.UpsertWorldItem(0x4000_0001, 0x2006, 0, Body, 42, 40, 0, Direction.North, 0, Flags.None, 0, out _, out var placement);
                World.Writer.PlaceWorldItem(placement);
                GfxTexture any = Device.CreateTexture(8, 8, GfxFormat.Rgba8);
                test._batcher.SetHueTables(any, any);
                SolidColorTextureCache.Initialize(Device);
                Targets.InitializeBackground(() => Device.CreateTexture(8, 8, GfxFormat.Rgba8));
                var scene = new GameScene(World);
                scene.Camera.Bounds = new Rectangle(80, 60, 640, 480);
                Set(scene, "<IsLoaded>k__BackingField", true);
                Set(scene, "_healthLinesManager", new HealthLinesManager(World));
                Set(_game, "_renderTargets", Targets);
                Set(_game, "_uiCache", new GameController.UiCacheState());
                Set(_game, "_worldShots", new List<(string, string)>());
                _game.SetGeometryForTests(RenderGeometry.Compute(800, 600, 800, 600, 1f, scene.Camera.Bounds));
                _host.Resize(800, 600);
                _game.SetSceneForTests(scene);
            }

            private SdlGpuHost _host => _test._host;
            private GfxDevice Device => _test.Device;

            public void Dispose()
            {
                _game.SetSceneForTests(null);
                Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default); // the current target cannot be disposed
                Targets.Dispose();
                Time.Ticks = _ticks;
                Set(typeof(GpuDeviceLost), "_worldSetupError", _setupError);
            }

            // one frame of one picture for each action and direction of the body
            private void Animations()
            {
                var bodies = new AnimBodyEntry[1024];

                foreach (ref AnimBodyEntry body in bodies.AsSpan())
                {
                    body.AliasBody = body.CorpseBody = AnimConst.NoBody;
                }

                bodies[Body].Type = AnimType.Human;
                bodies[Body].ActionCount = 35;
                var directions = new AnimDirEntry[35 * AnimConst.Directions];
                Array.Fill(directions, new AnimDirEntry { FrameCount = 1 });
                AnimationsLoader loader = _game.UO.FileManager.Animations;
                loader.SetTablesForTests(bodies, directions, [new AnimFrameEntry { Sprite = new SpriteEntry { OrigW = 20, OrigH = 30, W = 20, H = 30 } }]);
                var animations = new ClassicUO.Renderer.Animations.Animations(loader, Device);
                _direction[0].UV = new Rectangle(0, 0, 20, 30);
                var frames = (SpriteInfo[][][][])Get(animations, "_cache");
                frames[Body] = new SpriteInfo[AnimationsLoader.MAX_ACTIONS][][];

                for (int i = 0; i < AnimationsLoader.MAX_ACTIONS; i++)
                {
                    frames[Body][i] = [_direction, _direction, _direction, _direction, _direction];
                }

                Set(_game.UO, "Animations", animations);
            }

            // the frames of the corpse, and of the player, wait for a worker as after Animations.LoadDirection
            public bool Decoding
            {
                set
                {
                    var waiting = (HashSet<SpriteInfo[]>)Get(_game.UO.Animations, "_pendingSprites");
                    if (value) waiting.Add(_direction);
                    else waiting.Remove(_direction);
                    _direction[0].Texture = value ? null : Device.CreateTexture(20, 30, GfxFormat.Rgba8);
                }
            }

            public void LoadChunks()
            {
                // a chunk is loaded for as long as the draws ask for it
                for (int i = 0; i < 200 && (i == 0 || World.Map.DrawPending != 0); i++)
                {
                    World.Map.UpdateLoading(World.Player.X, World.Player.Y);
                    Frame();
                }

                Assert.Equal(0, World.Map.DrawPending);
            }

            public void WaitForChunks()
            {
                foreach (ClassicUO.Game.Map.Chunk chunk in ((ClassicUO.Game.Map.Chunk[])Get(World.Map, "_terrainChunks")).Where(c => c != null))
                {
                    chunk.ArtPending = true;
                }
            }

            /// <summary>As after a new device that was accepted so long ago that this is left of the five seconds.</summary>
            public void Await(long left)
            {
                long now = (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency));
                Set(_game, "_firstPictureWaits", true);
                if (typeof(GameController).GetField("_firstPictureUntil", Any) != null) Set(_game, "_firstPictureUntil", now + left);
                else Set(_game, "_firstPictureSince", now + left - 5000);
            }

            /// <returns>"black", "world", "faded" for a world under black of any strength, or "no world" for one that has all but
            /// the world.</returns>
            public string Frame()
            {
                _test._gpu.Calls.Clear();
                ((IHostedGame)_game).Draw(default);

                return EndFrame();
            }

            private string EndFrame()
            {
                string world = Name(_host.SdlGpuTextureOf(Targets.WorldRenderTarget));
                string cover = Name((IntPtr)Get(SolidColorTextureCache.GetTexture(Color.Black), "Handle"));
                ((IHostedGame)_game).EndFrame();
                Assert.Empty(_test._gpu.Errors);
                List<string> last = _test._gpu.Calls.Skip(_test._gpu.Calls.FindLastIndex(c => c.StartsWith("pass:"))).ToList();

                if (!last.Any(c => c.StartsWith("draw"))) return "black";

                int drawn = last.FindIndex(c => Uses(c, world));

                return drawn < 0 ? "no world" : last.FindIndex(drawn, c => Uses(c, cover)) < 0 ? "world" : "faded";
            }

            private static bool Uses(string call, string texture) => call.StartsWith("textures") && call.Split(' ', ':').Contains(texture);
            private string Name(IntPtr texture) => (string)Get(((System.Collections.IDictionary)Get(_test._gpu, "_objects"))[texture], "Name");

            /// <summary>The GPU renderer cannot draw on the fake device: a frame of it as GameScene.Draw settles and publishes it, with
            /// the scene's own gate, and then the composite as in GameController.Draw.</summary>
            public string GpuFrame(double now, bool ready)
            {
                WorldSettleGate settle = ((GameScene)_game.Scene).Settle;
                Targets.WorldFade = 1f;
                Targets.EnsureSizes(Device, _game.Geometry);
                bool hold = settle.Begin(now, this, 0, 0, 0, _settled == Targets.WorldRenderTarget);
                _settled = Targets.WorldRenderTarget;
                settle.End(ready);
                Targets.WorldFade = settle.Fade;

                if (!hold)
                {
                    Device.BeginPass(_settled, GfxLoad.Clear, GfxLoad.Clear, default);
                    Targets.HasCompleteWorld = ready;
                    Targets.WorldDrawn = true;
                    Targets.WorldLoading = false;
                }

                _test._gpu.Calls.Clear();
                bool black = (bool)Get(_game, "_firstPictureWaits") && (bool)typeof(GameController).GetMethod("HoldFirstPicture", Any).Invoke(_game, null);
                Targets.Draw(_test._batcher);
                if (black) Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0, 0, 0, 1)));

                return EndFrame();
            }

            private GfxTarget _settled;

            public void Die()
            {
                Set(_game.UO, "<FontGlyphAtlas>k__BackingField", new FontGlyphAtlas(_game.UO.FileManager.Fonts, Device)); // for "You are dead."
                ProfileManager.CurrentProfile.EnableDeathScreen = true;
                World.Player.IsDead = true;
                World.PlayerState.DeathScreenTimer = Time.Ticks + 1500;
            }

            public void AssertDeathGlyphs()
            {
                var pass = new RecordedPass();
                _test._batcher.BeginRecording(pass, Color.Transparent);
                _test._batcher.Begin();
                Targets.WorldCover(_test._batcher, Targets.WorldSceneOnScreen);
                _test._batcher.End();
                _test._batcher.StopRecording(); _test._batcher.SubmitRecording(pass);
                Assert.True(pass.SpriteCount > 1);
                Assert.Contains(pass.Textures.Take(pass.SpriteCount), t => t != SolidColorTextureCache.GetTexture(Color.Black));
                Assert.All(pass.Vertices.Take(pass.SpriteCount), v => Assert.True(v.Position3.X > v.Position0.X && v.Position3.Y > v.Position0.Y));
                bool visible = false;
                for (int i = 0; i < pass.SpriteCount; i++)
                {
                    var texture = pass.Textures[i];
                    var resource = ((System.Collections.IDictionary)Get(_test._gpu, "_objects"))[(IntPtr)Get(texture, "Handle")];
                    var pixels = (byte[])Get(Get(resource, "Active"), "Data");
                    var v = pass.Vertices[i];
                    Assert.True(v.Hue0.Z > 0);
                    int x0 = (int)(v.TextureCoordinate0.X * texture.Width), y0 = (int)(v.TextureCoordinate0.Y * texture.Height);
                    int x1 = (int)(v.TextureCoordinate3.X * texture.Width), y1 = (int)(v.TextureCoordinate3.Y * texture.Height);
                    for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        int at = (y * texture.Width + x) * 4;
                        visible |= pixels[at + 3] > 0 && (pixels[at] | pixels[at + 1] | pixels[at + 2]) != 0;
                    }
                }
                Assert.True(visible, "The caption must sample nontransparent glyph pixels above black.");
            }
        }

        // the map is there and only the frames of a corpse are not yet: no look of a mobile tells of it
        [Fact]
        public void TheFirstPicture_WaitsForAllThatTheWorldAskedFor()
        {
            using var picture = new FirstPicture(this);
            picture.Decoding = true;
            picture.Await(5000);
            Assert.Equal("black", picture.Frame()); // no chunk
            picture.LoadChunks();
            Assert.Equal("black", picture.Frame());
            Assert.Equal("black", picture.Frame()); // also when nothing has moved since
            picture.Decoding = false;
            Assert.Equal("world", picture.Frame());
            picture.Decoding = true;
            Assert.Equal("world", picture.Frame()); // only the first
        }

        // a minimised window shows nothing either, which is no failure of the present
        [Theory]
        [InlineData("NoTexture")]
        [InlineData("Minimised")]
        [InlineData("FailSwapchain")]
        public void ACompleteFrameThatWasNotShown_IsNotTheFirstPicture(string without)
        {
            using var picture = new FirstPicture(this);
            picture.LoadChunks();
            picture.Decoding = false;
            picture.Await(5000);
            Set(_gpu, without, true);
            picture.Frame();
            Assert.True(picture.Targets.HasCompleteWorld);
            Set(_gpu, without, false);
            picture.Decoding = true;
            Assert.Equal("black", picture.Frame());
            picture.Decoding = false;
            Assert.Equal("world", picture.Frame());
            picture.Decoding = true;
            Assert.Equal("world", picture.Frame());
        }

        [Fact]
        public void AfterFiveSeconds_WhatThereIsIsShown()
        {
            using var picture = new FirstPicture(this);
            picture.LoadChunks();
            picture.Decoding = true;
            picture.Await(5000);
            Assert.Equal("black", picture.Frame());
            picture.Await(0);
            Assert.Equal("world", picture.Frame());
        }

        // land_ready keeps an earlier pair for chunks that are not there, and shows none that is not complete
        [Fact]
        public void AfterFiveSeconds_LandReadyHoldsNothingBack()
        {
            using var picture = new FirstPicture(this, landReady: true);
            picture.LoadChunks();
            picture.Decoding = true;
            picture.Await(5000);
            Assert.Equal("black", picture.Frame());
            picture.WaitForChunks();
            Assert.Equal("black", picture.Frame());
            Assert.True(picture.Targets.WorldLoading);
            picture.Await(0);
            Assert.Equal("world", picture.Frame());
            Assert.Equal("world", picture.Frame());
        }

        [Fact]
        public void AfterFiveSeconds_ATargetThatNothingWasDrawnOn_IsNotShown()
        {
            using var picture = new FirstPicture(this, landReady: true);
            picture.Decoding = true;
            picture.Await(0);
            Assert.Equal("no world", picture.Frame());
        }

        // The window was hidden for the five seconds, and the player died: the scene draws no world, and holds none back either.
        [Fact]
        public void AfterFiveSeconds_TheDeathScreen_ShowsNoTargetThatNothingWasDrawnOn()
        {
            using var picture = new FirstPicture(this);
            picture.Decoding = false;
            picture.Die();
            picture.Await(0);
            Assert.Equal("no world", picture.Frame());
            Assert.Equal("no world", picture.Frame());
            Time.Ticks += 2000; // it is over
            picture.LoadChunks();
            Assert.Equal("world", picture.Frame());
        }

        [Fact]
        public void Death_Remains_Visible_While_A_New_Device_Waits_For_Its_First_World()
        {
            using var picture = new FirstPicture(this);
            picture.Decoding = false;
            picture.Die();
            picture.Await(5000);
            Assert.Equal("no world", picture.Frame());
            Assert.False(picture.Targets.HasCompleteWorld);
            picture.AssertDeathGlyphs();
            Assert.True(_seam.Game.FirstPictureAwaited);
            LoseAndRecreate();
            _seam.Game.UO.FontGlyphAtlas.TickLru(0, false);
            SolidColorTextureCache.Tick();
            Assert.Equal("no world", picture.Frame());
            Assert.NotNull(picture.Targets.WorldCover);
            picture.AssertDeathGlyphs();
            Assert.False(picture.Targets.HasCompleteWorld);
            Time.Ticks += 2000;
            picture.LoadChunks();
            Assert.Equal("world", picture.Frame());
            Assert.Null(picture.Targets.WorldCover);
        }

        [Fact]
        public void A_Death_Cover_After_A_Failed_Presentation_Does_Not_End_First_Picture_Wait()
        {
            using var picture = new FirstPicture(this);
            picture.LoadChunks(); picture.Decoding = false; picture.Await(5000);
            _gpu.FailSwapchain = true;
            picture.Frame();
            Assert.True(picture.Targets.HasCompleteWorld);
            _gpu.FailSwapchain = false;
            picture.Die();
            Assert.Equal("no world", picture.Frame());
            picture.AssertDeathGlyphs();
            Assert.True(_seam.Game.FirstPictureAwaited);
            Time.Ticks += 2000;
            picture.Decoding = true;
            Assert.Equal("black", picture.Frame());
            picture.Decoding = false;
            Assert.Equal("world", picture.Frame());
            Assert.False(_seam.Game.FirstPictureAwaited);
        }

        [Fact]
        public void Loading_Text_Is_Suppressed_By_The_Death_Cover()
        {
            using var picture = new FirstPicture(this);
            picture.Die(); picture.Frame();
            var scene = (GameScene)_seam.Game.Scene;
            Set(scene, "_artTargets", picture.Targets);
            picture.Targets.WorldLoading = true;
            var draw = typeof(GameScene).GetMethod("DrawArtLoading", Any);
            _batcher.Begin(); draw.Invoke(scene, new object[] { _batcher }); _batcher.End();
            Assert.Null(Get(scene, "_compatibilityLoadingText"));
            picture.Targets.WorldCover = null;
            _batcher.Begin(); draw.Invoke(scene, new object[] { _batcher }); _batcher.End();
            Assert.NotNull(Get(scene, "_compatibilityLoadingText"));
        }

        [Fact]
        public void An_Unlit_Screenshot_Removes_Only_Its_Old_Light_Companion()
        {
            using var picture = new FirstPicture(this);
            picture.LoadChunks(); picture.Frame();
            string path = Path.Combine(_dir, "world.png");
            string light = Path.Combine(_dir, "world_lights.png"), other = Path.Combine(_dir, "other_lights.png");
            var save = typeof(GameController).GetMethod("SaveWorldShot", Any);
            picture.Targets.HasLightLayer = true;
            Assert.True((bool)save.Invoke(_seam.Game, new object[] { path, null }));
            Assert.True(File.Exists(light));
            File.WriteAllText(other, "keep");
            picture.Targets.HasLightLayer = false;
            Assert.True((bool)save.Invoke(_seam.Game, new object[] { path, null }));
            Assert.False(File.Exists(light));
            Assert.Equal("keep", File.ReadAllText(other));
        }

        // the frame in which the GPU renderer lets its world go is complete, and still black under its fade
        [Theory]
        [InlineData(5000)]
        [InlineData(0)]
        public void TheFirstPictureOfTheGpuRenderer_HasNoFade(long left)
        {
            using var picture = new FirstPicture(this);
            picture.Await(left);
            string before = left > 0 ? "black" : "no world";
            Assert.Equal(before, picture.GpuFrame(0, false));
            Assert.Equal(before, picture.GpuFrame(16, true)); // ready, which the next frame knows
            Assert.Equal("world", picture.GpuFrame(32, true));
            Assert.Equal("world", picture.GpuFrame(48, false)); // that was the first picture, so this one need not be complete
            Assert.Equal("world", picture.GpuFrame(64, true));
        }

        // released by its own time limit, incomplete: after the five seconds it is shown in full too, and stays so
        [Fact]
        public void AfterFiveSeconds_AnIncompleteWorldOfTheGpuRenderer_HasNoFade()
        {
            using var picture = new FirstPicture(this);
            picture.Await(0);
            Assert.Equal("no world", picture.GpuFrame(0, false));
            Assert.Equal("world", picture.GpuFrame(1500, false));
            Assert.Equal("world", picture.GpuFrame(1516, true));
            Assert.Equal("world", picture.GpuFrame(1532, true));
        }

        [Fact]
        public void WithoutANewDevice_TheGpuRenderersWorldFadesIn()
        {
            using var picture = new FirstPicture(this);
            picture.GpuFrame(0, false);
            picture.GpuFrame(16, true);

            foreach (double now in new[] { 32, 100, 200 })
            {
                Assert.Equal("faded", picture.GpuFrame(now, true));
            }

            Assert.Equal("world", picture.GpuFrame(282, true));
        }
    }
}
