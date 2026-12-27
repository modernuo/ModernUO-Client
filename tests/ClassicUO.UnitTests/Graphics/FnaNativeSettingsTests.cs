using System;
using System.Linq;
using System.Runtime.InteropServices;
using ClassicUO.Graphics;
using SDL3;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    [Collection(nameof(ProcessEnvironmentCollection))]
    public sealed class FnaNativeSettingsTests
    {
        private const string Click = "SDL_MOUSE_FOCUS_CLICKTHROUGH", Nearest = "FNA3D_BACKBUFFER_SCALE_NEAREST",
            Driver = "FNA3D_FORCE_DRIVER", GpuDriver = "SDL_GPU_DRIVER";

        // what SdlPlatform.PrepareProcess and FnaHost.PrepareProcess write
        [Theory]
        [InlineData("windows", "")]
        [InlineData("linux", Click + " " + Nearest)]
        [InlineData("osx", Click + " " + Nearest)]
        public void Startup_Settings_Made_Hints(string os, string expected)
        {
            string[] written = { "FNA_GRAPHICS_ENABLE_HIGHDPI", "FNA3D_D3D11_FORCE_BITBLT", Nearest, "FNA3D_OPENGL_FORCE_COMPATIBILITY_PROFILE", Click };

            Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderBy(n => n),
                written.Where(n => SdlPlatform.NeedsHint(n, "1", os)).OrderBy(n => n));
        }

        // the renderer choice (RendererStartup.BeforeDevice): the driver it forces and the SDL_GPU backend it asks for
        [Theory]
        [InlineData("windows", "Auto", null, true, "")]
        [InlineData("windows", "Auto", null, false, "")]
        [InlineData("windows", "Auto", "OpenGL", true, "")]
        [InlineData("linux", "Auto", null, true, "SDL_GPU_DRIVER=vulkan")]
        [InlineData("linux", "Auto", null, false, "FNA3D_FORCE_DRIVER=OpenGL")]
        [InlineData("linux", "Gpu", null, true, "SDL_GPU_DRIVER=vulkan")]
        [InlineData("linux", "Gpu", null, false, "")]
        [InlineData("linux", "Legacy", null, true, "")]
        [InlineData("linux", "Auto", "OpenGL", true, "FNA3D_FORCE_DRIVER=OpenGL")]
        [InlineData("linux", "Legacy", "opengl", true, "FNA3D_FORCE_DRIVER=opengl")]
        [InlineData("linux", "Auto", "Vulkan", true, "SDL_GPU_DRIVER=vulkan")]
        // a machine without Vulkan: the forced driver would end the start, the default order still reaches OpenGL
        [InlineData("linux", "Auto", "Vulkan", false, "")]
        [InlineData("linux", "Legacy", "Vulkan", false, "")]
        [InlineData("linux", "Legacy", "D3D11", true, "")]
        [InlineData("osx", "Auto", null, true, "")]
        [InlineData("osx", "Gpu", null, true, "")]
        [InlineData("osx", "Legacy", null, true, "")]
        [InlineData("osx", "Auto", "OpenGL", true, "FNA3D_FORCE_DRIVER=OpenGL")]
        [InlineData("osx", "Auto", "Vulkan", true, "")]
        [InlineData("osx", "Auto", "Metal", true, "")]
        public void Renderer_Settings_Made_Hints(string os, string mode, string userDriver, bool probeOk, string expected)
        {
            PreDeviceDecision pre = RendererSelection.BeforeDevice(Enum.Parse<WorldRendererMode>(mode), userDriver,
                () => new DeviceProbe(probeOk, probeOk ? null : "no vulkan"), () => os == "windows" ? "D3D11" : "OpenGL", macOS: os == "osx");

            (string Name, string Value)[] written =
            {
                (Driver, userDriver ?? pre.Fna3dDriver),
                (GpuDriver, RendererStartup.GpuDriver(pre, null))
            };

            Assert.Equal(expected, string.Join(" ", written.Where(s => s.Value != null && SdlPlatform.NeedsHint(s.Name, s.Value, os))
                .Select(s => $"{s.Name}={s.Value}")));
        }

        [Fact]
        public void The_Users_Gpu_Backend_Stays()
        {
            var pre = new PreDeviceDecision(WorldRendererMode.Auto, true, null, null, true);

            Assert.Null(RendererStartup.GpuDriver(pre, "direct3d12"));
        }

        // SDL itself: Nearest is only written here in the tests, so nothing else reads or races it
        [Fact]
        public void A_Hint_Set_This_Way_Is_What_SDL_GetHint_Returns()
        {
            // SDL copies the environment at its first use: taken before the writes, their .NET half cannot answer for the hint
            // (on Windows; elsewhere it never does)
            IntPtr environment = Sdl<GetEnvironment>("SDL_GetEnvironment")();
            string before = Environment.GetEnvironmentVariable(Nearest);
            var set = Sdl<SetVariable>("SDL_SetEnvironmentVariable");
            var unset = Sdl<UnsetVariable>("SDL_UnsetEnvironmentVariable");

            try
            {
                SDL.SDL_ResetHint(Nearest);
                Assert.Null(SDL.SDL_GetHint(Nearest));

                SdlPlatform.SetNativeSetting(Nearest, "1", "windows");
                Assert.Equal("1", Environment.GetEnvironmentVariable(Nearest));
                Assert.Null(SDL.SDL_GetHint(Nearest));

                SdlPlatform.SetNativeSetting(Nearest, "1", "linux");
                Assert.Equal("1", SDL.SDL_GetHint(Nearest));

                // the user's own variable, in the environment SDL sees
                SDL.SDL_ResetHint(Nearest);
                Assert.True(set(environment, Nearest, "0", true));
                SdlPlatform.SetNativeSetting(Nearest, "1", "linux");
                Assert.Equal("0", SDL.SDL_GetHint(Nearest));
            }
            finally
            {
                unset(environment, Nearest);
                SDL.SDL_ResetHint(Nearest);
                Environment.SetEnvironmentVariable(Nearest, before);
            }
        }

        // SDL3-CS as FNA builds it does not bind these
        internal static T Sdl<T>(string export) where T : Delegate
        {
            IntPtr library = NativeLibrary.Load(NativeLibraries.FileName("SDL3", NativeLibraries.Os), typeof(FnaNativeSettingsTests).Assembly, null);

            return Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, export));
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate IntPtr GetEnvironment();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        internal delegate bool SetVariable(IntPtr environment, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string value, [MarshalAs(UnmanagedType.I1)] bool overwrite);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        internal delegate bool UnsetVariable(IntPtr environment, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    }
}
