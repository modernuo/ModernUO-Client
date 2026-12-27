// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    /// <summary>
    /// The GPU renderer on our own SDL_GPU device: the world goes into the frame's command buffer, at its place among the draws of
    /// the batcher, and the frame's fence tells when the staging memory is free. On a real device with a hidden window and a pack of
    /// one page, without SDL's debug mode, which refuses the renderer's integer textures.
    /// </summary>
    [Collection(nameof(GpuDeviceCollection))]
    [Trait("Category", "GpuDevice")]
    public sealed class SharedFrameTests
    {
        private const int Width = 64, Height = 32, Page = 16;
        private static readonly Color _world = new(0, 255, 0, 255), _overlay = new(255, 0, 0, 255), _ground = new(0, 0, 0, 255);

        [SdlGpuDriverFact("vulkan")] public void Vulkan_TheWorld_RecordsIntoTheFrame_AndDoesNotSubmit() => With("vulkan", RecordsIntoTheFrame);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_TheWorld_RecordsIntoTheFrame_AndDoesNotSubmit() => With("direct3d12", RecordsIntoTheFrame);

        private static void RecordsIntoTheFrame(Rig rig)
        {
            rig.ShowThePage();
            int fences = 0;
            long serial = rig.Copies.Serial;
            rig.Draw();
            Assert.Equal(serial, rig.Copies.Serial); // not submitted
            rig.Host.Present();
            Assert.Equal(serial + 1, rig.Copies.Serial);

            long taken = rig.Copies.FencesTaken;

            for (int i = 0; i < 30; i++)
            {
                rig.Draw();
                rig.Overlay();
                rig.Host.Present();
                Assert.InRange(rig.Host.FrameSubmits, 1, 2);
                fences = Math.Max(fences, rig.Copies.PendingFences);
            }

            Assert.InRange(fences, 0, 4); // given back while it draws
            Assert.Equal(taken, rig.Copies.FencesTaken); // a frame without copies needs none
            Assert.Equal(0, rig.Context.Device.FailedSubmits);
        }

        [SdlGpuDriverFact("vulkan")] public void Vulkan_CopySlots_AreFreed_ByTheFramesFence() => With("vulkan", CopySlotsAreFreed);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_CopySlots_AreFreed_ByTheFramesFence() => With("direct3d12", CopySlotsAreFreed);

        private static void CopySlotsAreFreed(Rig rig)
        {
            // the frame that carries the page is recorded, but not submitted
            rig.Until(() => rig.World.Pages.TotalUploads == 1, present: false);
            long serial = rig.Copies.Serial;
            Assert.False(rig.Copies.IsRetired(serial));
            Assert.Contains(false, rig.Reusable());
            rig.Host.Present();

            // frames without a world give the fences back too
            rig.UntilTrue(() =>
            {
                rig.Host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero));
                rig.Host.Present();

                return rig.Copies.IsRetired(serial);
            });
            Assert.DoesNotContain(false, rig.Reusable());
            Assert.InRange(rig.Copies.PendingFences, 0, 4);
        }

        [SdlGpuDriverFact("vulkan")] public void Vulkan_AHeldFrame_KeepsTheLastPicture_AndStillUploads() => With("vulkan", AHeldFrame);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_AHeldFrame_KeepsTheLastPicture_AndStillUploads() => With("direct3d12", AHeldFrame);

        private static void AHeldFrame(Rig rig)
        {
            rig.Clear(_overlay); // the last picture
            rig.Host.Present();
            rig.Until(() => rig.World.Pages.IsResident(0), hold: true);
            Assert.Equal(_overlay, rig.Pixel(2, 2));
            rig.Draw();
            Assert.Equal(_world, rig.Pixel(2, 2)); // the held frames brought the page
        }

        [SdlGpuDriverFact("vulkan")] public void Vulkan_Overlay_ComesAfterTheWorld() => With("vulkan", OverlayComesAfter);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_Overlay_ComesAfterTheWorld() => With("direct3d12", OverlayComesAfter);

        private static void OverlayComesAfter(Rig rig)
        {
            rig.ShowThePage();

            for (int i = 0; i < 3; i++)
            {
                rig.Clear(_overlay); // before: the world clears it
                rig.Draw();
                rig.Overlay();
                Assert.Equal((_overlay, _world, _ground), (rig.Pixel(2, 2), rig.Pixel(12, 12), rig.Pixel(40, 20)));
                rig.Host.Present();
            }
        }

        [SdlGpuDriverFact("vulkan")] public void Vulkan_StreamingWithoutADraw_IsSubmitted() => With("vulkan", StreamingWithoutADraw);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_StreamingWithoutADraw_IsSubmitted() => With("direct3d12", StreamingWithoutADraw);

        private static void StreamingWithoutADraw(Rig rig)
        {
            rig.Host.Present(); // the uploads of the start
            long serial = rig.Copies.Serial;
            rig.Draw(hold: true);
            Assert.Equal(serial, rig.Copies.Serial);
            rig.Host.Present();
            Assert.Equal((serial + 1, 1), (rig.Copies.Serial, rig.Host.FrameSubmits));
        }

        [SdlGpuDriverFact("vulkan")] public void Vulkan_AFrameThatIsDropped_LosesNoUpload() => With("vulkan", ADroppedFrame);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_AFrameThatIsDropped_LosesNoUpload() => With("direct3d12", ADroppedFrame);

        private static void ADroppedFrame(Rig rig)
        {
            rig.Until(() => rig.World.Pages.TotalUploads == 1, present: false);
            rig.Context.Device.EndCommands(); // as if SDL had refused the submit: the GPU never sees the page
            rig.World.Renderer.FrameSubmitted(false, IntPtr.Zero);
            Assert.Equal(1, rig.World.Renderer.FramesLost);
            rig.Draw();
            rig.Host.Present();
            Assert.False(rig.World.Pages.IsResident(0));
            rig.ShowThePage();
            Assert.Equal((1, 2), (rig.World.Renderer.FramesLost, rig.World.Pages.TotalUploads));

            // no command buffer: nothing is taken from the queues, and nothing else is submitted
            long serial = rig.Copies.Serial;
            rig.World.Prepare(rig.Camera);
            Assert.False(rig.World.Stream());
            Assert.Equal((serial, 0), (rig.Copies.Serial, rig.World.Renderer.SubmitFailures));
        }

        [SdlGpuDriverFact("vulkan")] public void Vulkan_AfterADroppedFrame_ThePictureIsHeld() => With("vulkan", HeldAfterADroppedFrame);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_AfterADroppedFrame_ThePictureIsHeld() => With("direct3d12", HeldAfterADroppedFrame);

        // GameScene's order: the bake inputs, the hold decision, the world
        private static void HeldAfterADroppedFrame(Rig rig)
        {
            rig.ShowThePage();
            var gate = new WorldSettleGate();
            double now = 0;

            for (int i = 0; i < 5; i++)
            {
                Frame(true);
            }

            Assert.False(gate.Holding);
            rig.Draw();
            rig.Context.Device.EndCommands();
            rig.World.Renderer.FrameSubmitted(false, IntPtr.Zero);
            rig.Clear(_overlay); // the last picture
            rig.Host.Present();
            Assert.True(Frame(false));
            Assert.Equal(_overlay, rig.Pixel(2, 2));

            bool Frame(bool ready)
            {
                rig.Renderer.ApplyBakeInputs(ClassicUO.Game.Managers.Season.Spring);
                bool hold = gate.Begin(now += 16, rig.World, 0, 0, 0, true, rig.Renderer.Rebakes);
                rig.Draw(hold);
                gate.End(ready);
                rig.Host.Present();

                return hold;
            }
        }

        // the same through SDL's refusal, as the host tells it, with the renderer's own book-keeping
        [Fact]
        public void ASubmitThatFails_ReachesTheRenderer_AndTheNextFenceFreesTheCopies()
        {
            const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var gpu = new FakeSdlGpu();
            using SdlGpuHost host = OnFake(gpu, false);
            var copies = new CopyRetirement(fence => gpu.IsDone(1, fence) && gpu.Wait(1, fence), fence => gpu.ReleaseFence(1, fence));
            var native = (Uo.Render.Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer));
            native.SharesFrame = true;
            Set(native, "_copies", copies);

            foreach (string cache in new[] { "_tableContent", "_dynamicContent", "_transContent", "_overrideContent" })
            {
                Set(native, cache, new UploadContentCache());
            }

            var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            Set(world, "Renderer", native);
            var renderer = (GpuWorldRenderer)typeof(GpuWorldRenderer).GetConstructors(Fields)[0].Invoke([host, null]);
            Set(renderer, "_world", world);
            host.SubmitReceiver = renderer;

            Record();
            gpu.FailSubmits = true;
            host.Present();
            Assert.True(host.PresentFailed);
            Assert.Equal((1, true, false, 0), (native.FramesLost, copies.Unresolved, copies.IsRetired(1), copies.PendingFences));
            Assert.True((bool)typeof(Uo.Render.Renderer).GetField("_contentsLost", Fields)!.GetValue(native)!);

            gpu.FailSubmits = false;

            for (int i = 0; i < 20; i++)
            {
                Assert.NotEqual(IntPtr.Zero, host.FrameCommands());
                host.Present();
            }

            Assert.True(copies.IsRetired(1));
            Assert.Equal((1L, 0, 1), (copies.FencesTaken, copies.PendingFences, native.FramesLost)); // one fence was enough
            host.SubmitReceiver = null;
            Assert.Empty(gpu.Errors);

            void Record()
            {
                Assert.NotEqual(IntPtr.Zero, host.FrameCommands());
                copies.Staged = true;
                Set(native, "_recorded", true);
            }

            static void Set(object owner, string field, object value) => owner.GetType().GetField(field, Fields)!.SetValue(owner, value);
        }

        private static SdlGpuHost OnFake(FakeSdlGpu gpu, bool debug)
        {
            var host = new SdlGpuHost(gpu, "vulkan", false, false) { DebugMode = debug };
            host.PrepareWindow();
            host.BindWindow(1);
            host.CreateDevice(1, 64, 32, null);

            return host;
        }

        // SDL asserts at the first integer texture there, which opens a box
        [Fact]
        public void InDebugMode_TheRendererIsRefused_BeforeItMakesATexture()
        {
            var gpu = new FakeSdlGpu();
            using SdlGpuHost host = OnFake(gpu, true);
            gpu.Take();
            Assert.Null(GpuWorldRenderer.TryCreate(host, null, out string error));
            Assert.Contains("debug mode", error);
            Assert.Empty(gpu.Take());
        }

        // FNA's device is as it was: there the renderer starts without the texture, which only animations need
        [SdlGpuDriverFact("vulkan")]
        public void WithoutAnIntegerTexture_OnlyOurDeviceRefuses() => GpuDevice.OnWindowThread(() =>
        {
            Settings before = Settings.GlobalSettings;
            Settings.GlobalSettings = new Settings();

            try
            {
                using var context = new SdlGpuContext("vulkan", Width, Height, true, window: true); // SDL refuses it in debug mode
                new Rig(context, true).Dispose();
                Assert.Contains("integer texture", Assert.ThrowsAny<Exception>(() => new Rig(context, false)).Message);
            }
            finally
            {
                Settings.GlobalSettings = before;
            }
        });

        [Fact]
        public void ATargetOfAnotherDevice_HasNoTextureHere()
        {
            using SdlGpuHost one = OnFake(new FakeSdlGpu(), false), other = OnFake(new FakeSdlGpu(), false);
            GfxTarget target = one.Gfx.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            Assert.NotEqual(IntPtr.Zero, one.SdlGpuTextureOf(target));
            Assert.Equal(IntPtr.Zero, other.SdlGpuTextureOf(target));
            Assert.Equal(IntPtr.Zero, one.SdlGpuTextureOf(null));
            target.Dispose();
            Assert.Equal(IntPtr.Zero, one.SdlGpuTextureOf(target));
        }

        [SdlGpuDriverFact("vulkan")] public void Vulkan_AWorldIsMadeAgain_InTheMiddleOfAFrame() => With("vulkan", MadeAgain);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_AWorldIsMadeAgain_InTheMiddleOfAFrame() => With("direct3d12", MadeAgain);

        // as after a lack of memory for art: the old one goes while the frame that it was recorded into is not submitted
        private static void MadeAgain(Rig rig)
        {
            rig.ShowThePage();
            rig.Draw();
            rig.Renderer.Dispose();
            rig.Host.Present();
            Assert.Equal(_world, rig.Pixel(2, 2));
            rig.Clear(_overlay);
            Assert.True(rig.Renderer.TryEnsureFacet(0, out _));
            rig.ShowThePage();
            Assert.Throws<InvalidOperationException>(() => rig.Host.SubmitReceiver = rig.Renderer); // one receiver
        }

        // the clear is done when the world asks for the frame's commands
        [SdlGpuDriverFact("vulkan")] public void Vulkan_AClearThatWaits_GoesBeforeTheWorld() => With("vulkan", AClearThatWaits);
        [SdlGpuDriverFact("direct3d12")] public void Direct3D12_AClearThatWaits_GoesBeforeTheWorld() => With("direct3d12", AClearThatWaits);

        private static void AClearThatWaits(Rig rig)
        {
            rig.ShowThePage();
            rig.Clear(_overlay);
            rig.Draw();
            Assert.Equal(_world, rig.Pixel(2, 2));
        }

        // Uo.Render's path for a host that presents by itself: a command buffer of its own, submitted at once, with a fence only
        // for copies. It runs on our device, so it says nothing about FNA3D's; that is for a run of the game.
        [SdlGpuDriverFact("vulkan")] public void OnFna_TheOldPathIsUsed() => With("vulkan", static rig =>
        {
            Assert.False(new ClassicUO.Graphics.Fna.FnaHost(new FakeFnaHostDevice(), false, false).SharesFrame);
            Assert.False(rig.World.Renderer.SharesFrame);
            rig.ShowThePage();
            rig.Overlay();
            Assert.Equal((_overlay, _world), (rig.Pixel(2, 2), rig.Pixel(12, 12)));
            long serial = rig.Copies.Serial;
            rig.Draw();
            Assert.Equal(serial + 1, rig.Copies.Serial); // submitted at once
            rig.Host.Present();
            Assert.Equal(serial + 1, rig.Copies.Serial);
            Assert.Equal(1, rig.Copies.FencesTaken); // only the frame with a copy
        }, ownFrames: true);

        [Fact]
        public void WithASharedFrame_TheOverlayIsAlwaysRecorded()
        {
            Settings before = Settings.GlobalSettings;
            Settings.GlobalSettings = new Settings { GpuArtStarvation = false };

            try
            {
                var gpu = new SdlGpuHost(new FakeSdlGpu(), "vulkan", false, false);
                Assert.True(GameScene.DefersOverlay(gpu, landClip: false));
                Assert.True(GameScene.DefersOverlay(gpu, landClip: true));
            }
            finally
            {
                Settings.GlobalSettings = before;
            }
        }

        private static void With(string driver, Action<Rig> test, bool ownFrames = false) => GpuDevice.OnWindowThread(() =>
        {
            Settings before = Settings.GlobalSettings;
            Settings.GlobalSettings = new Settings();
            var context = new SdlGpuContext(driver, Width, Height, false, window: true);

            try
            {
                using (var rig = new Rig(context, ownFrames))
                {
                    test(rig);
                }

                Assert.Equal(0, context.Device.FailedSubmits);
            }
            finally
            {
                context.Dispose();
                Settings.GlobalSettings = before;
            }

            Assert.Empty(context.Messages);
        });

        private sealed class Rig : IDisposable
        {
            private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private readonly string _page = Path.GetTempFileName(), _palettes = Path.GetTempFileName();
            private readonly UltimaBatcher2D _batcher;
            private readonly GfxTexture _red;
            private readonly GfxTarget _target;

            public readonly SdlGpuContext Context;
            public readonly GfxHost Host;
            public readonly GpuWorldRenderer Renderer;
            public readonly WorldCamera Camera = new() { Zoom = 1, ViewportWidth = Width, ViewportHeight = Height };

            public Rig(SdlGpuContext context, bool ownFrames)
            {
                Context = context;
                Host = ownFrames ? new OwnFrames(context.Host) : context.Host;
                GfxDevice device = context.Device;
                _target = device.CreateTarget(Width, Height, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
                _red = device.CreateTexture(1, 1, GfxFormat.Rgba8);
                device.Update(_red, new Rectangle(0, 0, 1, 1), new byte[] { 255, 0, 0, 255 });
                _batcher = new UltimaBatcher2D(device);
                _batcher.SetHueTables(_red, _red);

                using (FileStream file = File.Create(_page))
                {
                    file.Write(MemoryMarshal.AsBytes([new FileHeader { Magic = PackConst.MagicPage, Kind = FileKind.Raw }]));
                    file.Write(MemoryMarshal.AsBytes([new PageHeader { Width = Page, Height = Page, MipCount = 1, Format = PixelFormat.Rgba8, DataBytes = Page * Page * 4 }]));
                    var pixels = new uint[Page * Page];
                    Array.Fill(pixels, _world.PackedValue);
                    file.Write(MemoryMarshal.AsBytes<uint>(pixels));
                }

                File.WriteAllBytes(_palettes, new byte[512]);
                var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));

                foreach ((string field, object value) in new (string, object)[]
                         {
                             ("Hues", new uint[32]), ("HueCount", 1), ("PagePaths", new[] { _page }), ("Format", PixelFormat.Rgba8), ("PageSize", Page), ("PageMips", 1),
                             ("AnimPagePaths", Array.Empty<string>()), ("PalettePath", _palettes), ("PaletteCount", 1), ("RegionBlocks", 8), ("RenderMetadata", RenderMetadata.Empty)
                         })
                {
                    typeof(PackSet).GetField(field, Fields)!.SetValue(pack, value);
                }

                Renderer = (GpuWorldRenderer)typeof(GpuWorldRenderer).GetConstructors(Fields)[0].Invoke([Host, pack]);
                Assert.True(Renderer.TryEnsureFacet(0, out string error), error);
            }

            public WorldRenderer World => Renderer.World;
            public CopyRetirement Copies => World.Renderer.Copies;

            public bool[] Reusable()
            {
                var slots = new bool[World.Pages.Slots.Count];

                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i] = World.Pages.Slots.Reusable(i);
                }

                return slots;
            }

            /// <summary>The world with one sprite of the page in the top left corner.</summary>
            public void Draw(bool hold = false)
            {
                var sprites = (SpriteInstance[])typeof(GpuWorldRenderer).GetField("_dynamic", Fields)!.GetValue(Renderer);
                sprites[0] = new SpriteInstance { X = -Width / 2, Y = -Height / 2, Whf = SpriteInstance.PackWhf(Page, Page, 0) };
                typeof(GpuWorldRenderer).GetField("_dynamicCount", Fields)!.SetValue(Renderer, 1);
                Renderer.Render<OrdinarySubmission>(_target, Camera, false, hold);
                Context.Device.ForgetState();
            }

            public void Clear(Color colour) => Context.Device.BeginPass(_target, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(colour.ToVector4()));

            public void Overlay()
            {
                Context.Device.BeginPass(_target, GfxLoad.Keep, GfxLoad.Clear, new GfxClear(Vector4.Zero));
                _batcher.Begin();
                _batcher.Draw(_red, new Rectangle(0, 0, 8, 8), new Vector3(0, 0, 1), 0f);
                _batcher.End();
            }

            public Color Pixel(int x, int y)
            {
                var pixel = new byte[4];
                Assert.True(Context.Device.ReadPixels(_target, new Rectangle(x, y, 1, 1), pixel));

                return new Color(pixel[0], pixel[1], pixel[2], pixel[3]);
            }

            public void Until(Func<bool> done, bool hold = false, bool present = true) => UntilTrue(() =>
            {
                Draw(hold);

                if (!present && done())
                {
                    return true; // the frame is left open
                }

                Host.Present();

                return done();
            });

            public void UntilTrue(Func<bool> done)
            {
                for (int i = 0; i < 2000; i++)
                {
                    if (done())
                    {
                        return;
                    }

                    Thread.Sleep(1);
                }

                Assert.Fail("not in 2000 frames");
            }

            public void ShowThePage()
            {
                Until(() => World.Pages.IsResident(0));
                Draw();
                Assert.Equal(_world, Pixel(2, 2));
                Host.Present();
            }

            public void Dispose()
            {
                Renderer.Dispose();
                Context.Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero)); // away from the target
                Host.Present();
                _batcher.Dispose();
                _target.Dispose();
                _red.Dispose();
                File.Delete(_page);
                File.Delete(_palettes);
            }
        }

        // our device, presented by a host that knows nothing of the renderer's command buffers
        private sealed class OwnFrames(SdlGpuHost host) : GfxHost
        {
            public override IntPtr SdlGpuDevice => host.SdlGpuDevice;
            public override string SdlGpuBackend => host.SdlGpuBackend;
            public override IntPtr SdlGpuTextureOf(GfxTarget target) => host.SdlGpuTextureOf(target);
            public override IntPtr FrameCommands() => throw new InvalidOperationException("not on this path");
            public override ISubmitReceiver SubmitReceiver { get => null; set => throw new InvalidOperationException("not on this path"); }

            public override ulong PrepareWindow() => 0;
            public override GfxDevice CreateDevice(IntPtr window, int pixelWidth, int pixelHeight, byte[] program) => host.Gfx;
            public override bool HasDevice => true;
            public override bool BeginFrame() => true;
            public override void Present() => host.Present();
            public override bool VSync => host.VSync;
            public override bool VSyncInForce => host.VSyncInForce;
            public override void SetVSync(bool on) { }
            public override void SetMailbox(bool on, bool reset) { }
            public override int BackBufferWidth => Width;
            public override int BackBufferHeight => Height;
            public override int RequestedWidth => Width;
            public override int RequestedHeight => Height;
            public override void Resize(int pixelWidth, int pixelHeight) { }
            public override bool SaveBackBuffer(string path) => false;
            public override int DisplayCount => 1;
            public override string DisplayName(int index) => "";
            public override DisplayMove CheckDisplay(int index, int count) => DisplayMove.Same;
            public override void MoveToDisplay(int index) { }
            public override string DriverName => "own frames";
            public override string AdapterName => null;
            public override void Dispose() { }
        }
    }
}
