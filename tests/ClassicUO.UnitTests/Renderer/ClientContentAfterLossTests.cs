// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.Network;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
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
            _seam.Dispose();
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMapOfThePacket_IsLoadedAgain(bool openedDuringTheLoss)
        {
            var gump = new MapGump(InGame(), 1, 0, 100, 80);
            var made = new List<GfxTexture>();
            Func<GfxTexture> load = () =>
            {
                if (GpuSuspend.Active) return null;
                GfxTexture map = Device.CreateTexture(60, 40, GfxFormat.Rgba8);
                Device.Update(map, map.Bounds, new byte[60 * 40 * 4]);
                made.Add(map);

                return map;
            };

            if (openedDuringTheLoss) Lose();
            gump.SetMap(load);
            gump.Update();
            Assert.Equal(openedDuringTheLoss ? 0 : 1, made.Count);
            if (!openedDuringTheLoss) Lose();
            gump.Update();
            Recreate();
            gump.Update();
            gump.Update();
            Assert.Equal(openedDuringTheLoss ? 1 : 2, made.Count);
            Assert.Same(made[^1], Get(gump, "_mapTexture"));
            Assert.True(made[^1].HasContent);
            if (!openedDuringTheLoss) Assert.True(made[0].IsDisposed);
        }

        [Fact]
        public void TheWorldMap_LoadsItsMapAndItsIconsAgain()
        {
            World world = InGame();
            var icons = (string)Get(typeof(WorldMapGump), "_mapIconsPath");
            Directory.CreateDirectory(icons);
            Directory.CreateDirectory(Path.Combine(icons, "..", "MapFiles"));
            string name = "loss" + Guid.NewGuid().ToString("N"), icon = Path.Combine(icons, name + ".png"), second = Path.Combine(icons, name + ".jpg");
            using (FileStream file = File.Create(icon)) ClassicUO.Graphics.Images.SavePng(file, 3, 2, new byte[24]);
            using (FileStream file = File.Create(second)) ClassicUO.Graphics.Images.SavePng(file, 5, 5, new byte[100]); // of the same name: never used

            try
            {
                var gump = new WorldMapGump(world);
                GfxTexture texture = WorldMapGump._markerIcons[name];
                Assert.True(texture.HasContent);
                (object tiles, object loads) = (Get(gump, "_tiles"), Loads());
                gump.Update();
                Assert.Equal((tiles, loads), (Get(gump, "_tiles"), Loads()));
                LoseAndRecreate();
                gump.Update();
                Assert.NotEqual((tiles, loads), (Get(gump, "_tiles"), Loads())); // another store, or another load
                if (tiles != null) Assert.NotSame(tiles, Get(gump, "_tiles"));
                Assert.Same(texture, WorldMapGump._markerIcons[name]); // markers and other gumps keep it
                Assert.True(texture.HasContent && !texture.IsDisposed);
                gump.Dispose();

                object Loads() => Get(Get(gump, "_mapImages"), "_latest");
            }
            finally
            {
                File.Delete(icon);
                File.Delete(second);
                WorldMapGump._markerIcons.Remove(name);
            }
        }

        // ---- the first picture ----

        [Theory]
        [InlineData(true)]
        [InlineData(false)] // it never is: after five seconds what there is
        public void TheFirstShownFrame_IsComplete(bool completes)
        {
            InGame();
            GameController game = _seam.Game;
            using var targets = new RenderTargets();
            Set(game, "_renderTargets", targets);
            game.SetSceneForTests((GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene)));
            Set(game, "_firstPictureWaits", true);

            try
            {
                Assert.True(IsBlack(Frame(1000)));
                Assert.True(IsBlack(Frame(5999)));
                targets.HasCompleteWorld = completes;
                Assert.False(IsBlack(Frame(completes ? 5999 : 6000)));
                targets.HasCompleteWorld = false;
                Assert.False(IsBlack(Frame(7000))); // only the first
            }
            finally
            {
                game.SetSceneForTests(null);
            }

            // one clear for the frame's picture, and one more over it
            byte[] Frame(long now)
            {
                Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.One));
                if ((bool)Get(game, "_firstPictureWaits")) Call(game, "HoldFirstPicture", now);
                _host.Present();
                _gpu.Finish();

                return _gpu.Shown;
            }

            static bool IsBlack(byte[] shown) => shown[0] == 0;
        }
    }
}
