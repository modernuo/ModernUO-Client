using System;
using System.IO;
using ClassicUO.UnitTests.Ecs;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests
{
    [CollectionDefinition(nameof(SdlVideoCollection), DisableParallelization = true)]
    public class SdlVideoCollection
    {
    }

    // A hidden window of SDL's dummy driver: SDL's own rule for the minimum size, on every system.
    [Collection(nameof(SdlVideoCollection))]
    public class WindowRescaleTests
    {
        [Theory]
        // the login window: as large as its minimum
        [InlineData(1.5f, 1f, 960, 720, 640, 480)]
        [InlineData(1f, 1.5f, 640, 480, 960, 720)]
        [InlineData(2f, 1.25f, 1280, 960, 800, 600)]
        // a game window
        [InlineData(1.5f, 1f, 1800, 1200, 1200, 800)]
        [InlineData(1f, 1.5f, 1200, 800, 1800, 1200)]
        public void The_Window_And_Its_Minimum_Follow_The_Display_Scale(float from, float to, int width, int height, int newWidth, int newHeight)
        {
            const string driver = "SDL_VIDEO_DRIVER";
            SDL_SetHint(driver, "dummy");

            try
            {
                Assert.True(SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
                IntPtr window = SDL_CreateWindow("test", width, height, SDL_WindowFlags.SDL_WINDOW_HIDDEN);

                try
                {
                    Assert.NotEqual(IntPtr.Zero, window);
                    Assert.True(SDL_SetWindowMinimumSize(window, (int)(640 * from), (int)(480 * from)));

                    SDL_SetWindowPosition(window, 300, 200);
                    uint id = SDL_GetDisplayForWindow(window);
                    bool resized = false;

                    WindowSizing.Rescale(window, from, to, () =>
                    {
                        // the minimum may have made it grow; the size asked for here may be there already
                        SDL_GetWindowSize(window, out int grownWidth, out int grownHeight);
                        SDL_GetWindowPosition(window, out int x, out int y);
                        SDL_GetDisplayUsableBounds(id, out SDL_Rect display);

                        // SDL's rule. A test beside this one may hold the system's video, with a task bar, in place of the dummy's
                        if (grownWidth > display.w || grownHeight > display.h)
                        {
                            SDL_GetDisplayBounds(id, out display);
                        }

                        Assert.Equal((display.x + (display.w - grownWidth) / 2, display.y + (display.h - grownHeight) / 2), (x, y));
                        resized = SDL_SetWindowSize(window, newWidth, newHeight);
                    });

                    Assert.True(resized);

                    SDL_GetWindowSize(window, out int w, out int h);
                    SDL_GetWindowMinimumSize(window, out int minWidth, out int minHeight);
                    Assert.Equal((newWidth, newHeight), (w, h));
                    Assert.Equal(((int)(640 * to), (int)(480 * to)), (minWidth, minHeight));
                }
                finally
                {
                    SDL_DestroyWindow(window);
                    SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
                }
            }
            finally
            {
                SDL_ResetHint(driver);
            }
        }

        // the real path needs two displays of different scale: the calls and their order in the source
        [Fact]
        public void The_Display_Change_Moves_The_Adapter_Then_Rescales_With_It()
        {
            string held = Method("GameControllerDisplayGuard.cs", "private void ApplyHeldDisplayWork()", "private void RefreshDisplayOutput(");
            int adapter = held.IndexOf("ResetAdapterForWindowDisplay();"), scale = held.IndexOf("ApplyDisplayScaleChange(");
            Assert.True(adapter >= 0 && scale > adapter, "FNA centres the window on the adapter's display");

            string rescale = Method("GameController.cs", "private void ApplyDisplayScaleChange(", "IHostedGame.Exiting(");
            Assert.Contains("WindowSizing.Rescale(", rescale);
            Assert.DoesNotContain("SDL_SetWindowMinimumSize", rescale);
        }

        private static string Method(string file, string start, string next)
        {
            string source = WriteSiteScanner.StripCommentsAndStrings(File.ReadAllText(Path.Combine(WriteSiteScanner.FindRepoRoot(),
                "src", "ClassicUO.Client", file)));
            int from = source.IndexOf(start);
            Assert.True(from >= 0, $"{start} not found");
            int to = source.IndexOf(next, from);
            Assert.True(to > from, $"{next} not found");

            return source.Substring(from, to - from);
        }
    }
}
