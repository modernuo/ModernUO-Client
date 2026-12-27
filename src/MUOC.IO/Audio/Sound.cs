// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Utility.Logging;
using System;
using static System.String;

namespace MUOC.IO.Audio
{
    public abstract class Sound : IComparable<Sound>, IDisposable
    {
        private uint _lastPlayedTime;
        private string m_Name;
        private float m_volume = 1.0f;
        private float m_volumeFactor;


        protected Sound(string name, int index)
        {
            Name = name;
            Index = index;
        }

        public string Name
        {
            get => m_Name;
            private set
            {
                if (!IsNullOrEmpty(value))
                {
                    m_Name = value.Replace(".mp3", "");
                }
                else
                {
                    m_Name = Empty;
                }
            }
        }

        public int Index { get; }
        public double DurationTime { get; protected set; }

        public float Volume
        {
            get => m_volume;
            set
            {
                if (value < 0.0f)
                {
                    value = 0f;
                }
                else if (value > 1f)
                {
                    value = 1f;
                }

                m_volume = value;

                float instanceVolume = Math.Max(value - VolumeFactor, 0.0f);

                if (SoundInstance != null && !SoundInstance.IsDisposed)
                {
                    SoundInstance.Volume = instanceVolume;
                }
            }
        }

        public float VolumeFactor
        {
            get => m_volumeFactor;
            set
            {
                m_volumeFactor = value;
                Volume = m_volume;
            }
        }

        /// <summary>
        /// False when the instance's volume (<see cref="Volume"/> less <see cref="VolumeFactor"/>, as the setter applies it)
        /// is 0: such a sound gives way to audible ones in AudioManager's playing limits.
        /// </summary>
        public bool IsAudible => m_volume - m_volumeFactor > 0f;

        public virtual bool IsPlaying(uint curTime) => SoundInstance != null && SoundInstance.State == SoundVoiceState.Playing && DurationTime > curTime;

        /// <summary>
        /// True from Play to Stop, while the voice may hold a buffer of this sound: the renderer's sound cache
        /// never evicts such a sound, and AudioManager counts it against its limits.
        /// </summary>
        public bool IsActive => SoundInstance != null && !SoundInstance.IsDisposed && SoundInstance.State != SoundVoiceState.Stopped;

        /// <summary>False while <see cref="Play"/> would refuse because of the per-sound replay delay.</summary>
        public bool CanPlayAt(uint curTime) => _lastPlayedTime <= curTime;

        public int CompareTo(Sound other)
        {
            return other == null ? -1 : Index.CompareTo(other.Index);
        }

        public void Dispose()
        {
            OnDispose();

            if (SoundInstance != null)
            {
                if (!SoundInstance.IsDisposed)
                {
                    SoundInstance.Stop();
                    SoundInstance.Dispose();
                }

                SoundInstance = null;
            }
        }

        protected ISoundVoice SoundInstance;
        protected int Channels = 1;
        protected uint Delay = 250;

        protected int Frequency = 22050;

        protected abstract ArraySegment<byte> GetBuffer();

        protected virtual void AfterStop()
        {
        }

        protected virtual void OnDispose()
        {
        }

        protected virtual void BeforePlay()
        {
        }

        /// <summary>
        ///     Plays the effect.
        /// </summary>
        /// <param name="output">Makes the voice, once: a sound stays with its first output.</param>
        /// <param name="asEffect">Set to false for music, true for sound effects.</param>
        public virtual bool Play(ISoundOutput output, uint curTime, float volume = 1.0f, float volumeFactor = 0.0f, bool spamCheck = false)
        {
            // FNA's volume setter throws on NaN, after the buffer was submitted (Codex round 3, P3): refused before any
            // playback state changes
            if (!float.IsFinite(volume) || !float.IsFinite(volumeFactor))
            {
                Log.Warn($"{Name}: volume {volume} or factor {volumeFactor} is not a number; not played");

                return false;
            }

            if (_lastPlayedTime > curTime)
            {
                return false;
            }

            BeforePlay();

            if (SoundInstance != null && !SoundInstance.IsDisposed)
            {
                SoundInstance.Stop();
            }
            else
            {
                SoundInstance = output.CreateVoice(Frequency, Channels);
            }


            var buffer = GetBuffer();

            if (buffer.Count > 0 && CanSubmit(buffer.Array, buffer.Offset, buffer.Count, Channels))
            {
                _lastPlayedTime = curTime + Delay;

                SoundInstance.Submit(buffer.Array, buffer.Offset, buffer.Count);
                SoundInstance.Flush(); // an effect is this one buffer
                VolumeFactor = volumeFactor;
                Volume = volume;

                DurationTime = curTime + SoundInstance.DurationMs(buffer.Count);

                SoundInstance.Play();

                return true;
            }

            return false;
        }

        /// <summary>
        /// Whether <see cref="ISoundVoice.Submit"/> takes the buffer. The whole array's length, the offset and the count are
        /// multiples of the block alignment (channels x 2 bytes for 16-bit), the array and count are non-empty, and offset +
        /// count lies inside the array. A buffer that fails is not played.
        /// These are the argument rules of FNA's DynamicSoundEffectInstance.SubmitBuffer, which throws ArgumentException
        /// otherwise; they are applied to either output.
        /// </summary>
        public static bool CanSubmit(byte[] array, int offset, int count, int channels)
        {
            int align = 2 * channels;

            return array != null && array.Length > 0 && array.Length % align == 0
                && (uint) offset < (uint) array.Length && offset % align == 0
                && count > 0 && (uint) (offset + count) <= (uint) array.Length && count % align == 0;
        }

        public void Stop()
        {
            if (SoundInstance != null)
            {
                SoundInstance.Stop();
            }

            AfterStop();
        }
    }
}
