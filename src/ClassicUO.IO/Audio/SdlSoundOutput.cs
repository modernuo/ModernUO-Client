// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Utility.Logging;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using static SDL3.SDL;

namespace ClassicUO.IO.Audio
{
    /// <summary>sdl_audio: one playback device of SDL3, which mixes one stream per voice.</summary>
    public sealed class SdlSoundOutput : ISoundOutput
    {
        // SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, which the bindings lack. Opened as this one and not by the id of a device, SDL
        // moves us along when the system's default changes or the device goes away; until there is another, it plays to nowhere.
        internal const uint DefaultPlayback = 0xFFFFFFFF;

        private readonly HashSet<string> _failed = new HashSet<string>();

        private SdlSoundOutput(uint device) => Device = device;

        internal uint Device { get; }

        /// <summary>Null when there is no audio device; <paramref name="error"/> says why.</summary>
        public static SdlSoundOutput TryOpen(out string error)
        {
            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO))
            {
                error = $"no sound: SDL's audio did not start ({SDL_GetError()})";

                return null;
            }

            // no format of ours: the device keeps its own
            uint device = SDL_OpenAudioDevice(DefaultPlayback, ref Unsafe.NullRef<SDL_AudioSpec>());

            if (device == 0)
            {
                error = $"no sound: SDL could not open an audio device ({SDL_GetError()})";
                SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);

                return null;
            }

            // Ends the device's thread. Not the subsystem: that would free the streams the voices still hold
            AppDomain.CurrentDomain.ProcessExit += (_, _) => SDL_CloseAudioDevice(device);
            error = null;

            return new SdlSoundOutput(device);
        }

        public ISoundVoice CreateVoice(int frequency, int channels) => new Voice(this, frequency, channels);

        public float MasterVolume { set => Check(SDL_SetAudioDeviceGain(Device, value), nameof(SDL_SetAudioDeviceGain)); }

        // Only the first failure of each call: they are made every frame or for every buffer
        private bool Check(bool succeeded, string call)
        {
            if (!succeeded && _failed.Add(call))
            {
                Log.Warn($"sdl_audio: {call} failed: {SDL_GetError()}");
            }

            return succeeded;
        }

        /// <summary>Nothing: the device's thread reads the streams by itself.</summary>
        public void Update()
        {
        }

        internal sealed class Voice : ISoundVoice
        {
            private readonly SdlSoundOutput _output;
            private readonly int _frequency, _channels;
            private IntPtr _stream;
            private SoundVoiceState _state;

            // where each pending buffer ends, counted in bytes since the last Stop
            private readonly Queue<long> _ends = new Queue<long>(4);

            public Voice(SdlSoundOutput output, int frequency, int channels)
            {
                (_output, _frequency, _channels) = (output, frequency, channels);
                var format = new SDL_AudioSpec { format = SDL_AudioFormat.SDL_AUDIO_S16, channels = channels, freq = frequency };
                _stream = SDL_CreateAudioStream(ref format, ref format); // Play sets the far end to the device's format

                if (_stream == IntPtr.Zero)
                {
                    throw new InvalidOperationException($"no audio stream for {frequency} Hz, {channels} channels: {SDL_GetError()}");
                }
            }

            internal long SubmittedBytes { get; private set; }

            internal IntPtr Stream
            {
                get
                {
                    ObjectDisposedException.ThrowIf(IsDisposed, this);

                    return _stream;
                }
            }

            public bool IsDisposed => _stream == IntPtr.Zero;

            public SoundVoiceState State
            {
                get
                {
                    ObjectDisposedException.ThrowIf(IsDisposed, this);

                    return _state;
                }
            }

            public float Volume { set => _output.Check(SDL_SetAudioStreamGain(Stream, value), nameof(SDL_SetAudioStreamGain)); }

            public int PendingBufferCount
            {
                get
                {
                    long played = SubmittedBytes - SDL_GetAudioStreamQueued(Stream);

                    while (_ends.TryPeek(out long end) && end <= played)
                    {
                        _ends.Dequeue();
                    }

                    int available = SDL_GetAudioStreamAvailable(_stream);

                    // Flushed, a resampling stream has output left after it has taken the last of its input
                    if (available > 0)
                    {
                        return Math.Max(_ends.Count, 1);
                    }

                    // A stream that resamples keeps its last few frames until more follow or it is flushed. When only those are
                    // left it is silent: counted, they would hide that the music has run dry, and it would never end. But their
                    // buffer stays in the queue, since a flush can still make them play.
                    return _state == SoundVoiceState.Playing ? 0 : _ends.Count;
                }
            }

            public bool EndsWhenDrained => true;

            public unsafe void Submit(byte[] buffer, int offset, int count)
            {
                bool dry = PendingBufferCount == 0;

                fixed (byte* samples = buffer.AsSpan(offset, count))
                {
                    if (_output.Check(SDL_PutAudioStreamData(Stream, (IntPtr)samples, count), nameof(SDL_PutAudioStreamData))) // copies
                    {
                        if (dry)
                        {
                            _ends.Clear(); // the few frames held back play as part of this buffer
                        }

                        SubmittedBytes += count;
                        _ends.Enqueue(SubmittedBytes);
                    }
                }
            }

            public void Flush() => _output.Check(SDL_FlushAudioStream(Stream), nameof(SDL_FlushAudioStream));

            public void Play()
            {
                if (State != SoundVoiceState.Playing && _output.Check(SDL_BindAudioStream(_output.Device, _stream), nameof(SDL_BindAudioStream)))
                {
                    _state = SoundVoiceState.Playing;
                }
            }

            public void Stop()
            {
                SDL_UnbindAudioStream(Stream);
                SDL_ClearAudioStream(_stream);
                SubmittedBytes = 0;
                _ends.Clear();
                _state = SoundVoiceState.Stopped;
            }

            public double DurationMs(int bytes) => (int)(bytes / (2 * _channels) / (_frequency / 1000f)); // FNA's arithmetic

            public void Dispose()
            {
                if (!IsDisposed)
                {
                    SDL_DestroyAudioStream(_stream); // unbinds it
                    _stream = IntPtr.Zero;
                }
            }
        }
    }
}
