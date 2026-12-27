// SPDX-License-Identifier: BSD-2-Clause

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using ClassicUO.Game.Managers;
using ClassicUO.IO.Audio;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Utility.Logging;
using SDL3;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Audio
{
    // Each in a process of its own, on SDL's dummy driver: nothing is heard. Most of them pause the device and read the stream
    // themselves, as the device's thread would, so no clock has a say.
    public sealed class SdlSoundOutputTests
    {
        private static void RunChild(string method)
        {
            string output = ChildProcess.Run(typeof(SdlSoundOutputTests), method,
                new Dictionary<string, string> { [SDL_HINT_AUDIO_DRIVER] = "dummy" }, TimeSpan.FromMinutes(1));

            Assert.Contains($"{method} done", output);
        }

        [Fact]
        public void Pending_CountsBuffers_AndFallsAsTheyPlay() => RunChild(nameof(Pending));

        [Fact]
        public void AFlushAfterTheQueueRanDry_LeavesTheLastFramesPending() => RunChild(nameof(DrainThenFlush));

        [Fact]
        public void Stop_DropsWhatIsQueued() => RunChild(nameof(StopDrops));

        [Fact]
        public void StopThenSubmitThenPlay_PlaysOnlyTheNewBuffer() => RunChild(nameof(StopSubmitPlay));

        [Fact]
        public void AOneShotEffect_IsFlushed_SoItsTailIsHeard() => RunChild(nameof(OneShot));

        [Fact]
        public void AnEffect_Ends_WhenItsQueueHasDrained_NotByTheGamesClock() => RunChild(nameof(EffectEnd));

        [Fact]
        public void AnEffect_IsHeardToItsEnd_WhateverTheTurnsOfTheGame() => RunChild(nameof(EffectsThroughTheManager));

        [Fact]
        public void AnEffect_DoesNotEnd_WhileSdlStillHasOutput() => RunChild(nameof(EffectTail));

        [Fact]
        public void AnEffect_OnADeviceThatTakesNothing_EndsByAClockThatKeepsGoing() => RunChild(nameof(EffectLimit));

        [Fact]
        public void Music_IsNotFlushedBetweenBuffers() => RunChild(nameof(NoSeam));

        [Fact]
        public void Music_ThatEndsDuringAnUpdate_IsStillFlushed() => RunChild(nameof(EndDuringUpdate));

        [Fact]
        public void VolumeAndMaster_AreIndependent() => RunChild(nameof(Volumes));

        [Fact]
        public void SubmitCopies_TheBufferMayBeReused() => RunChild(nameof(Copies));

        [Fact]
        public void AStoppedOrDisposedVoice_IsUnbound() => RunChild(nameof(Unbound));

        [Fact]
        public void DefaultDeviceChange_KeepsPlaying() => RunChild(nameof(OtherDevice));

        [Fact]
        public void SteadyMusicFeeding_AllocatesNothing() => RunChild(nameof(SteadyMusic));

        [Fact]
        public void AFailingSdlCall_IsLoggedOnce_PerOutput()
        {
            string output = ChildProcess.Run(typeof(SdlSoundOutputTests), nameof(Failures),
                new Dictionary<string, string> { [SDL_HINT_AUDIO_DRIVER] = "dummy" }, TimeSpan.FromMinutes(1));

            Assert.Contains($"{nameof(Failures)} done", output);

            foreach (string call in new[]
                     { nameof(SDL_PutAudioStreamData), nameof(SDL_BindAudioStream), nameof(SDL_SetAudioStreamGain), nameof(SDL_SetAudioDeviceGain) })
            {
                Assert.True(output.Split($"sdl_audio: {call} failed: ").Length == 2, $"{call} not logged exactly once: {output}");
            }

            Assert.Contains("partial sample frames", output); // SDL's own words
        }

        // ------------------------------------------------------------------ in the child

        private const int Rate = 22050;

        /// <summary>Also gives the voice of a sound, which keeps it to itself.</summary>
        private sealed class Output : ISoundOutput
        {
            public readonly SdlSoundOutput Sdl;
            public SdlSoundOutput.Voice Last;

            public Output(bool paused)
            {
                Sdl = SdlSoundOutput.TryOpen(out string error);
                Assert.True(Sdl != null, error);
                Assert.Equal("dummy", SDL_GetCurrentAudioDriver());

                if (paused)
                {
                    Assert.True(SDL_PauseAudioDevice(Sdl.Device));
                }
            }

            public ISoundVoice CreateVoice(int frequency, int channels) => Last = (SdlSoundOutput.Voice)Sdl.CreateVoice(frequency, channels);
            public float MasterVolume { set => Sdl.MasterVolume = value; }
            public void Update() => Sdl.Update();
        }

        private static byte[] Constant(int samples, float level)
        {
            var pcm = new short[samples];
            Array.Fill(pcm, (short)(level * 32768));

            return MemoryMarshal.AsBytes(pcm.AsSpan()).ToArray();
        }

        /// <summary>What the device would get next: the left channel of up to <paramref name="frames"/> frames.</summary>
        private static unsafe float[] Read(SdlSoundOutput.Voice voice, int frames = int.MaxValue)
        {
            Assert.True(SDL_GetAudioStreamFormat(voice.Stream, out _, out SDL_AudioSpec spec));
            int sample = spec.format == SDL_AudioFormat.SDL_AUDIO_F32 ? 4 : 2, frame = sample * spec.channels;
            var bytes = new byte[Math.Min(frames, SDL_GetAudioStreamAvailable(voice.Stream) / frame + 1000) * frame];
            int got;

            fixed (byte* p = bytes)
            {
                got = SDL_GetAudioStreamData(voice.Stream, (IntPtr)p, bytes.Length);
            }

            Assert.True(got >= 0, SDL_GetError());

            return Enumerable.Range(0, got / frame)
                .Select(i => sample == 4 ? BitConverter.ToSingle(bytes, i * frame) : BitConverter.ToInt16(bytes, i * frame) / 32768f).ToArray();
        }

        private static void WaitUntil(Func<bool> done, string what) => Assert.True(SpinWait.SpinUntil(() =>
        {
            Thread.Sleep(1);

            return done();
        }, 10000), what);

        internal static void Failures()
        {
            Log.Start(LogTypes.Warning);
            var output = new Output(paused: true);
            using ISoundVoice voice = output.CreateVoice(Rate, 1);
            using ISoundVoice other = output.CreateVoice(Rate, 1); // the output's one line covers all its voices
            var pcm = new byte[4];

            foreach (ISoundVoice v in new[] { voice, voice, other })
            {
                v.Submit(pcm, 0, 3); // half a sample
                v.Volume = -1;
            }

            Assert.Equal(0, voice.PendingBufferCount);
            SDL_CloseAudioDevice(output.Sdl.Device);

            foreach (ISoundVoice v in new[] { voice, voice, other })
            {
                v.Play();
                output.MasterVolume = 1;
            }

            Assert.Equal(SoundVoiceState.Stopped, voice.State);
            Assert.True(Log.Flush());
            Console.WriteLine($"{nameof(Failures)} done");
        }

        internal static void Pending()
        {
            var output = new Output(paused: true);
            using ISoundVoice voice = output.CreateVoice(Rate, 1);
            SdlSoundOutput.Voice sdl = output.Last;
            int[] frames = { 2205, 441, 1103 };

            foreach (int length in frames)
            {
                voice.Submit(Constant(length, 0.25f), 0, length * 2);
            }

            Assert.Equal(3, voice.PendingBufferCount);
            voice.Play();
            Assert.Equal(3, voice.PendingBufferCount);
            SDL_GetAudioStreamFormat(sdl.Stream, out _, out SDL_AudioSpec device);
            Assert.Equal(2 * Rate, device.freq); // the stream resamples, so it holds frames back

            Read(sdl, 2 * 2205 - 40);
            Assert.Equal(3, voice.PendingBufferCount);
            Read(sdl, 80);
            Assert.Equal(2, voice.PendingBufferCount);
            Read(sdl, 2 * 441);
            Assert.Equal(1, voice.PendingBufferCount);
            Read(sdl);
            Assert.True(SDL_GetAudioStreamQueued(sdl.Stream) > 0); // held back, but nothing more plays: that is starved
            Assert.Equal(0, voice.PendingBufferCount);

            voice.Submit(Constant(1000, 0.25f), 0, 2000); // the count goes on from there
            Assert.Equal(1, voice.PendingBufferCount);
            Read(sdl, 1000);
            Assert.Equal(1, voice.PendingBufferCount);
            Read(sdl);
            Assert.Equal(0, voice.PendingBufferCount);

            // and with the device's thread
            for (int i = 0; i < 3; i++)
            {
                voice.Submit(Constant(1000 * (i + 1), 0.25f), 0, 2000 * (i + 1));
            }

            Assert.Equal(3, voice.PendingBufferCount);
            Assert.True(SDL_ResumeAudioDevice(output.Sdl.Device));
            int last = 3;
            WaitUntil(() =>
            {
                int now = voice.PendingBufferCount;
                Assert.InRange(now, 0, last);
                last = now;

                return now == 0;
            }, "the buffers did not end");
            Console.WriteLine($"{nameof(Pending)} done");
        }

        // music whose decoder says "that was the end" only after the last buffer has run dry
        internal static void DrainThenFlush()
        {
            var output = new Output(paused: true);
            using ISoundVoice voice = output.CreateVoice(Rate, 1);
            voice.Submit(Constant(8192, 0.25f), 0, 2 * 8192);
            voice.Play();
            int heard = Read(output.Last).Length;
            Assert.InRange(heard, 1, 2 * 8192 - 1); // it resamples, so it holds frames back
            Assert.Equal(0, voice.PendingBufferCount); // dry: music must see that

            voice.Flush();
            Assert.Equal(1, voice.PendingBufferCount);
            Assert.Equal(2 * 8192, heard + Read(output.Last).Length);
            Assert.Equal(0, voice.PendingBufferCount);
            Console.WriteLine($"{nameof(DrainThenFlush)} done");
        }

        internal static void StopDrops()
        {
            var output = new Output(paused: true);
            using ISoundVoice voice = output.CreateVoice(Rate, 1);
            voice.Submit(Constant(1000, 0.25f), 0, 2000);
            voice.Submit(Constant(500, 0.25f), 0, 1000);
            voice.Play();
            voice.Stop();
            Assert.Equal(0, voice.PendingBufferCount);
            Assert.Equal(0, SDL_GetAudioStreamQueued(output.Last.Stream));
            Assert.Equal(SoundVoiceState.Stopped, voice.State);

            voice.Submit(Constant(500, 0.25f), 0, 1000); // never played
            voice.Stop();
            Assert.Equal(0, voice.PendingBufferCount);
            Console.WriteLine($"{nameof(StopDrops)} done");
        }

        internal static void StopSubmitPlay()
        {
            var output = new Output(paused: true);
            using ISoundVoice voice = output.CreateVoice(Rate, 1);
            voice.Submit(Constant(3000, 0.9f), 0, 6000);
            voice.Play();
            Assert.Equal(500, Read(output.Last, 500).Length);
            voice.Stop();

            voice.Submit(Constant(1000, 0.25f), 0, 2000);
            voice.Flush();
            voice.Play();
            Assert.Equal(1, voice.PendingBufferCount);
            float[] heard = Read(output.Last);
            Assert.Equal(2000, heard.Length);
            Assert.InRange(heard.Max(), 0.2f, 0.4f); // the resampler overshoots a little at the edges
            Assert.Equal(0.25f, heard[1000], 3);
            Assert.Equal(0, voice.PendingBufferCount);
            Console.WriteLine($"{nameof(StopSubmitPlay)} done");
        }

        internal static void OneShot()
        {
            var output = new Output(paused: true);
            const int Frames = 2205;
            using var sound = new UOSound("s", 1, Constant(Frames, 0.25f));
            Assert.True(sound.Play(output, 0));
            Assert.Equal(2 * Frames, Read(output.Last).Length);
            Assert.Equal(0, SDL_GetAudioStreamQueued(output.Last.Stream));

            // and through the device
            using var heard = new Recorder(output.Sdl.Device);
            Assert.True(sound.Play(output, 10000));
            Assert.True(SDL_ResumeAudioDevice(output.Sdl.Device));
            WaitUntil(() => heard.Count > 0 && output.Last.PendingBufferCount == 0 && heard.Last == 0, "the sound did not end");
            Assert.InRange(heard.Count, 2 * Frames - 2, 2 * Frames + 2);
            Console.WriteLine($"{nameof(OneShot)} done");
        }

        internal static void EffectEnd()
        {
            var output = new Output(paused: true);
            const int Frames = 2205; // 100 ms
            using var sound = new UOSound("s", 1, Constant(Frames, 0.25f));
            Assert.True(sound.Play(output, 1000));
            Assert.True(sound.IsPlaying(1000));
            Assert.Equal(1100, sound.DurationTime);
            Assert.True(sound.IsPlaying(1101)); // the device has taken nothing yet
            Read(output.Last, 2 * Frames - 20);
            Assert.True(sound.IsPlaying(1200)); // the last frames
            Assert.Equal(20, Read(output.Last).Length);
            Assert.False(sound.IsPlaying(1050)); // all of it is out, whatever the clock says
            Assert.True(sound.IsActive); // until Stop, as before

            Assert.True(sound.Play(output, 5000));
            sound.Stop();
            Assert.False(sound.IsPlaying(5000));
            Console.WriteLine($"{nameof(EffectEnd)} done");
        }

        /// <summary>The device's rate, which the dummy driver does not let us choose. The voice is left unbound, to be read by hand.</summary>
        private static void FarEnd(SdlSoundOutput.Voice voice, int rate)
        {
            SDL_UnbindAudioStream(voice.Stream); // a bound stream refuses it from outside
            Assert.True(SDL_GetAudioStreamFormat(voice.Stream, out SDL_AudioSpec source, out SDL_AudioSpec far));
            far.freq = rate;
            Assert.True(SDL_SetAudioStreamFormat(voice.Stream, ref source, ref far), SDL_GetError());
        }

        // 941 frames are 2048.4 at 48 kHz: after 2048 all input is taken and one frame is left
        internal static void EffectTail()
        {
            var output = new Output(paused: true);
            using var sound = new UOSound("s", 1, Constant(941, 0.25f));
            Assert.True(sound.Play(output, 1000));
            FarEnd(output.Last, 48000);

            Assert.Equal(2048, Read(output.Last, 2048).Length);
            Assert.Equal(0, SDL_GetAudioStreamQueued(output.Last.Stream));
            Assert.True(SDL_GetAudioStreamAvailable(output.Last.Stream) > 0);
            Assert.Equal(1, output.Last.PendingBufferCount);
            Assert.True(sound.IsPlaying(1000));

            Assert.Single(Read(output.Last));
            Assert.Equal(0, output.Last.PendingBufferCount);
            Assert.False(sound.IsPlaying(1000));
            Console.WriteLine($"{nameof(EffectTail)} done");
        }

        // The game's clock is credited half a second at most for one turn and stops at uint.MaxValue, so it has no say
        internal static void EffectLimit()
        {
            var output = new Output(paused: true);
            const int Frames = 2205; // 100 ms
            double limit = 100 + UOSound.LongestDelayMs;
            using var sound = new UOSound("s", 1, Constant(Frames, 0.25f));
            var clock = Stopwatch.StartNew();
            Assert.True(sound.Play(output, uint.MaxValue - 1000));
            Assert.True(sound.IsPlaying(uint.MaxValue));

            // a game thread that stalled: far more time has passed than its clock says
            Thread.Sleep(3000);
            Assert.True(sound.IsPlaying(uint.MaxValue));
            double refused = clock.Elapsed.TotalMilliseconds;
            Assert.False(sound.Play(output, 0)); // the replay delay: no new start of the limit
            WaitUntil(() => !sound.IsPlaying(uint.MaxValue - 1000), "the effect did not end");
            Assert.InRange(clock.Elapsed.TotalMilliseconds, limit, refused + limit - 1);

            // a new play starts it again
            sound.Stop();
            Assert.True(sound.Play(output, uint.MaxValue));
            Assert.True(sound.IsPlaying(uint.MaxValue));
            Console.WriteLine($"{nameof(EffectLimit)} done");
        }

        // the client's own Update removes the sounds; its turns come fast, or seldom as when the event loop sleeps
        internal static void EffectsThroughTheManager()
        {
            var output = new Output(paused: false);
            using var heard = new Recorder(output.Sdl.Device);
            var manager = new AudioManager();
            typeof(AudioManager).GetField("_output", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, output);
            var playing = (LinkedList<UOSound>)typeof(AudioManager).GetField("_currentSounds", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager);
            const int Frames = 2205;
            var clock = Stopwatch.StartNew();

            foreach (int turn in new[] { 1, 1, 1, 1, 1, 1, 1, 1, 7, 16, 60, 400 })
            {
                using var sound = new UOSound("s", 1, Constant(Frames, 0.25f));
                int before = heard.Count;
                Time.Ticks = 1000 + (uint)clock.ElapsedMilliseconds;
                Assert.True(sound.Play(output, Time.Ticks));
                sound.AddToPlaying(playing);

                while (playing.Count > 0)
                {
                    Assert.True(clock.ElapsedMilliseconds < 40000, "a sound did not end");
                    Thread.Sleep(turn);
                    Time.Ticks = 1000 + (uint)clock.ElapsedMilliseconds;
                    manager.Update();
                }

                Assert.False(sound.IsActive);
                WaitUntil(() => heard.Last == 0, "heard after its end");
                Assert.InRange(heard.Count - before, 2 * Frames - 2, 2 * Frames + 2);
            }

            using var steady = new UOSound("s", 1, Constant(30 * Rate, 0.25f));
            Assert.True(steady.Play(output, Time.Ticks));
            steady.AddToPlaying(playing);
            AllocationAssert.Zero(manager.Update, operationsPerBatch: 100);
            Assert.Single(playing);
            Console.WriteLine($"{nameof(EffectsThroughTheManager)} done");
        }

        internal static void NoSeam()
        {
            var output = new Output(paused: true);
            var tone = new short[3 * 700];

            for (int i = 0; i < tone.Length; i++)
            {
                tone[i] = (short)(10000 * Math.Sin(i * 0.2));
            }

            byte[] pcm = MemoryMarshal.AsBytes(tone.AsSpan()).ToArray();

            float[] Play(int parts, bool flush)
            {
                using ISoundVoice voice = output.CreateVoice(Rate, 1);
                var heard = new List<float>();
                int size = pcm.Length / parts;

                for (int at = 0; at < pcm.Length; at += size)
                {
                    voice.Submit(pcm, at, size);

                    if (flush || at + size == pcm.Length)
                    {
                        voice.Flush();
                    }

                    voice.Play();
                    heard.AddRange(Read(output.Last)); // runs dry before the next buffer
                }

                return heard.ToArray();
            }

            float[] whole = Play(1, false);
            Assert.Equal(2 * tone.Length, whole.Length);
            Assert.Equal(whole, Play(3, false));
            Assert.NotEqual(whole, Play(3, true)); // what the flush would do
            Console.WriteLine($"{nameof(NoSeam)} done");
        }

        // the decoder says "that was the end" in the middle of an Update, when the voice has run dry
        internal static void EndDuringUpdate()
        {
            var output = new Output(paused: true);
            var opened = new ManualResetEventSlim();
            var held = new ManualResetEventSlim();
            using var music = new UOMusic(1, "fixture", true, () =>
            {
                opened.Wait();

                return File.OpenRead(Path.Combine(Path.GetDirectoryName(typeof(SdlSoundOutputTests).Assembly.Location)!, "IO", "Fixtures", "seam-noise.mp3"));
            }, "test");
            Assert.True(music.Play(output, 0));
            var stream = (MusicStream)typeof(UOMusic).GetField("m_Stream", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(music);
            int fills = 0;
            stream.TestAfterFill = _ =>
            {
                if (++fills == 2)
                {
                    held.Wait(); // one buffer is all the game thread gets
                }
            };
            opened.Set();
            WaitUntil(() =>
            {
                music.Update();

                return output.Last?.SubmittedBytes > 0;
            }, "the music did not start");

            FarEnd(output.Last, 48000); // a stream that resamples holds frames back
            Read(output.Last);
            Assert.Equal(0, output.Last.PendingBufferCount);
            Assert.True(SDL_GetAudioStreamQueued(output.Last.Stream) > 0);

            music.TestAfterFlush = s => typeof(MusicStream).GetField("_ended", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(s, true);
            music.Update();
            Assert.Equal(SoundVoiceState.Playing, output.Last.State); // not stopped with frames it never flushed
            music.Update();
            Assert.NotEmpty(Read(output.Last));
            music.Update();
            Assert.Equal(SoundVoiceState.Stopped, output.Last.State);
            held.Set();
            Console.WriteLine($"{nameof(EndDuringUpdate)} done");
        }

        internal static void Volumes()
        {
            var output = new Output(paused: false);
            using var heard = new Recorder(output.Sdl.Device);
            using ISoundVoice voice = output.CreateVoice(Rate, 1);
            void Hears(float level) => WaitUntil(() => Math.Abs(heard.Last - level) < 0.001f, $"{level} expected, {heard.Last} heard");

            voice.Submit(Constant(30 * Rate, 0.5f), 0, 60 * Rate);
            voice.Volume = 0.5f; // before Play
            voice.Play();
            Hears(0.25f);
            output.MasterVolume = 0;
            Hears(0);
            voice.Volume = 0.25f;
            Thread.Sleep(60);
            Hears(0);
            output.MasterVolume = 1;
            Hears(0.125f);

            using ISoundVoice other = output.CreateVoice(Rate, 1);
            other.Submit(Constant(30 * Rate, 0.5f), 0, 60 * Rate);
            other.Play();
            Hears(0.625f); // its own volume is still 1
            voice.Stop();
            voice.Submit(Constant(30 * Rate, 0.5f), 0, 60 * Rate);
            voice.Play();
            Hears(0.625f); // a stop keeps the volume
            Console.WriteLine($"{nameof(Volumes)} done");
        }

        internal static void Copies()
        {
            var output = new Output(paused: true);

            foreach (int samples in new[] { 1000, 50000 }) // SDL takes 64 KiB and more another way
            {
                using ISoundVoice voice = output.CreateVoice(Rate, 1);
                byte[] pcm = Constant(samples, 0.25f);
                voice.Submit(pcm, 0, pcm.Length);
                Array.Clear(pcm);
                voice.Flush();
                voice.Play();
                float[] heard = Read(output.Last);
                Assert.Equal(2 * samples, heard.Length);
                Assert.All(heard.Skip(50).SkipLast(50), v => Assert.Equal(0.25f, v, 3));
            }

            Console.WriteLine($"{nameof(Copies)} done");
        }

        internal static void Unbound()
        {
            var output = new Output(paused: false);
            using var heard = new Recorder(output.Sdl.Device);
            ISoundVoice voice = output.CreateVoice(Rate, 1);
            IntPtr stream = output.Last.Stream;
            Assert.Equal(0u, SDL_GetAudioStreamDevice(stream));
            voice.Submit(Constant(30 * Rate, 0.5f), 0, 60 * Rate);
            voice.Play();
            Assert.Equal(output.Sdl.Device, SDL_GetAudioStreamDevice(stream));
            voice.Stop();
            Assert.Equal(0u, SDL_GetAudioStreamDevice(stream));

            voice.Submit(Constant(30 * Rate, 0.5f), 0, 60 * Rate);
            voice.Play();
            WaitUntil(() => heard.Last > 0.4f, "not heard");
            voice.Dispose();
            voice.Dispose();
            Assert.True(voice.IsDisposed);
            WaitUntil(() => heard.Last == 0, "heard after its end");
            Assert.Throws<ObjectDisposedException>(voice.Play); // as FNA's; never the freed stream
            Assert.Throws<ObjectDisposedException>(voice.Stop);
            Assert.Throws<ObjectDisposedException>(() => voice.State);
            Assert.Throws<ObjectDisposedException>(() => voice.PendingBufferCount);
            Assert.Throws<ObjectDisposedException>(() => voice.Volume = 1);
            Assert.Throws<ObjectDisposedException>(() => voice.Submit(new byte[2], 0, 2));
            Console.WriteLine($"{nameof(Unbound)} done");
        }

        // The dummy driver has one device, so the change itself cannot happen here. SDL moves a device that was opened as the
        // default one, and what a voice sees of it is another format at the far end of its stream.
        internal static void OtherDevice()
        {
            var output = new Output(paused: true);
            Assert.Equal(0xFFFFFFFFu, SdlSoundOutput.DefaultPlayback); // SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, not one device's id
            using ISoundVoice voice = output.CreateVoice(Rate, 1);
            IntPtr stream = output.Last.Stream;
            voice.Submit(Constant(1000, 0.25f), 0, 2000);
            voice.Submit(Constant(1000, 0.25f), 0, 2000);
            voice.Flush();
            voice.Play();
            Assert.Equal(1000, Read(output.Last, 1000).Length);

            SDL_UnbindAudioStream(stream); // a bound stream refuses it from outside
            Assert.True(SDL_GetAudioStreamFormat(stream, out SDL_AudioSpec source, out SDL_AudioSpec far));
            (far.freq, far.channels, far.format) = (48000, 6, SDL_AudioFormat.SDL_AUDIO_F32);
            Assert.True(SDL_SetAudioStreamFormat(stream, ref source, ref far), SDL_GetError());

            Assert.Equal(2, voice.PendingBufferCount);
            float[] rest = Read(output.Last);
            Assert.InRange(rest.Length, 1500 * 48000 / Rate - 20, 1500 * 48000 / Rate + 20);
            Assert.Equal(0.25f, rest[1500], 3);
            Assert.Equal(0, voice.PendingBufferCount);
            Assert.Equal(SoundVoiceState.Playing, voice.State);
            Console.WriteLine($"{nameof(OtherDevice)} done");
        }

        internal static void SteadyMusic()
        {
            SDL_SetHint(SDL_HINT_AUDIO_DUMMY_TIMESCALE, "0.05"); // 20 times as fast
            var output = new Output(paused: false);
            using var music = new UOMusic(1, "fixture", true,
                () => File.OpenRead(Path.Combine(Path.GetDirectoryName(typeof(SdlSoundOutputTests).Assembly.Location)!, "IO", "Fixtures", "seam-noise.mp3")), "test");
            Assert.True(music.Play(output, 0));
            WaitUntil(() =>
            {
                music.Update();

                return output.Last?.PendingBufferCount == 3;
            }, "the music did not start");

            void FeedOneBuffer()
            {
                long submitted = output.Last.SubmittedBytes;

                while (output.Last.SubmittedBytes == submitted)
                {
                    Thread.Sleep(1);
                    music.Volume = 0.5f; // AudioManager sets it every frame
                    music.Update();
                    output.Update();
                    _ = music.MsUntilUpdateNeeded();
                    _ = music.Starved;
                }
            }

            AllocationAssert.Zero(FeedOneBuffer, operationsPerBatch: 10);
            Console.WriteLine($"{nameof(SteadyMusic)} done");
        }

        /// <summary>What leaves the mix: the left channel, before the device.</summary>
        private sealed unsafe class Recorder : IDisposable
        {
            private readonly uint _device;
            private readonly SDL_AudioPostmixCallback _callback; // SDL has only a pointer to it
            private int _count;
            private float _last;

            public Recorder(uint device)
            {
                _device = device;
                _callback = Mixed;
                Assert.True(SDL_SetAudioPostmixCallback(device, _callback, IntPtr.Zero));
            }

            /// <summary>The frames that were not silent.</summary>
            public int Count => Volatile.Read(ref _count);

            /// <summary>The newest frame.</summary>
            public float Last => Volatile.Read(ref _last);

            private void Mixed(IntPtr userdata, SDL_AudioSpec* spec, float* buffer, int length)
            {
                int channels = spec->channels, frames = length / sizeof(float) / channels, loud = 0;

                for (int i = 0; i < frames; i++)
                {
                    loud += Math.Abs(buffer[i * channels]) > 0.01f ? 1 : 0;
                }

                Volatile.Write(ref _count, _count + loud);
                Volatile.Write(ref _last, buffer[(frames - 1) * channels]);
            }

            public void Dispose() => SDL_SetAudioPostmixCallback(_device, null, IntPtr.Zero);
        }
    }
}
