using ClassicUO.Graphics.Fna;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using FluentAssertions;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests
{
    // What the client does after a lost GPU device (DeviceLostRule): keep the session, draw nothing.
    public class DeviceLostSurviveTests
    {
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

        [Theory]
        [InlineData(false, false, false, false, (int)AutomatedRunEnd.None)]
        [InlineData(false, true, true, true, (int)AutomatedRunEnd.None)]
        [InlineData(true, false, false, false, (int)AutomatedRunEnd.None)]
        [InlineData(true, true, false, false, (int)AutomatedRunEnd.Bench)]
        [InlineData(true, false, true, false, (int)AutomatedRunEnd.SessionDriver)]
        [InlineData(true, false, false, true, (int)AutomatedRunEnd.NetReplay)]
        [InlineData(true, true, true, true, (int)AutomatedRunEnd.Bench)]
        [InlineData(true, false, true, true, (int)AutomatedRunEnd.SessionDriver)]
        public void EndsAutomatedRun_AnyAutomationOnALostDevice_InteractivePlaySurvives(bool surviving, bool bench, bool sessionDriver, bool netReplay, int end)
        {
            DeviceLostRule.EndsAutomatedRun(surviving, bench, sessionDriver, netReplay).Should().Be((AutomatedRunEnd)end);
        }

        [Fact]
        public void StartsGameScene_OnALiveDevice_NeverWhileSurviving()
        {
            DeviceLostRule.StartsGameScene(false).Should().BeTrue();
            DeviceLostRule.StartsGameScene(true).Should().BeFalse();
        }

        [Theory]
        [InlineData(false, false, 1)]
        [InlineData(false, true, 1)]
        [InlineData(true, false, 1)]
        [InlineData(true, true, 12)]
        public void IdleSleepMs_LiveAsThrottled_SurvivingTheSurviveSleep(bool inactiveOrMinimized, bool throttle, int expectedLive)
        {
            DeviceLostRule.IdleSleepMs(false, inactiveOrMinimized, throttle).Should().Be(expectedLive);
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
        private static void WithLiveDevice(System.Action test)
        {
            GpuDeviceLost.ResetForTests();

            try
            {
                test();
            }
            finally
            {
                GpuDeviceLost.ResetForTests();
            }
        }

        // FnaErrorHook installed as Client.Run installs it; FNA3D's callback is entered through its native entry point
        private static void WithFnaErrorHook(System.Action test)
        {
            WithLiveDevice(() =>
            {
                FnaErrorHook.Install(GpuDeviceLost.RecordFnaLoss);

                try
                {
                    test();
                }
                finally
                {
                    FnaErrorHook.UninstallForTests();
                }
            });
        }

        private const string D3D11MapRemoved = "Could not map vertex buffer for writing! Error Code: The GPU will not respond to more commands, most likely because of an invalid command passed by the calling application. (0x887A0006)";

        [Fact]
        public void FnaCallbackLoss_ReturnsToFna3dAndIsOnlyRecorded()
        {
            WithFnaErrorHook(() =>
            {
                FnaErrorHook.Installed.Should().BeTrue();
                ClassicUO.UnitTests.Renderer.FnaErrorHookTests.InvokeNative(D3D11MapRemoved);

                GpuDeviceLost.FnaLossPending.Should().BeTrue();
                GpuDeviceLost.IsLost.Should().BeFalse();
                GpuDeviceLost.Surviving.Should().BeFalse();
                GpuSuspend.Active.Should().BeFalse();
            });
        }

        [Fact]
        public void FnaCallbackLoss_EntersSurviveAtTheSafePoint()
        {
            WithFnaErrorHook(() =>
            {
                int epoch = GpuSuspend.Epoch;
                ClassicUO.UnitTests.Renderer.FnaErrorHookTests.InvokeNative(D3D11MapRemoved);
                ClassicUO.UnitTests.Renderer.FnaErrorHookTests.InvokeNative("Could not map index buffer for writing! Error Code: 0x887A0005");

                GpuDeviceLost.TakePendingFnaLoss().Should().BeTrue();

                GpuDeviceLost.FnaLossPending.Should().BeFalse();
                GpuDeviceLost.IsLost.Should().BeTrue();
                GpuDeviceLost.Surviving.Should().BeTrue();
                GpuSuspend.Active.Should().BeTrue();
                GpuSuspend.Epoch.Should().Be(epoch + 1);
                GpuDeviceLost.TakePendingFnaLoss().Should().BeFalse(); // the second message was dropped, not queued
            });
        }

        [Fact]
        public void FnaCallbackLoss_WhileSurviving_IsRecordedAndIgnored()
        {
            WithFnaErrorHook(() =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");
                int epoch = GpuSuspend.Epoch;
                ClassicUO.UnitTests.Renderer.FnaErrorHookTests.InvokeNative(D3D11MapRemoved);

                GpuDeviceLost.TakePendingFnaLoss().Should().BeTrue();
                GpuSuspend.Epoch.Should().Be(epoch);
                GpuDeviceLost.FnaLossPending.Should().BeFalse();
            });
        }

        [Fact]
        public void TakePendingFnaLoss_NothingRecorded_DoesNothing()
        {
            WithLiveDevice(() =>
            {
                GpuDeviceLost.TakePendingFnaLoss().Should().BeFalse();
                GpuDeviceLost.IsLost.Should().BeFalse();
                GpuDeviceLost.Surviving.Should().BeFalse();
            });
        }

        [Fact]
        public void FnaCallbackLoss_InsideAnAllocationScope_IsRecordedToo()
        {
            WithFnaErrorHook(() =>
            {
                using (FnaResourceAllocation.Begin())
                {
                    ClassicUO.UnitTests.Renderer.FnaErrorHookTests.InvokeNative(D3D11MapRemoved);
                    FnaResourceAllocation.Error.Should().BeNull();
                }

                GpuDeviceLost.FnaLossPending.Should().BeTrue();
                FnaErrorHook.Error.Should().NotBe(System.IntPtr.Zero);
            });
        }

        [Fact]
        public void Report_EntersSurviveAndSuspendsUploads()
        {
            WithLiveDevice(() =>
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
            WithLiveDevice(() =>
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
            WithLiveDevice(() =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");
                GpuDeviceLost.OnDeviceRecreated();

                GpuDeviceLost.IsLost.Should().BeFalse();
                GpuDeviceLost.Surviving.Should().BeFalse();
                GpuSuspend.Active.Should().BeFalse();
            });
        }

        [Fact]
        public void Report_StartsANewSuspendEpoch()
        {
            WithLiveDevice(() =>
            {
                int before = GpuSuspend.Epoch;
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");

                GpuSuspend.Epoch.Should().Be(before + 1);
            });
        }

        [Fact]
        public void AddSprite_WhileSuspended_EmptyAtlasCreatesNoPage()
        {
            WithLiveDevice(() =>
            {
                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");
                long skipped = GpuSuspend.SkippedUploads;
                // no GraphicsDevice: creating a page would throw
                var atlas = new TextureAtlas(null, 64, 64, GfxFormat.Rgba8);

                var texture = atlas.AddSprite(new uint[16], 4, 4, out var uv);

                texture.Should().BeNull();
                uv.Should().Be(Microsoft.Xna.Framework.Rectangle.Empty);
                atlas.TexturesCount.Should().Be(0);
                GpuSuspend.SkippedUploads.Should().Be(skipped + 1);
            });
        }

        [Fact]
        public void NoteBufferUpload_CountsOnlyWhileSuspended()
        {
            WithLiveDevice(() =>
            {
                long before = GpuSuspend.BufferUploads;
                GpuSuspend.NoteBufferUpload();
                GpuSuspend.BufferUploads.Should().Be(before); // live device: nothing counted

                GpuDeviceLost.Report("test", "VK_ERROR_DEVICE_LOST");
                GpuSuspend.NoteBufferUpload();
                GpuSuspend.BufferUploads.Should().Be(before + 1);
            });
        }

        [Fact]
        public void Report_SecondLossIsIgnored()
        {
            WithLiveDevice(() =>
            {
                GpuDeviceLost.Report("first", "VK_ERROR_DEVICE_LOST");
                GpuDeviceLost.Report("second", "VK_ERROR_DEVICE_LOST");

                GpuDeviceLost.Surviving.Should().BeTrue();
            });
        }
    }
}
