using ClassicUO.Configuration;
using ClassicUO.Renderer;
using FluentAssertions;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests
{
    // device_lost_survive: what the client does after a lost GPU device (DeviceLostRule), each rule with the switch off (exit
    // 0xDEAD, as before) and on (keep the session, draw nothing).
    public class DeviceLostSurviveTests
    {
        [Fact]
        public void Setting_DefaultsOff()
        {
            new Settings().DeviceLostSurvive.Should().BeFalse();
        }

        [Theory]
        [InlineData(false, false, DeviceLostAction.Exit)]
        [InlineData(false, true, DeviceLostAction.KeepDrawing)]
        [InlineData(true, false, DeviceLostAction.Survive)]
        [InlineData(true, true, DeviceLostAction.Survive)]
        public void OnLoss_SwitchOffExits_OnSurvives(bool survive, bool noExit, DeviceLostAction expected)
        {
            DeviceLostRule.OnLoss(survive, noExit).Should().Be(expected);
        }

        [Theory]
        [InlineData(false, false, DeviceLostAction.Exit)]
        [InlineData(false, true, DeviceLostAction.KeepDrawing)]
        [InlineData(true, false, DeviceLostAction.Exit)]
        [InlineData(true, true, DeviceLostAction.Exit)]
        public void OnFnaError_ExitsUnlessNoExitWithTheSwitchOff(bool survive, bool noExit, DeviceLostAction expected)
        {
            // FNA throws after its error callback, so a surviving client can only save and exit
            DeviceLostRule.OnFnaError(survive, noExit).Should().Be(expected);
        }

        [Fact]
        public void Title_SaysWhetherTheSessionIsConnected()
        {
            DeviceLostRule.Title(true).Should().Be("Graphics device lost: still connected, close the window to log out");
            DeviceLostRule.Title(false).Should().Contain("disconnected");
        }

        [Theory]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_RESIZED)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED)]
        public void DropsEvent_DeviceResettingEventsOnlyWhileSurviving(SDL_EventType type)
        {
            DeviceLostRule.DropsEvent(false, (uint)type).Should().BeFalse();
            DeviceLostRule.DropsEvent(true, (uint)type).Should().BeTrue();
        }

        [Theory]
        [InlineData(SDL_EventType.SDL_EVENT_QUIT)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED)]
        [InlineData(SDL_EventType.SDL_EVENT_KEY_DOWN)]
        [InlineData(SDL_EventType.SDL_EVENT_MOUSE_MOTION)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_MINIMIZED)]
        public void DropsEvent_KeepsQuitInputAndOtherWindowEvents(SDL_EventType type)
        {
            DeviceLostRule.DropsEvent(false, (uint)type).Should().BeFalse();
            DeviceLostRule.DropsEvent(true, (uint)type).Should().BeFalse();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AutoReconnects_OffAsTheSetting_NeverWhileSurviving(bool reconnect)
        {
            DeviceLostRule.AutoReconnects(reconnect, false).Should().Be(reconnect);
            DeviceLostRule.AutoReconnects(reconnect, true).Should().BeFalse();
        }

        [Fact]
        public void StartsGameScene_OffAsBefore_NeverWhileSurviving()
        {
            DeviceLostRule.StartsGameScene(false).Should().BeTrue();
            DeviceLostRule.StartsGameScene(true).Should().BeFalse();
        }

        [Theory]
        [InlineData(false, false, 1)]
        [InlineData(false, true, 1)]
        [InlineData(true, false, 1)]
        [InlineData(true, true, 12)]
        public void IdleSleepMs_OffAsBefore_OnTheSurviveSleep(bool inactiveOrMinimized, bool throttle, int expectedOff)
        {
            DeviceLostRule.IdleSleepMs(false, inactiveOrMinimized, throttle).Should().Be(expectedOff);
            DeviceLostRule.IdleSleepMs(true, inactiveOrMinimized, throttle).Should().Be(DeviceLostRule.SurviveSleepMs);
            DeviceLostRule.SurviveSleepMs.Should().BeGreaterThan(1); // no busy spin
        }

        [Fact]
        public void SkipsGpuTeardown_OnlyWhileSurviving()
        {
            DeviceLostRule.SkipsGpuTeardown(false).Should().BeFalse();
            DeviceLostRule.SkipsGpuTeardown(true).Should().BeTrue();
        }
    }

    /// <summary>GpuDeviceLost's process-wide state (IsLost, Surviving, GpuSuspend): run alone.</summary>
    [CollectionDefinition(nameof(DeviceLostStateCollection), DisableParallelization = true)]
    public sealed class DeviceLostStateCollection { }

    [Collection(nameof(DeviceLostStateCollection))]
    public class DeviceLostStateTests
    {
        private static void WithSwitch(bool survive, System.Action test)
        {
            Settings saved = Settings.GlobalSettings;
            Settings.GlobalSettings = new Settings { DeviceLostSurvive = survive };
            GpuDeviceLost.ResetForTests();

            try
            {
                test();
            }
            finally
            {
                GpuDeviceLost.ResetForTests();
                Settings.GlobalSettings = saved;
            }
        }

        [Fact]
        public void Report_SwitchOff_MarksLostWithoutSurviving()
        {
            WithSwitch(false, () =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");

                GpuDeviceLost.IsLost.Should().BeTrue();
                GpuDeviceLost.Surviving.Should().BeFalse();
                GpuSuspend.Active.Should().BeFalse();
            });
        }

        [Fact]
        public void Report_SwitchOn_EntersSurviveAndSuspendsUploads()
        {
            WithSwitch(true, () =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");

                GpuDeviceLost.IsLost.Should().BeTrue();
                GpuDeviceLost.Surviving.Should().BeTrue();
                GpuSuspend.Active.Should().BeTrue();
            });
        }

        [Fact]
        public void SurviveUpdate_SetsTheTitleOnlyWhenTheConnectionStateChanges()
        {
            WithSwitch(true, () =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");

                GpuDeviceLost.SurviveUpdate(true).Should().Be(DeviceLostRule.ConnectedTitle);
                GpuDeviceLost.SurviveUpdate(true).Should().BeNull();
                GpuDeviceLost.SurviveUpdate(false).Should().Be(DeviceLostRule.DisconnectedTitle);
                GpuDeviceLost.SurviveUpdate(false).Should().BeNull();
            });
        }

        [Fact]
        public void OnDeviceRecreated_ResumesDrawingAndUploads()
        {
            WithSwitch(true, () =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");
                GpuDeviceLost.OnDeviceRecreated();

                GpuDeviceLost.IsLost.Should().BeFalse();
                GpuDeviceLost.Surviving.Should().BeFalse();
                GpuSuspend.Active.Should().BeFalse();
            });
        }

        [Fact]
        public void OnDeviceRecreated_SwitchOff_LeavesTheExitPathAlone()
        {
            WithSwitch(false, () =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");
                GpuDeviceLost.OnDeviceRecreated();

                GpuDeviceLost.IsLost.Should().BeTrue(); // nothing to resume: the client exits at the end of the frame
            });
        }

        [Fact]
        public void Report_SwitchOn_StartsANewSuspendEpoch()
        {
            WithSwitch(true, () =>
            {
                int before = GpuSuspend.Epoch;
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");

                GpuSuspend.Epoch.Should().Be(before + 1);
            });
        }

        [Fact]
        public void Report_SwitchOff_KeepsTheSuspendEpoch()
        {
            WithSwitch(false, () =>
            {
                int before = GpuSuspend.Epoch;
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");

                GpuSuspend.Epoch.Should().Be(before);
            });
        }

        [Fact]
        public void AddSprite_WhileSuspended_EmptyAtlasCreatesNoPage()
        {
            WithSwitch(true, () =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");
                long skipped = GpuSuspend.SkippedUploads;
                // no GraphicsDevice: creating a page would throw
                var atlas = new TextureAtlas(null, 64, 64, Microsoft.Xna.Framework.Graphics.SurfaceFormat.Color);

                var texture = atlas.AddSprite(new uint[16], 4, 4, out var uv);

                texture.Should().BeNull();
                uv.Should().Be(Microsoft.Xna.Framework.Rectangle.Empty);
                atlas.TexturesCount.Should().Be(0);
                GpuSuspend.SkippedUploads.Should().Be(skipped + 1);
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NoteBufferUpload_CountsOnlyWhileSuspended(bool survive)
        {
            WithSwitch(survive, () =>
            {
                long before = GpuSuspend.BufferUploads;
                GpuSuspend.NoteBufferUpload();
                GpuSuspend.BufferUploads.Should().Be(before); // live device: the off path counts nothing

                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");
                GpuSuspend.NoteBufferUpload();
                GpuSuspend.BufferUploads.Should().Be(survive ? before + 1 : before);
            });
        }

        [Fact]
        public void Report_SecondLossIsIgnored()
        {
            WithSwitch(true, () =>
            {
                GpuDeviceLost.Report("first", "VK_ERROR_DEVICE_LOST");
                GpuDeviceLost.Report("second", "VK_ERROR_DEVICE_LOST");

                GpuDeviceLost.Surviving.Should().BeTrue();
            });
        }
    }
}
