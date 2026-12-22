using System;
using System.Runtime.InteropServices;
using ClassicUO.Input;
using FluentAssertions;
using SDL3;
using Xunit;

namespace ClassicUO.UnitTests
{
    public class PlatformSupportTests
    {
        [Theory]
        [InlineData("SDL3", true, "libSDL3.0.dylib")]
        [InlineData("FNA3D", true, "libFNA3D.0.dylib")]
        [InlineData("FAudio", true, "libFAudio.0.dylib")]
        [InlineData("SDL3", false, "libSDL3.so.0")]
        [InlineData("FNA3D", false, "libFNA3D.so.0")]
        [InlineData("FAudio", false, "libFAudio.so.0")]
        [InlineData("cuo_mp3", true, "cuo_mp3")]
        [InlineData("libc", true, "libc")]
        public void DllMap_NamesTheBundledFiles(string library, bool macOS, string expected)
        {
            DllMap.FileName(library, macOS).Should().Be(expected);
        }

        // every library the client binds loads in this process, on the architecture the tests run on
        [Theory]
        [InlineData("SDL3", "SDL_GetRevision")]
        [InlineData("FNA3D", "FNA3D_LinkedVersion")]
        [InlineData("cuo_mp3", "cuo_mp3_version")]
        public void The_Bundled_Native_Libraries_Load(string library, string export)
        {
            string file = OperatingSystem.IsWindows() ? library : DllMap.FileName(library, OperatingSystem.IsMacOS());

            if (library == "FNA3D" && !OperatingSystem.IsWindows())
            {
                // FNA3D links SDL3 by an rpath that the test host lacks; the client also loads SDL3 first (DllMap)
                NativeLibrary.Load(DllMap.FileName("SDL3", OperatingSystem.IsMacOS()), typeof(PlatformSupportTests).Assembly, null);
            }

            IntPtr handle = NativeLibrary.Load(file, typeof(PlatformSupportTests).Assembly, null);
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
