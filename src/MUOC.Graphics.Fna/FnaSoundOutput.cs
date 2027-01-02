using MUOC.IO.Audio;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;

namespace MUOC.Graphics.Fna
{
    /// <summary>Sound through FNA, which mixes with FAudio. The first use of any of its members starts FAudio.</summary>
    public sealed class FnaSoundOutput : ISoundOutput
    {
        private FnaSoundOutput()
        {
        }

        /// <summary>Null when there is no audio device; <paramref name="error"/> says why.</summary>
        public static FnaSoundOutput TryOpen(out string error)
        {
            try
            {
                // Starts FAudio, and throws without a device. Not by creating a sound: one whose constructor threw is still
                // finalized, asks for the device again there, and that exception ends the process.
                _ = SoundEffect.MasterVolume;
            }
            catch (NoAudioHardwareException ex)
            {
                error = ex.ToString();

                return null;
            }

            error = null;

            return new FnaSoundOutput();
        }

        public ISoundVoice CreateVoice(int frequency, int channels) => new Voice(frequency, channels);

        public float MasterVolume { set => SoundEffect.MasterVolume = value; }

        /// <summary>Counts the buffers that have played. FNA's game does it by itself.</summary>
        public void Update() => FrameworkDispatcher.Update();

        private sealed class Voice : ISoundVoice
        {
            private readonly DynamicSoundEffectInstance _instance;

            public Voice(int frequency, int channels) => _instance = new DynamicSoundEffectInstance(frequency, (AudioChannels)channels);

            public bool IsDisposed => _instance.IsDisposed;
            public SoundVoiceState State => _instance.State == SoundState.Stopped ? SoundVoiceState.Stopped : SoundVoiceState.Playing;
            public int PendingBufferCount => _instance.PendingBufferCount;
            public bool EndsWhenDrained => false; // FNA counts only in Update
            public float Volume { set => _instance.Volume = value; }
            public void Submit(byte[] buffer, int offset, int count) => _instance.SubmitBuffer(buffer, offset, count);

            /// <summary>Nothing: FAudio plays every buffer to its end.</summary>
            public void Flush()
            {
            }

            public void Play() => _instance.Play();
            public void Stop() => _instance.Stop();
            public double DurationMs(int bytes) => _instance.GetSampleDuration(bytes).TotalMilliseconds;
            public void Dispose() => _instance.Dispose();
        }
    }
}
