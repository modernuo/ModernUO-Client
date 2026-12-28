// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Graphics.Gles;
using ClassicUO.Graphics.SdlGpu;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    // What every GfxDevice refuses, on each device the tests use: code that passes on the recording device must not throw on
    // the real one.
    [Collection(nameof(DeviceLostStateCollection))] // GpuSuspend and SolidColorTextureCache are process-wide
    public sealed class GfxContractTests : IDisposable
    {
        public static readonly TheoryData<string> Devices = new() { "fna", "recording", "gles", "sdlgpu" };

        // our own backends always have instances, and no multisampling
        public static readonly TheoryData<string> DevicesWithout = new() { "fna", "recording" };

        [ThreadStatic] private static List<FakeGl> _contexts;

        [ThreadStatic] private static List<FakeSdlGpu> _gpus;

        /// <summary>Makes the devices of "sdlgpu" instead: SdlGpuDriverTests runs these tests on the real drivers.</summary>
        [ThreadStatic] internal static Func<SdlGpuGfxDevice> RealSdlGpu;

        public GfxContractTests()
        {
            _contexts = new List<FakeGl>();
            _gpus = new List<FakeSdlGpu>();
        }

        public void Dispose()
        {
            Assert.Empty(_contexts.SelectMany(c => c.Errors));
            Assert.Empty(_gpus.SelectMany(g => g.Errors));
        }

        private static GfxDevice Make(string kind, bool instancing = true) =>
            kind == "sdlgpu" ? RealSdlGpu?.Invoke() ?? SdlGpu(new FakeSdlGpu()) : kind == "fna" ? new FnaGfxDevice(new FakeFnaDevice(), instancing) : kind == "gles" ? Gles(new FakeGl()) : new RecordingGfxDevice(instancing);

        private static GfxDevice Gles(FakeGl gl)
        {
            _contexts.Add(gl);

            return new GlesGfxDevice(gl.Load(), GlesShaders.Load(), 800, 600);
        }

        private static GfxDevice SdlGpu(FakeSdlGpu gpu)
        {
            _gpus.Add(gpu);

            return new SdlGpuGfxDevice(gpu, 1, 800, 600);
        }

        private static void Kill(IDisposable resource)
        {
            if (resource is IFnaTexture texture) FakeFnaDevice.MarkDisposed(texture.Native);
            if (resource is FnaBuffer { Vertices: { } vertices }) FakeFnaDevice.MarkDisposed(vertices);
            if (resource is FnaBuffer { Indices: { } indices }) FakeFnaDevice.MarkDisposed(indices);
            resource.Dispose();
        }

#if CUO_DEVTOOLS
        // a device is for one thread: OpenGL has no context on another one
        [Theory]
        [MemberData(nameof(Devices))]
        public void ACallFromAnotherThread_IsRefused_ByItsName(string kind)
        {
            var scene = new Scene(kind);
            GfxDevice device = scene.Device;
            var one = new Rectangle(0, 0, 1, 1);

            (string Name, Action Call)[] calls =
            {
                ("CreateTexture", () => device.CreateTexture(4, 4, GfxFormat.Rgba8)),
                ("Update", () => device.Update(scene.Texture, one, new byte[4])),
                ("CreateTarget", () => device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true)),
                ("CreateBuffer", () => device.CreateBuffer(GfxBufferKind.Indices16, 24, true)),
                ("Write", () => device.Write(scene.Vertices, 0, new byte[48], GfxWrite.Discard)),
                ("BeginPass", () => device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default)),
                ("Clear", () => device.Clear(GfxClearParts.Colour, default)),
                ("SetViewport", () => device.SetViewport(one)),
                ("SetScissor", () => device.SetScissor(GfxClip.Rect, one)),
                ("SetPipeline", () => device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 0)),
                ("SetUniforms", () => device.SetUniforms(default)),
                ("Bind", () => device.Bind(0, scene.Texture, GfxSampler.PointClamp)),
                ("DrawIndexed", () => device.DrawIndexed(scene.Vertices, scene.Indices, 0, 6)),
                ("DrawInstanced", () => device.DrawInstanced(scene.Instances, 0, 1)),
                ("ReadPixels", () => device.ReadPixels(scene.Target, one, new byte[4])),
                ("ForgetState", () => device.ForgetState()),
                ("Dispose", () => device.Dispose())
            };

            foreach ((string name, Action call) in calls)
            {
                Assert.Contains(name, Assert.IsType<InvalidOperationException>(OnAnotherThread(call)).Message);
            }
        }

        // OpenGL gives no error here: the delete just does nothing, or hits another context's object. FNA3D keeps it for later
        [Theory]
        [MemberData(nameof(Devices))]
        public void AResourceDisposedOnAnotherThread_IsRefused_AndTheOwnerStillCan(string kind)
        {
            var scene = new Scene(kind);
            FakeGl gl = kind == "gles" ? _contexts[^1] : null;
            int left = gl?.Left ?? 0;

            foreach ((IDisposable resource, Func<bool> gone) in new (IDisposable, Func<bool>)[]
                     { (scene.Texture, () => scene.Texture.IsDisposed), (scene.Target, () => scene.Target.IsDisposed), (scene.Vertices, () => scene.Vertices.IsDisposed) })
            {
                Assert.Contains("Dispose", Assert.IsType<InvalidOperationException>(OnAnotherThread(resource.Dispose)).Message);
                Assert.False(gone());
                Kill(resource);
                Assert.True(gone());
            }

            Assert.Equal(gl == null ? 0 : left - 5, gl?.Left ?? 0); // a target is three
        }

        [Theory]
        [MemberData(nameof(Devices))]
        public void ADeviceDisposedOnAnotherThread_IsRefused_AndTheOwnerStillCan(string kind)
        {
            GfxDevice device = new Scene(kind).Device;
            Assert.IsType<InvalidOperationException>(OnAnotherThread(device.Dispose));
            Assert.False(device.IsDisposed);
            device.Dispose();
            Assert.True(device.IsDisposed);
        }

        [Theory]
        [InlineData("fna")]
        [InlineData("gles")]
        [InlineData("sdlgpu")]
        public void AHostCalledFromAnotherThread_IsRefused_AndTheOwnerStillCan(string kind)
        {
            var system = new GlesHostTests.System_();
            var gpu = new FakeSdlGpu();
            using GfxHost host = kind == "fna" ? new ClassicUO.Graphics.Fna.FnaHost(new FakeFnaHostDevice(), false, false)
                : kind == "gles" ? new GlesHost(system, false, null) : new SdlGpuHost(gpu, "vulkan", false, false);
            Refused("PrepareWindow", () => host.PrepareWindow());
            host.PrepareWindow();
            Refused("BindWindow", () => host.BindWindow(GlesHostTests.System_.Window));
            host.BindWindow(GlesHostTests.System_.Window);
            Refused("CreateDevice", () => host.CreateDevice(GlesHostTests.System_.Window, 800, 480, []));
            host.CreateDevice(GlesHostTests.System_.Window, 800, 480, []);
            GfxDevice device = host.Gfx;
            int calls = system.Gl.Count;

            foreach ((string name, Action call) in new (string, Action)[]
                     { ("Present", host.Present), ("SetVSync", () => host.SetVSync(true)), ("Resize", () => host.Resize(900, 500)), ("Dispose", host.Dispose) })
            {
                Refused(name, call);
            }

            Assert.Equal((calls, false, 800), (system.Gl.Count, host.VSync, host.RequestedWidth));
            Assert.Same(device, host.Gfx);
            host.Dispose();
            Assert.True(device.IsDisposed);
            Assert.Equal(0, system.Gl.Left + gpu.Alive);

            static void Refused(string name, Action call) =>
                Assert.Contains($"GfxHost.{name}", Assert.IsType<InvalidOperationException>(OnAnotherThread(call)).Message);
        }

        private static Exception OnAnotherThread(Action call)
        {
            Exception thrown = null;
            var thread = new Thread(() => thrown = Xunit.Record.Exception(call));
            thread.Start();
            thread.Join();

            return thrown;
        }
#endif

        private sealed class Scene
        {
            public readonly GfxDevice Device;
            public readonly GfxTexture Texture;
            public readonly GfxBuffer Vertices, Indices, Instances;
            public readonly GfxTarget Target;

            public Scene(string kind, bool instancing = true)
            {
                Device = Make(kind, instancing);
                Texture = Device.CreateTexture(16, 8, GfxFormat.Rgba8);
                Vertices = Device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 8, true);
                Indices = Device.CreateBuffer(GfxBufferKind.Indices16, 24, true);
                Instances = Device.CreateBuffer(GfxBufferKind.SpriteInstances, 44 * 4, true);
                Target = Device.CreateTarget(32, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            }

            public Scene Set(string skip = null, GfxProgram program = GfxProgram.Hue)
            {
                Device.ForgetState();
                if (skip != "clip") Device.SetScissor(GfxClip.None, default);
                if (skip != "pipeline") Device.SetPipeline(program, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
                if (skip != "uniforms") Device.SetUniforms(default);

                for (int slot = 0; slot < 4; slot++)
                {
                    if (skip != slot.ToString()) Device.Bind(slot, Texture, GfxSampler.PointClamp);
                }

                return this;
            }

            public void Draw(int first = 0, int count = 6) => Device.DrawIndexed(Vertices, Indices, first, count);
            public void DrawInstanced(int first = 0, int count = 1) => Device.DrawInstanced(Instances, first, count);
        }

        [Theory]
        [InlineData("clip")]
        [InlineData("pipeline")]
        [InlineData("uniforms")]
        [InlineData("0")]
        [InlineData("1")]
        [InlineData("2")]
        [InlineData("3")]
        public void A_Draw_Without_All_Of_Its_State_Throws(string missing)
        {
            foreach (string kind in new[] { "fna", "recording", "sdlgpu" })
            {
                Scene s = new Scene(kind).Set(program: GfxProgram.LandClip);
                s.Draw();
                s.Set(missing, GfxProgram.LandClip);
                Assert.Throws<InvalidOperationException>(() => s.Draw());
            }

            if (missing != "3") // the slot of a program that it does not have
            {
                Scene s = new Scene("gles").Set();
                s.Draw();
                s.Set(missing);
                Assert.Throws<InvalidOperationException>(() => s.Draw());
            }
        }

        [Theory, MemberData(nameof(Devices))]
        public void Program_And_Buffers_Must_Fit_The_Draw(string kind)
        {
            Scene s = new Scene(kind).Set();
            Assert.Throws<InvalidOperationException>(() => s.DrawInstanced());
            Assert.Throws<ArgumentException>(() => s.Device.DrawIndexed(s.Instances, s.Indices, 0, 6));
            Assert.Throws<ArgumentException>(() => s.Device.DrawIndexed(s.Vertices, s.Vertices, 0, 6));
            s.Set(program: GfxProgram.HueInstanced);
            Assert.Throws<InvalidOperationException>(() => s.Draw());
            Assert.Throws<ArgumentException>(() => s.Device.DrawInstanced(s.Vertices, 0, 1));
        }

        [Theory, MemberData(nameof(Devices))]
        public void A_Draw_Must_Draw_Something_That_Is_In_Its_Buffers(string kind)
        {
            Scene s = new Scene(kind).Set();
            s.Draw(6, 6);
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Draw(0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Draw(0, -6));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Draw(-6, 6));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Draw(6, 12));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Draw(int.MaxValue, 6));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Draw(0, 7));

            s.Set(program: GfxProgram.HueInstanced).DrawInstanced(3, 1);
            Assert.Throws<ArgumentOutOfRangeException>(() => s.DrawInstanced(0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.DrawInstanced(-1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.DrawInstanced(3, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.DrawInstanced(int.MaxValue, 1));
        }

        [Theory, MemberData(nameof(DevicesWithout))]
        public void No_Instances_On_A_Device_Without_Instancing(string kind)
        {
            Scene s = new Scene(kind, false).Set(program: GfxProgram.HueInstanced);
            Assert.False(s.Device.SupportsInstancing);
            Assert.Throws<InvalidOperationException>(() => s.DrawInstanced());
        }

        [Theory, MemberData(nameof(Devices))]
        public void Disposed_Resources_Are_Refused(string kind)
        {
            Scene s = new Scene(kind).Set();
            GfxTexture texture = s.Device.CreateTexture(4, 4, GfxFormat.Rgba8);
            Kill(texture);
            Kill(s.Target);
            Kill(s.Vertices);
            Kill(s.Instances);
            Assert.Throws<ObjectDisposedException>(() => s.Device.Bind(0, texture, GfxSampler.PointClamp));
            Assert.Throws<ObjectDisposedException>(() => s.Device.Update(texture, new Rectangle(0, 0, 1, 1), new byte[4]));
            Assert.Throws<ObjectDisposedException>(() => s.Device.Write(s.Vertices, 0, new byte[4], GfxWrite.Append));
            Assert.Throws<ObjectDisposedException>(() => s.Device.BeginPass(s.Target, GfxLoad.Clear, GfxLoad.Clear, default));
            Assert.Throws<ObjectDisposedException>(() => s.Draw());
            Assert.False(s.Device.ReadPixels(s.Target, new Rectangle(0, 0, 1, 1), new byte[4]));
            s.Set(program: GfxProgram.HueInstanced);
            Assert.Throws<ObjectDisposedException>(() => s.DrawInstanced());
        }

        [Theory, MemberData(nameof(Devices))]
        public void What_Another_Device_Made_Is_Refused(string kind)
        {
            Scene s = new Scene(kind).Set(), other = new(kind);
            GfxTexture texture = other.Device.CreateTexture(4, 4, GfxFormat.Rgba8);
            Assert.Throws<InvalidOperationException>(() => s.Device.Bind(0, texture, GfxSampler.PointClamp));
            Assert.Throws<InvalidOperationException>(() => s.Device.Update(texture, new Rectangle(0, 0, 1, 1), new byte[4]));
            Assert.Throws<InvalidOperationException>(() => s.Device.Write(other.Vertices, 0, new byte[4], GfxWrite.Append));
            Assert.Throws<InvalidOperationException>(() => s.Device.BeginPass(other.Target, GfxLoad.Clear, GfxLoad.Clear, default));
            Assert.Throws<InvalidOperationException>(() => s.Device.ReadPixels(other.Target, new Rectangle(0, 0, 1, 1), new byte[4]));
            Assert.Throws<InvalidOperationException>(() => s.Device.DrawIndexed(other.Vertices, s.Indices, 0, 3));
            Assert.Throws<InvalidOperationException>(() => s.Device.DrawIndexed(s.Vertices, other.Indices, 0, 3));
            s.Set(program: GfxProgram.HueInstanced);
            Assert.Throws<InvalidOperationException>(() => s.Device.DrawInstanced(other.Instances, 0, 1));
        }

        // a cache asks IsDisposed; a call that got past it would run on functions of a context that is gone
        [Theory, MemberData(nameof(Devices))]
        public void Nothing_Outlives_The_Device(string kind)
        {
            Scene s = new Scene(kind).Set();
            GfxTexture texture = s.Device.CreateTexture(4, 4, GfxFormat.Rgba8);
            s.Device.Dispose();
            s.Device.Dispose();
            Assert.True(s.Device.IsDisposed && texture.IsDisposed && s.Target.IsDisposed && s.Vertices.IsDisposed && s.Instances.IsDisposed);
            texture.Dispose();
            s.Vertices.Dispose();

            foreach (Action call in new Action[]
            {
                () => s.Device.ForgetState(), () => s.Device.CreateTexture(4, 4, GfxFormat.Rgba8), () => s.Device.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.None, false),
                () => s.Device.CreateBuffer(GfxBufferKind.Indices16, 4, true), () => s.Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default),
                () => s.Device.Clear(GfxClearParts.Colour, default), () => s.Device.SetViewport(new Rectangle(0, 0, 1, 1)), () => s.Device.SetScissor(GfxClip.None, default),
                () => s.Device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 0), () => s.Device.SetUniforms(default), () => s.Device.Bind(0, null, GfxSampler.PointClamp),
                () => s.Device.ReadPixels(null, new Rectangle(0, 0, 1, 1), new byte[4]), () => s.Device.Update(texture, texture.Bounds, new byte[64]),
                () => s.Device.Supports(GfxFormat.Bgr565, false), () => s.Device.PrepareLandClip(),
                () => s.Device.Write(s.Vertices, 0, new byte[4], GfxWrite.Append), () => s.Draw(), () => s.DrawInstanced()
            })
            {
                Assert.Throws<ObjectDisposedException>(call);
            }
        }

        [Fact]
        public void The_Solid_Colours_Are_Made_Again_For_Another_Device()
        {
            Scene first = new("recording"), second = new("recording");
            ClassicUO.Renderer.SolidColorTextureCache.Initialize(first.Device);
            GfxTexture old = ClassicUO.Renderer.SolidColorTextureCache.GetTexture(Color.Teal);
            Assert.Same(old, ClassicUO.Renderer.SolidColorTextureCache.GetTexture(Color.Teal));

            // the first one lives on, so only the cache can tell
            ClassicUO.Renderer.SolidColorTextureCache.Initialize(second.Device);
            GfxTexture next = ClassicUO.Renderer.SolidColorTextureCache.GetTexture(Color.Teal);
            Assert.NotSame(old, next);
            second.Device.Bind(0, next, GfxSampler.PointClamp);

            // and disposed without a word to the cache
            second.Device.Dispose();
            Assert.Throws<ObjectDisposedException>(() => ClassicUO.Renderer.SolidColorTextureCache.GetTexture(Color.Teal));
            ClassicUO.Renderer.SolidColorTextureCache.Initialize(null);
        }

        [Fact]
        public void The_Solid_Colours_Make_Nothing_On_A_Lost_Device()
        {
            Scene scene = new("recording");
            ClassicUO.Renderer.SolidColorTextureCache.Initialize(scene.Device);
            GfxTexture known = ClassicUO.Renderer.SolidColorTextureCache.GetTexture(Color.Teal);
            ClassicUO.Renderer.GpuSuspend.Enter();

            try
            {
                Assert.Same(known, ClassicUO.Renderer.SolidColorTextureCache.GetTexture(Color.Teal));
                Assert.Same(known, ClassicUO.Renderer.SolidColorTextureCache.GetTexture(Color.LimeGreen));
            }
            finally
            {
                ClassicUO.Renderer.GpuSuspend.Exit();
            }

            Assert.NotSame(known, ClassicUO.Renderer.SolidColorTextureCache.GetTexture(Color.LimeGreen));
            ClassicUO.Renderer.SolidColorTextureCache.Initialize(null);
        }

        // else the first poisoned mobile after a loss would ask the lost device for its colour
        [Fact]
        public void The_Health_Bars_Colours_Are_Made_Together()
        {
            Scene scene = new("recording");
            ClassicUO.Renderer.SolidColorTextureCache.Initialize(scene.Device);
            ClassicUO.Game.UI.Gumps.HealthBarGumpCustom.MakeColors();
            ClassicUO.Renderer.GpuSuspend.Enter();

            try
            {
                Color[] colors = [Color.DodgerBlue, Color.Gray, Color.Red, Color.Orange, Color.LimeGreen, Color.Black];
                Assert.Equal(colors.Length, colors.Select(ClassicUO.Renderer.SolidColorTextureCache.GetTexture).Distinct().Count());
            }
            finally
            {
                ClassicUO.Renderer.GpuSuspend.Exit();
                ClassicUO.Renderer.SolidColorTextureCache.Initialize(null);
            }
        }

        [Fact]
        public void The_World_Maps_Label_Sheet_Is_Made_Again_For_Another_Device()
        {
            Scene first = new("recording"), second = new("recording");
            GfxTexture old = ClassicUO.Game.UI.Gumps.WorldMapLabelSheet.GetTexture(first.Device);
            first.Device.Dispose();
            GfxTexture next = ClassicUO.Game.UI.Gumps.WorldMapLabelSheet.GetTexture(second.Device);
            Assert.NotSame(old, next);
            second.Device.Bind(0, next, GfxSampler.PointClamp);
            second.Device.Dispose(); // the static must not stay with a device of this test
        }

        [Theory, MemberData(nameof(Devices))]
        public void The_Current_Target_Cannot_Be_Disposed(string kind)
        {
            var s = new Scene(kind);
            s.Device.BeginPass(s.Target, GfxLoad.Clear, GfxLoad.Clear, default);
            Assert.Throws<InvalidOperationException>(s.Target.Dispose);
            Assert.False(s.Target.IsDisposed);
            s.Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            Kill(s.Target);
            Assert.True(s.Target.IsDisposed);
        }

        [Theory, MemberData(nameof(Devices))]
        public void Contents_That_Were_Lost_Cannot_Be_Kept(string kind)
        {
            GfxDevice device = Make(kind);
            GfxTarget target = device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, false);

            foreach ((GfxLoad colour, GfxLoad depth) in new[] { (GfxLoad.Keep, GfxLoad.Keep), (GfxLoad.Keep, GfxLoad.Clear), (GfxLoad.Clear, GfxLoad.Keep) })
            {
                Assert.Throws<InvalidOperationException>(() => device.BeginPass(target, colour, depth, default));
            }

            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, default);
            Assert.Throws<InvalidOperationException>(() => device.BeginPass(target, GfxLoad.Keep, GfxLoad.Keep, default)); // also the current one
            Assert.Throws<InvalidOperationException>(() => device.BeginPass(null, GfxLoad.Keep, GfxLoad.Keep, default));
            device.BeginPass(device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, false), GfxLoad.Clear, GfxLoad.Keep, default);
        }

        [Theory, MemberData(nameof(Devices))]
        public void Stencil_References_Are_Bytes(string kind)
        {
            GfxDevice device = Make(kind);
            device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.StencilWrite, 255);
            Assert.Throws<ArgumentOutOfRangeException>(() => device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.StencilWrite, 256));
            Assert.Throws<ArgumentOutOfRangeException>(() => device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.StencilWrite, -1));
        }

        [Theory, MemberData(nameof(Devices))]
        public void Clip_And_Viewport_Are_Not_Negative(string kind)
        {
            GfxDevice device = Make(kind);
            device.SetScissor(GfxClip.Rect, new Rectangle(0, 0, 0, 0));

            foreach (var rect in new[] { new Rectangle(-1, 0, 4, 4), new Rectangle(0, -1, 4, 4), new Rectangle(0, 0, -1, 4), new Rectangle(0, 0, 4, -1) })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => device.SetScissor(GfxClip.Rect, rect));
                Assert.Throws<ArgumentOutOfRangeException>(() => device.SetViewport(rect));
                device.SetScissor(GfxClip.None, rect);
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => device.SetViewport(new Rectangle(0, 0, 0, 4)));
        }

        [Theory, MemberData(nameof(Devices))]
        public void Resources_Need_A_Real_Format_And_Size(string kind)
        {
            GfxDevice device = Make(kind);
            Assert.Throws<ArgumentException>(() => device.CreateTexture(1, 1, GfxFormat.BackBuffer));
            Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateTexture(0, 1, GfxFormat.Rgba8));
            Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateTarget(1, 0, GfxFormat.Rgba8, GfxDepthBuffer.None, true));
            Assert.Throws<ArgumentException>(() => device.CreateBuffer(GfxBufferKind.QuadVertices, 50, true));
            Assert.Throws<ArgumentException>(() => device.CreateBuffer(GfxBufferKind.SpriteInstances, 48, true));
            Assert.Throws<ArgumentException>(() => device.CreateBuffer(GfxBufferKind.Indices16, 3, true));
            Assert.Throws<ArgumentException>(() => device.CreateBuffer(GfxBufferKind.Indices16, 0, true));
        }

        [Theory, MemberData(nameof(Devices))]
        public void Updates_Stay_Inside_The_Texture_And_The_Data(string kind)
        {
            var s = new Scene(kind);
            s.Device.Update(s.Texture, new Rectangle(13, 4, 3, 4), new byte[48]);
            s.Device.Update(s.Texture, new Rectangle(16, 8, 0, 0), default);

            foreach (var rect in new[] { new Rectangle(14, 0, 3, 1), new Rectangle(0, 8, 1, 1), new Rectangle(-1, 0, 1, 1), new Rectangle(0, 0, -1, 1) })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => s.Device.Update(s.Texture, rect, new byte[64]));
            }

            Assert.Throws<ArgumentException>(() => s.Device.Update(s.Texture, new Rectangle(13, 4, 3, 4), new byte[47]));
        }

        [Theory, MemberData(nameof(Devices))]
        public void Reads_Stay_Inside_The_Target_And_The_Span(string kind)
        {
            var s = new Scene(kind);

            foreach (GfxTarget target in new[] { s.Target, null })
            {
                Assert.True(s.Device.ReadPixels(target, new Rectangle(1, 1, 2, 2), new byte[16]));
                Assert.True(s.Device.ReadPixels(target, new Rectangle(1, 1, 0, 2), default));
                Assert.Throws<ArgumentException>(() => s.Device.ReadPixels(target, new Rectangle(1, 1, 2, 2), new byte[15]));
                Assert.Throws<ArgumentOutOfRangeException>(() => s.Device.ReadPixels(target, new Rectangle(799, 0, 2, 1), new byte[16]));
                Assert.Throws<ArgumentOutOfRangeException>(() => s.Device.ReadPixels(target, new Rectangle(0, -1, 2, 1), new byte[16]));
            }
        }

        [Theory, MemberData(nameof(Devices))]
        public void Writes_Stay_Inside_The_Buffer(string kind)
        {
            var s = new Scene(kind);
            s.Device.Write(s.Indices, 12, new byte[12], GfxWrite.Append);
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Device.Write(s.Indices, 14, new byte[12], GfxWrite.Append));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Device.Write(s.Indices, -2, new byte[2], GfxWrite.Append));
        }

        // it is written before its first draw; a second write could change draws already issued
        [Theory, MemberData(nameof(Devices))]
        public void A_Static_Buffer_Is_Written_Once(string kind)
        {
            GfxDevice device = Make(kind);
            GfxBuffer buffer = device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            device.Write(buffer, 0, default, GfxWrite.Discard);
            device.Write(buffer, 0, new byte[12], GfxWrite.Discard);
            Assert.Throws<InvalidOperationException>(() => device.Write(buffer, 0, new byte[12], GfxWrite.Discard));
        }

        [Theory, MemberData(nameof(Devices))]
        public void The_Current_Target_Cannot_Be_Sampled(string kind)
        {
            Scene s = new Scene(kind).Set();
            GfxTarget other = s.Device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            s.Device.BeginPass(s.Target, GfxLoad.Clear, GfxLoad.Clear, default);
            s.Device.Bind(0, s.Target, GfxSampler.PointClamp);
            Assert.Throws<InvalidOperationException>(() => s.Draw());

            // it may stay bound over a pass that does not draw with it
            s.Device.BeginPass(other, GfxLoad.Clear, GfxLoad.Clear, default);
            s.Draw();
            s.Device.BeginPass(s.Target, GfxLoad.Keep, GfxLoad.Keep, default);
            Assert.Throws<InvalidOperationException>(() => s.Draw());
            s.Device.Bind(0, s.Texture, GfxSampler.PointClamp);
            s.Draw();
        }

        [Theory, MemberData(nameof(Devices))]
        public void A_New_Viewport_Needs_The_Clip_Again(string kind)
        {
            Scene s = new Scene(kind).Set();
            s.Device.SetViewport(new Rectangle(0, 0, 8, 8));
            s.Draw();
            s.Device.SetScissor(GfxClip.Rect, new Rectangle(0, 0, 4, 4));
            s.Device.SetViewport(new Rectangle(0, 0, 16, 16));
            Assert.Throws<InvalidOperationException>(() => s.Draw());
            s.Device.SetScissor(GfxClip.Rect, new Rectangle(0, 0, 4, 4));
            s.Draw();
        }

        [Theory, MemberData(nameof(Devices))]
        public void A_Target_That_Cannot_Be_Made_Is_Null(string kind)
        {
            GfxDevice device = Make(kind);
            Assert.Null(device.CreateTarget(16385, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true));
            Assert.False(device.Supports(GfxFormat.Bgr565, true));
            Assert.Null(device.CreateTarget(8, 8, GfxFormat.Bgr565, GfxDepthBuffer.None, true));

            var fna = new FakeFnaDevice();
            var gl = new FakeGl();
            device = kind == "fna" ? new FnaGfxDevice(fna, true) : kind == "gles" ? Gles(gl) : new RecordingGfxDevice();
            GfxTarget current = device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            device.BeginPass(current, GfxLoad.Clear, GfxLoad.Clear, default);
            fna.FailTargets = gl.FailTargets = true;
            if (device is RecordingGfxDevice recording) recording.FailTargets = true;
            Assert.Null(device.CreateTarget(9, 9, GfxFormat.BackBuffer, GfxDepthBuffer.DepthStencil, false));
            Assert.Equal(new Rectangle(0, 0, 8, 8), device.TargetBounds);
        }

        [Theory, MemberData(nameof(Devices))]
        public void Limits_And_Formats_Can_Be_Asked(string kind)
        {
            GfxDevice device = Make(kind);
            Assert.True(device.Supports(GfxFormat.Rgba8, false) && device.Supports(GfxFormat.Rgba8, true));
            Assert.True(device.Supports(GfxFormat.BackBuffer, true) && !device.Supports(GfxFormat.BackBuffer, false));
            Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateTexture(1, 16385, GfxFormat.Rgba8));

            var small = new RecordingGfxDevice { MaxSize = 2048 };
            small.NoTextures.Add(GfxFormat.Bgra5551);
            Assert.Throws<ArgumentException>(() => small.CreateTexture(1, 1, GfxFormat.Bgra5551));
            Assert.Throws<ArgumentOutOfRangeException>(() => small.CreateTexture(4096, 1, GfxFormat.Rgba8));
        }

        [Theory, MemberData(nameof(Devices))]
        public void The_Bounds_Of_A_Texture_Are_Its_Whole_Area(string kind)
        {
            GfxDevice device = Make(kind);
            GfxTexture texture = device.CreateTexture(16, 8, GfxFormat.Rgba8);

            Assert.Equal(new Rectangle(0, 0, 16, 8), texture.Bounds);
            device.Update(texture, texture.Bounds, new byte[16 * 8 * 4]);
        }

        [Theory, MemberData(nameof(Devices))]
        public void A_Texture_Carries_Its_Owners_Data(string kind)
        {
            var s = new Scene(kind);
            var page = new object();
            Assert.Null(s.Texture.Tag);
            s.Texture.Tag = s.Target.Tag = page;
            Assert.Same(page, s.Texture.Tag);
            Assert.Same(page, s.Target.Tag);
        }

        // slot 0 is sent by the draw, which refuses the current target; a Debug FNA refuses it in the other slots at once
        [Theory, MemberData(nameof(Devices))]
        public void The_Current_Target_Is_Not_Bound_To_The_Later_Slots(string kind)
        {
            var s = new Scene(kind).Set();
            s.Device.BeginPass(s.Target, GfxLoad.Clear, GfxLoad.Clear, default);
            s.Device.Bind(0, s.Target, GfxSampler.PointClamp);

            for (int slot = 1; slot < GfxDevice.TextureSlots; slot++)
            {
                Assert.Throws<InvalidOperationException>(() => s.Device.Bind(slot, s.Target, GfxSampler.PointClamp));
            }

            s.Device.Bind(0, s.Texture, GfxSampler.PointClamp);
            s.Draw(); // the refused calls changed nothing
        }

        [Theory, MemberData(nameof(DevicesWithout))]
        public void A_Multisampled_Target_Is_Read_After_Its_Pass(string kind)
        {
            GfxDevice device = kind == "fna" ? new FnaGfxDevice(new FakeFnaDevice { BackBufferSampleCount = 4 }, false) : new RecordingGfxDevice { BackBufferSampleCount = 4 };
            GfxTarget target = device.CreateTarget(4, 4, GfxFormat.BackBuffer, GfxDepthBuffer.DepthStencil, true);
            Assert.Equal(4, target.SampleCount);
            Assert.Equal(0, device.CreateTarget(4, 4, GfxFormat.R32F, GfxDepthBuffer.None, true).SampleCount);
            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, default);
            Assert.Throws<InvalidOperationException>(() => device.ReadPixels(target, target.Bounds, new byte[64]));
            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            Assert.True(device.ReadPixels(target, target.Bounds, new byte[64]));
        }

        [Theory, MemberData(nameof(Devices))]
        public void A_Target_That_Cannot_Be_Made_Says_Why(string kind)
        {
            var fna = new FakeFnaDevice { FailTargets = true };
            var recording = new RecordingGfxDevice { FailTargets = true };
            var gl = new FakeGl { FailTargets = true };
            GfxDevice device = kind == "fna" ? new FnaGfxDevice(fna, false) : kind == "gles" ? Gles(gl) : recording;

            Assert.Null(device.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.None, true));
            Assert.Contains(kind == "gles" ? "not complete" : "no memory", device.TargetError);
            Assert.Null(device.CreateTarget(16385, 4, GfxFormat.Rgba8, GfxDepthBuffer.None, true));
            Assert.Contains("no targets of", device.TargetError);
            fna.FailTargets = recording.FailTargets = gl.FailTargets = false;
            Assert.NotNull(device.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.None, true));
            Assert.Null(device.TargetError);
        }
    }
}
