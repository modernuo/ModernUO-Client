using System;
using System.Runtime.InteropServices;
using ClassicUO.Graphics.Fna;
using ClassicUO.Input;
using FluentAssertions;
using SDL3;
using Xunit;

namespace ClassicUO.UnitTests
{
    public class PlatformSupportTests
    {
        // every library the client binds loads in this process, on the architecture the tests run on
        [Theory]
        [InlineData("SDL3", "SDL_GetRevision")]
        [InlineData("FNA3D", "FNA3D_LinkedVersion")]
        [InlineData("cuo_mp3", "cuo_mp3_version")]
        public void The_Bundled_Native_Libraries_Load(string library, string export)
        {
            string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";
            // FNA3D links SDL3 by an rpath that the test host lacks: LoadFna3d loads SDL3 first
            IntPtr handle = library == "FNA3D"
                ? FnaDllMap.LoadFna3d()
                : NativeLibrary.Load(FnaDllMap.FileName(library, os) ?? library, typeof(PlatformSupportTests).Assembly, null);
            NativeLibrary.TryGetExport(handle, export, out _).Should().BeTrue();
        }

        [Theory]
        [InlineData(SDL.SDL_Keymod.SDL_KMOD_LCTRL, false, true)]
        [InlineData(SDL.SDL_Keymod.SDL_KMOD_LCTRL, true, true)]
        [InlineData(SDL.SDL_Keymod.SDL_KMOD_LGUI, false, false)]
        [InlineData(SDL.SDL_Keymod.SDL_KMOD_LGUI, true, true)]
        [InlineData(SDL.SDL_Keymod.SDL_KMOD_RGUI, true, true)]
        [InlineData(SDL.SDL_Keymod.SDL_KMOD_LALT, true, false)]
        [InlineData(SDL.SDL_Keymod.SDL_KMOD_NONE, true, false)]
        public void Command_Counts_As_Ctrl_On_MacOS_Only(SDL.SDL_Keymod mod, bool macOS, bool expected)
        {
            Keyboard.IsCtrl(mod, macOS).Should().Be(expected);
        }
    }
}
