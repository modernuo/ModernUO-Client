// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MUOC.IO.Audio
{
    public class UOSound : Sound
    {
        private readonly byte[] _waveBuffer;
        private LinkedListNode<UOSound> _playingNode;
        private long _playedAt; // sdl_audio

        /// <summary>Tracks an admitted play. Replay/finished-sound removal must detach the previous play first.</summary>
        public void AddToPlaying(LinkedList<UOSound> playing)
            => playing.AddLast(_playingNode ??= new LinkedListNode<UOSound>(this));

        /// <param name="buffer">
        /// 22,050 Hz mono 16-bit PCM, the whole array: FNA's SubmitBuffer checks the array's length, so it must not carry
        /// anything after the samples (SoundsLoader.TryGetSound hands out exactly the PCM).
        /// </param>
        public UOSound(string name, int index, byte[] buffer) : base(name, index)
        {
            _waveBuffer = buffer;
            Delay = (uint) ((buffer.Length - 32) / 88.2f);
        }

        /// <summary>Bytes of PCM this sound submits per play (copied into native memory while it plays).</summary>
        public int PcmBytes => _waveBuffer?.Length ?? 0;

        /// <summary>An effect that ends when its queue has drained ends this long after its duration at the latest: a device that
        /// takes nothing must not keep its voice. Longer than a device takes to start or to change.</summary>
        internal const uint LongestDelayMs = 5000;

        public override bool Play(ISoundOutput output, uint curTime, float volume = 1.0f, float volumeFactor = 0.0f, bool spamCheck = false)
        {
            bool played = base.Play(output, curTime, volume, volumeFactor, spamCheck);

            if (played && SoundInstance.EndsWhenDrained)
            {
                _playedAt = Stopwatch.GetTimestamp();
            }

            return played;
        }

        /// <summary>False when the effect has played: AudioManager then stops it. The device starts a sound a little after the game's
        /// tick, so by the clock alone its last samples would be cut off. The limit goes by a clock of its own: the game's is credited
        /// half a second at most for one turn, and stops at its largest value.</summary>
        public override bool IsPlaying(uint curTime) => SoundInstance is { EndsWhenDrained: true }
            ? SoundInstance.State == SoundVoiceState.Playing && SoundInstance.PendingBufferCount > 0 && Stopwatch.GetElapsedTime(_playedAt).TotalMilliseconds < SoundInstance.DurationMs(PcmBytes) + LongestDelayMs
            : base.IsPlaying(curTime);

        public bool CalculateByDistance { get; set; }
        public int X, Y;

        protected override ArraySegment<byte> GetBuffer()
        {
            return _waveBuffer ?? ArraySegment<byte>.Empty;
        }
    }
}
