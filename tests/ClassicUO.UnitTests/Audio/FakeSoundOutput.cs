// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.IO.Audio;

namespace ClassicUO.UnitTests.Audio
{
    /// <summary>Plays when the test says so: <see cref="Voice.PlayOut"/> finishes the oldest buffer.</summary>
    internal sealed class FakeSoundOutput : ISoundOutput
    {
        public readonly List<Voice> Voices = new();
        public bool EndsWhenDrained; // of the voices made from here on; a voice never changes it

        public ISoundVoice CreateVoice(int frequency, int channels)
        {
            Voices.Add(new Voice { Channels = channels, EndsWhenDrained = EndsWhenDrained });

            return Voices[^1];
        }

        public float MasterVolume { get; set; } = 1;
        public void Update() { }

        internal sealed class Voice : ISoundVoice
        {
            private readonly Queue<int> _queued = new();
            public int Channels, Submits, Flushes;

            public IEnumerable<int> Queued => _queued;
            public void PlayOut() => _queued.Dequeue();

            public void Submit(byte[] buffer, int offset, int count)
            {
                Submits++;
                _queued.Enqueue(count);
            }

            public void Flush() => Flushes++;
            public void Play() => State = SoundVoiceState.Playing;

            public void Stop()
            {
                State = SoundVoiceState.Stopped;
                _queued.Clear();
            }

            public void Dispose()
            {
                Stop();
                IsDisposed = true;
            }

            public bool IsDisposed { get; private set; }
            public SoundVoiceState State { get; private set; }
            public int PendingBufferCount => _queued.Count;
            public bool EndsWhenDrained { get; init; }
            public float Volume { get; set; } = 1;
            public double DurationMs(int bytes) => bytes / (2 * Channels) / 44.1;
        }
    }
}
