// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.IO.Audio
{
    /// <summary>The audio device as the client uses it. Game thread.</summary>
    public interface ISoundOutput
    {
        /// <param name="channels">1 or 2. The samples are signed 16-bit.</param>
        ISoundVoice CreateVoice(int frequency, int channels);

        /// <summary>On top of every voice's own volume.</summary>
        float MasterVolume { set; }

        /// <summary>Once per turn of the game.</summary>
        void Update();
    }

    /// <summary>One sound: buffers that play one after the other. After <see cref="IDisposable.Dispose"/> every member but
    /// <see cref="IsDisposed"/> may throw.</summary>
    public interface ISoundVoice : IDisposable
    {
        /// <summary>Queues a copy of the samples, before or after <see cref="Play"/>. <see cref="Sound.CanSubmit"/> has the rules.</summary>
        void Submit(byte[] buffer, int offset, int count);

        /// <summary>The last buffer is submitted: its end is played too. Between two buffers of one sound it would click.</summary>
        void Flush();

        void Play();

        /// <summary>Silent at once; what is queued is dropped.</summary>
        void Stop();

        bool IsDisposed { get; }

        /// <summary>Playing from <see cref="Play"/> to <see cref="Stop"/>, also when all buffers have played.</summary>
        SoundVoiceState State { get; }

        /// <summary>The submitted buffers that have not played to their end.</summary>
        int PendingBufferCount { get; }

        /// <summary>True: <see cref="PendingBufferCount"/> says at any time what the device has yet to take, so an effect ends with its
        /// last buffer. False: an effect ends when its duration has passed on the game's clock.</summary>
        bool EndsWhenDrained { get; }

        /// <summary>0 to 1, linear. Stays through <see cref="Stop"/>.</summary>
        float Volume { set; }

        /// <summary>In whole milliseconds, rounded down.</summary>
        double DurationMs(int bytes);
    }

    public enum SoundVoiceState
    {
        Stopped,
        Playing
    }
}
