using System.Diagnostics;
using System.IO;
using System.Threading;
using MUOC.Configuration;
using MUOC.Game.Managers;
using MUOC.Graphics.Fna;
using MUOC.IO.Audio;
using MUOC.UnitTests.TestSupport;
using MUOC.Utility.Logging;
using Xunit;

namespace MUOC.UnitTests.Audio
{
    // The choice of the output, and what the sounds do with any output. What opens a device runs in a process of its own, on
    // SDL's dummy driver: nothing is heard.
    [Collection("Mp3DecoderGlobals")]
    public sealed class SoundOutputTests
    {
        private static string RunChild(string method, string driver = "dummy")
        {
            string output = ChildProcess.Run(typeof(SoundOutputTests), method,
                new Dictionary<string, string>
                {
                    ["SDL_AUDIO_DRIVER"] = driver,
                    ["SDL_VIDEO_DRIVER"] = "dummy", // FNA starts SDL's video with its first sound: a build machine has no display
                    ["SDL_VIDEODRIVER"] = "dummy" // the old name, should the machine have it set
                }, TimeSpan.FromMinutes(1));

            Assert.Contains($"{method} done", output);

            return output;
        }

        [Fact]
        public void The_Switch_Is_Off_By_Default() => Assert.False(new Settings().SdlAudio);

        [Fact]
        public void Off_UsesFna() => Assert.Contains("sound output: FNA", RunChild(nameof(OpenFna)));

        [Fact]
        public void On_UsesSdl() => Assert.Contains("sound output: SDL", RunChild(nameof(OpenSdl)));

        [Theory]
        [InlineData(nameof(OpenFnaWithoutDevice))]
        [InlineData(nameof(OpenSdlWithoutDevice))]
        public void NoAudioDevice_TurnsSoundOff_WithOneWarning(string method)
        {
            string output = RunChild(method, "no-such-driver");

            Assert.Single(output.Split('\n'), line => line.Contains("WARN", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("sound output:", output);
        }

        [Fact]
        public void AVoice_StaysPlaying_WhenItsBuffersHavePlayed_UntilStop() => RunChild(nameof(RunOutOfBuffers));

        private static ISoundOutput Open(bool sdl)
        {
            Settings.GlobalSettings = new Settings { SdlAudio = sdl };
            Log.Start(LogTypes.All);
            ISoundOutput output = AudioManager.OpenOutput();
            Assert.True(Log.Flush());

            return output;
        }

        // Process.Modules lists the loaded libraries on Windows and Linux. On macOS it lists only the main executable, so
        // neither check of FAudio is made there: the one that it is loaded would fail, the one that it is not would pass always.
        private static bool FAudioIsLoaded()
        {
            using Process self = Process.GetCurrentProcess();

            return self.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.Contains("FAudio", StringComparison.OrdinalIgnoreCase));
        }

        internal static void OpenFna()
        {
            Assert.IsType<FnaSoundOutput>(Open(false));

            if (!OperatingSystem.IsMacOS())
            {
                Assert.True(FAudioIsLoaded()); // so that the check in OpenSdl means something
            }

            Console.WriteLine($"{nameof(OpenFna)} done");
        }

        internal static void OpenSdl()
        {
            ISoundOutput output = Open(true);
            Assert.IsType<SdlSoundOutput>(output);

            using (var sound = new UOSound("s", 1, new byte[2000]))
            {
                Assert.True(sound.Play(output, 0));
                output.MasterVolume = 0;
                output.Update();
            }

            if (!OperatingSystem.IsMacOS())
            {
                Assert.False(FAudioIsLoaded());
            }

            Console.WriteLine($"{nameof(OpenSdl)} done");
        }

        internal static void OpenFnaWithoutDevice() => OpenWithoutDevice(false, nameof(OpenFnaWithoutDevice));
        internal static void OpenSdlWithoutDevice() => OpenWithoutDevice(true, nameof(OpenSdlWithoutDevice));

        private static void OpenWithoutDevice(bool sdl, string name)
        {
            Assert.Null(Open(sdl));
            var silent = new AudioManager(); // what a failed start leaves
            silent.PlaySound(1);
            silent.PlayMusic(1);
            silent.Update();
            silent.ServeOutput();

            // a sound of FNA that failed to start asks for the device again in its finalizer, and throws there
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.True(Log.Flush());
            Console.WriteLine($"{name} done");
        }

        internal static void RunOutOfBuffers()
        {
            foreach (bool sdl in new[] { false, true })
            {
                ISoundOutput output = Open(sdl);
                using ISoundVoice voice = output.CreateVoice(22050, 1);
                Assert.Equal(SoundVoiceState.Stopped, voice.State);
                voice.Submit(new byte[2206], 0, 2206); // 50 ms
                Assert.Equal(1, voice.PendingBufferCount); // also before Play
                Assert.Equal(50, voice.DurationMs(2206)); // whole milliseconds, as FNA's
                voice.Play();

                Assert.True(SpinWait.SpinUntil(() =>
                {
                    Thread.Sleep(1);
                    output.Update(); // FNA counts only here

                    return voice.PendingBufferCount == 0;
                }, 10000), $"SDL {sdl}: the buffer did not end");
                Thread.Sleep(50);
                output.Update();

                Assert.Equal(SoundVoiceState.Playing, voice.State);
                voice.Stop();
                Assert.Equal(SoundVoiceState.Stopped, voice.State);
            }

            Console.WriteLine($"{nameof(RunOutOfBuffers)} done");
        }

        [Theory]
        [InlineData(false, true, false)] // FNA's: at its duration by the clock, whatever is queued
        [InlineData(true, false, true)]
        public void AnEffectsEnd_IsTheClocksOrTheQueues(bool endsWhenDrained, bool drainedEarly, bool queuedLate)
        {
            var output = new FakeSoundOutput { EndsWhenDrained = endsWhenDrained };
            using var sound = new UOSound("s", 1, new byte[4410]); // 50 ms
            Assert.True(sound.Play(output, 1000));
            FakeSoundOutput.Voice voice = output.Voices[0];

            Assert.True(sound.IsPlaying(1000));
            Assert.Equal(queuedLate, sound.IsPlaying(1060));
            voice.PlayOut();
            Assert.Equal(drainedEarly, sound.IsPlaying(1000));
            sound.Stop();
            Assert.False(sound.IsPlaying(1000));
        }

        // Update until the track has done what it can: the worker decodes beside it
        private static bool UpdateUntil(UOMusic music, Func<bool> done) => SpinWait.SpinUntil(() =>
        {
            music.Update();

            return done();
        }, 10000);

        private static UOMusic Fixture(bool loop) => new(1, "fixture", loop,
            () => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "IO", "Fixtures", "seam-noise.mp3")), "test");

        [Fact]
        public void Music_IsNotFlushedBetweenBuffers()
        {
            var output = new FakeSoundOutput();
            using UOMusic music = Fixture(loop: false);
            Assert.True(music.Play(output, 0));
            Assert.True(UpdateUntil(music, () => output.Voices.Count == 1 && output.Voices[0].Submits > 0));
            FakeSoundOutput.Voice voice = output.Voices[0];
            int flushedAt = 0, submits = 0;

            Assert.True(UpdateUntil(music, () =>
            {
                if (voice.Flushes > 0 && flushedAt == 0)
                {
                    flushedAt = voice.Submits;
                }

                if (voice.PendingBufferCount > 0)
                {
                    submits = voice.Submits;
                    voice.PlayOut();
                }

                return voice.State == SoundVoiceState.Stopped;
            }));

            Assert.True(submits > 3, $"{submits} buffers");
            Assert.Equal(submits, flushedAt); // at the end of the track, after its last buffer
        }

        [Fact]
        public void Music_SaysHowLongTheLoopMaySleep_FromWhatIsStillQueued()
        {
            var output = new FakeSoundOutput();
            using UOMusic music = Fixture(loop: true);
            Assert.True(music.Play(output, 0));
            Assert.Equal(0, music.MsUntilUpdateNeeded());
            Assert.True(UpdateUntil(music, () => output.Voices.Count == 1 && output.Voices[0].PendingBufferCount == 3));
            FakeSoundOutput.Voice voice = output.Voices[0];

            Assert.Equal(voice.DurationMs(voice.Queued.First()), music.MsUntilUpdateNeeded());
            voice.PlayOut();
            Assert.Equal(0, music.MsUntilUpdateNeeded());
            voice.PlayOut();
            Assert.False(music.Starved);
            voice.PlayOut();
            Assert.True(music.Starved);
            Assert.Equal(0, voice.Flushes);
        }
    }
}
