// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using SDL3;
using Xunit;
using static ClassicUO.UnitTests.Graphics.GpuDevice;

namespace ClassicUO.UnitTests.Graphics
{
    [Collection(nameof(GpuDeviceCollection))]
    public sealed class SdlPlatformTests
    {
        private const string Warp = "SDL_MOUSE_EMULATE_WARP_WITH_RELATIVE", Minimize = "SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS",
            Background = "SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS";

        // counts as SDL does: a part ends with its last user
        private sealed class RecordedSdl : SdlPlatform.ISdlStart
        {
            public readonly List<string> Calls = new();
            public int Users;
            public bool Fails;
            public Action Exit;

            public string Error => "no display";
            public string VideoDriver => "x11";
            public SDL.SDL_InitFlags WasInit(SDL.SDL_InitFlags parts) => Users > 0 ? parts : 0;
            public void SetMainReady() => Calls.Add("ready");
            public void SetHint(string name, string value) => Calls.Add($"{name}={value}");
            public void AtExit(Action action) => Exit += action;

            public bool Init(SDL.SDL_InitFlags parts)
            {
                Calls.Add($"init {parts}");
                Users += Fails ? 0 : 1;

                return !Fails;
            }

            public void Quit(SDL.SDL_InitFlags parts)
            {
                Calls.Add($"quit {parts}");
                Users--;
            }
        }

        [Fact]
        public void Platform_StartsVideoAndGamepads_Once()
        {
            var sdl = new RecordedSdl();
            var platform = new SdlPlatform.Starter(sdl);
            platform.Start();
            platform.Start();

            Assert.Equal(new[] { "ready", "init SDL_INIT_VIDEO, SDL_INIT_GAMEPAD" }, sdl.Calls.Take(2));
            Assert.Single(sdl.Calls, c => c.StartsWith("init"));
            Assert.Contains($"{Background}=1", sdl.Calls);

            sdl.Exit();
            Assert.Equal("quit SDL_INIT_VIDEO, SDL_INIT_GAMEPAD", sdl.Calls[^1]);
            Assert.Equal(0, sdl.Users);
        }

        [Fact]
        public void APlatformThatFnaStarted_IsNeitherStartedAgainNorEnded()
        {
            var sdl = new RecordedSdl { Users = 1 };
            new SdlPlatform.Starter(sdl).Start();

            Assert.Empty(sdl.Calls);
            Assert.Null(sdl.Exit);
        }

        [Fact]
        public void AStartThatFailed_SaysWhy_AndCanBeTriedAgain()
        {
            var sdl = new RecordedSdl { Fails = true };
            var platform = new SdlPlatform.Starter(sdl);

            Assert.Contains("no display", Assert.Throws<InvalidOperationException>(platform.Start).Message);
            Assert.Null(sdl.Exit);

            sdl.Fails = false;
            platform.Start();
            Assert.Equal(1, sdl.Users);
        }

        [Theory]
        [InlineData("windows", "windows", $"{Warp}=0 {Minimize}=1 {Background}=1")]
        [InlineData("osx", "cocoa", $"{Warp}=0 {Background}=1")]
        [InlineData("linux", "x11", $"{Warp}=0 {Background}=1")]
        [InlineData("linux", "wayland", $"{Background}=1")]
        public void Platform_SetsTheHintsFnaSet(string os, string videoDriver, string expected) =>
            Assert.Equal(expected, string.Join(" ", SdlPlatform.Hints(os, videoDriver).Select(h => $"{h.Name}={h.Value}")));

        // FNA's own start, read from its source: a hint that an update adds or changes shows here
        [Fact]
        public void Fna_SetsTheseHints_AndOneForPhones()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "ClassicUO.sln"))) root = Directory.GetParent(root)!.FullName;
            string source = File.ReadAllText(Path.Combine(root, "external", "FNA", "src", "FNAPlatform", "SDL3_FNAPlatform.cs"));
            string start = source[source.IndexOf("if (!SDL.SDL_Init(")..source.IndexOf("public static void ProgramExit")];

            Assert.Equal(SdlPlatform.Hints("windows", "windows").Select(h => $"{h.Name}={h.Value}").Append("SDL_ORIENTATIONS=LandscapeLeft LandscapeRight Portrait"),
                Regex.Matches(start, @"SDL_SetHint\(\s*SDL\.SDL_HINT_(\w+),\s*""([^""]*)""").Select(m => $"SDL_{m.Groups[1]}={m.Groups[2]}"));
        }

        // the real SDL, in whichever order this process starts the two
        [DeviceFact]
        public void BesideFnasStart_VideoAndGamepadsRun_WithTheHints() => OnWindowThread(() =>
        {
            FnaHost.StartPlatform();
            SdlPlatform.Start();

            Assert.Equal(SdlPlatform.Parts, SDL.SDL_WasInit(SdlPlatform.Parts) & SdlPlatform.Parts);
            // a window that another test closed has turned that one off
            Assert.All(SdlPlatform.Hints(NativeLibraries.Os, SDL.SDL_GetCurrentVideoDriver()).Where(h => h.Name != Minimize),
                h => Assert.Equal(h.Value, SDL.SDL_GetHint(h.Name)));
        });
    }
}
