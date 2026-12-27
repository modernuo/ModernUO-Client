// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Collections.Generic;
using MUOC.Utility;
using MUOC.Configuration;
using MUOC.IO.Audio;
using MUOC.Assets;
using MUOC.Utility.Logging;
using MUOC.Graphics.Fna;

namespace MUOC.Game.Managers
{
    internal sealed class AudioManager
    {
        const float SOUND_DELTA = 250;

        private ISoundOutput _output; // null until Initialize, and without an audio device: nothing plays
        // the sound effects that play, oldest first: at most Renderer.Sounds.Sound.MaxPlayingSounds, and their PCM within
        // MaxPlayingBytes (LimitPlaying stops the oldest), so native copies stay bounded however many ids a shard plays
        private readonly LinkedList<UOSound> _currentSounds = new LinkedList<UOSound>();
        private readonly UOMusic[] _currentMusic = { null, null };
        private readonly int[] _currentMusicIndices = { 0, 0 };
        public int LoginMusicIndex { get; private set; }
        public int DeathMusicIndex { get; } = 42;

        /// <summary>Test seam (GameController.CreateForTests): plays nothing, as on a machine without audio hardware.</summary>
        internal static AudioManager CreateSilentForTests() => new AudioManager();

        public void Initialize()
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            _output = OpenOutput();

            LoginMusicIndex = Client.Game.UO.Version switch
            {
                >= ClientVersion.CV_7000 => 78, // LoginLoop
                > ClientVersion.CV_308Z => 0,
                _ => 8 // stones2
            };

            Client.Game.Activated += OnWindowActivated;
            Client.Game.Deactivated += OnWindowDeactivated;
        }

        /// <summary>sdl_audio chooses it. Null, with a warning, when there is no audio device.</summary>
        internal static ISoundOutput OpenOutput()
        {
            bool sdl = Settings.GlobalSettings.SdlAudio;
            string error;
            // with the switch on nothing here touches FNA's sound, whose first use starts FAudio
            ISoundOutput output = sdl ? SdlSoundOutput.TryOpen(out error) : FnaSoundOutput.TryOpen(out error);

            if (output == null)
            {
                Log.Warn(error);
            }
            else
            {
                Log.Info($"sound output: {(sdl ? "SDL" : "FNA")}");
            }

            return output;
        }

        /// <summary>After <see cref="Update"/>, with our window host. FNA's game serves FNA's sound itself.</summary>
        public void ServeOutput() => _output?.Update();

        private void OnWindowDeactivated(object sender, EventArgs e)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            if (_output == null || ProfileManager.CurrentProfile == null || ProfileManager.CurrentProfile.ReproduceSoundsInBackground)
            {
                return;
            }

            _output.MasterVolume = 0;
        }

        private void OnWindowActivated(object sender, EventArgs e)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            if (_output == null || ProfileManager.CurrentProfile == null || ProfileManager.CurrentProfile.ReproduceSoundsInBackground)
            {
                return;
            }

            _output.MasterVolume = 1;
        }

        public void PlaySound(int index)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            Profile currentProfile = ProfileManager.CurrentProfile;

            if (_output == null || currentProfile == null)
            {
                return;
            }

            float volume = currentProfile.SoundVolume / SOUND_DELTA;

            if (Client.Game.IsActive)
            {
                if (!currentProfile.ReproduceSoundsInBackground)
                {
                    volume = currentProfile.SoundVolume / SOUND_DELTA;
                }
            }
            else if (!currentProfile.ReproduceSoundsInBackground)
            {
                volume = 0;
            }

            if (volume < -1 || volume > 1f)
            {
                return;
            }

            if (!currentProfile.EnableSound || !Client.Game.IsActive && !currentProfile.ReproduceSoundsInBackground)
            {
                volume = 0;
            }

            if (!float.IsFinite(volume))
            {
                Log.Warn($"sound {index}: volume {volume} is not a number; not played");

                return;
            }

            // an audible sound the cache cannot admit stops silent ones first (GetSoundToPlay)
            UOSound sound = Client.Game.UO.Sounds.GetSoundToPlay(index, _currentSounds, volume > 0);

            // a silent sound (sound off, or in the background) still plays, as before, but never stops another one
            if (sound == null || !sound.CanPlayAt(Time.Ticks)
                || MUOC.Renderer.Sounds.Sound.LimitPlaying(_currentSounds, sound, audible: volume > 0) < 0)
            {
                return;
            }

            if (sound.Play(_output, Time.Ticks, volume))
            {
                sound.X = -1;
                sound.Y = -1;
                sound.CalculateByDistance = false;

                sound.AddToPlaying(_currentSounds);
            }
        }

        public void PlaySoundWithDistance(World world, int index, int x, int y)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            if (_output == null || !world.InGame)
            {
                return;
            }

            long distance = Distance(x, y, world.Player.X, world.Player.Y);

            Profile currentProfile = ProfileManager.CurrentProfile;
            float volume = currentProfile.SoundVolume / SOUND_DELTA;
            float distanceFactor = 0.0f;

            if (distance >= 1)
            {
                float volumeByDist = volume / (world.ClientViewRange + 1);
                distanceFactor = volumeByDist * distance;
            }

            if (distance > world.ClientViewRange)
            {
                // Out of range: ClassicUO played it at volume 0 (and its distance factor is the whole volume anyway). It
                // is not submitted at all now: nothing is read, and it takes no voice from an audible sound (Codex round
                // 2, P2). The one difference: ClassicUO's silent play started the id's replay delay, so the same id
                // coming from within range in the next half-length was dropped; now that one plays.
                return;
            }

            if (volume < -1 || volume > 1f)
            {
                return;
            }

            if (currentProfile == null || !currentProfile.EnableSound || !Client.Game.IsActive && !currentProfile.ReproduceSoundsInBackground)
            {
                volume = 0;
            }

            if (!float.IsFinite(volume) || !float.IsFinite(distanceFactor))
            {
                Log.Warn($"sound {index}: volume {volume} or distance factor {distanceFactor} is not a number; not played");

                return;
            }

            bool audible = volume - distanceFactor > 0;

            // an audible sound the cache cannot admit stops silent ones first (GetSoundToPlay)
            UOSound sound = Client.Game.UO.Sounds.GetSoundToPlay(index, _currentSounds, audible);

            // a silent sound (sound off, or in the background) still plays, as before, but never stops another one
            if (sound == null || !sound.CanPlayAt(Time.Ticks)
                || MUOC.Renderer.Sounds.Sound.LimitPlaying(_currentSounds, sound, audible: audible) < 0)
            {
                return;
            }

            if (sound.Play(_output, Time.Ticks, volume, distanceFactor))
            {
                sound.X = x;
                sound.Y = y;
                sound.CalculateByDistance = true;

                sound.AddToPlaying(_currentSounds);
            }
        }

        /// <summary>
        /// The larger of the two coordinate differences, in long: a difference of two ints can be int.MinValue, and
        /// Math.Abs(int.MinValue) throws (Codex round 3, P3; sound packets carry ushort coordinates, so only direct calls
        /// reach this).
        /// </summary>
        internal static long Distance(int x, int y, int fromX, int fromY) =>
            Math.Max(Math.Abs((long)x - fromX), Math.Abs((long)y - fromY));

        public void PlayMusic(int music, bool iswarmode = false, bool is_login = false)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            if (_output == null)
            {
                return;
            }

            if (music >= Constants.MAX_MUSIC_DATA_INDEX_COUNT)
            {
                return;
            }

            float volume;

            if (is_login)
            {
                volume = Settings.GlobalSettings.LoginMusic ? Settings.GlobalSettings.LoginMusicVolume / SOUND_DELTA : 0;
            }
            else
            {
                Profile currentProfile = ProfileManager.CurrentProfile;

                if (currentProfile == null || !currentProfile.EnableMusic)
                {
                    volume = 0;
                }
                else
                {
                    volume = currentProfile.MusicVolume / SOUND_DELTA;
                }

                if (currentProfile != null && !currentProfile.EnableCombatMusic && iswarmode)
                {
                    return;
                }
            }


            if (volume < -1 || volume > 1f)
            {
                return;
            }

            Sound m = Client.Game.UO.Sounds.GetMusic(music);

            if (m == null && _currentMusic[0] != null)
            {
                StopMusic();
            }
            else if (m != null && (m != _currentMusic[0] || iswarmode))
            {
                StopMusic();

                int idx = iswarmode ? 1 : 0;
                _currentMusicIndices[idx] = music;
                _currentMusic[idx] = (UOMusic) m;

                _currentMusic[idx].Play(_output, Time.Ticks, volume);
            }
        }

        public void UpdateCurrentMusicVolume(bool isLogin = false)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            if (_output == null)
            {
                return;
            }

            for (int i = 0; i < 2; i++)
            {
                if (_currentMusic[i] != null)
                {
                    float volume;

                    if (isLogin)
                    {
                        volume = Settings.GlobalSettings.LoginMusic ? Settings.GlobalSettings.LoginMusicVolume / SOUND_DELTA : 0;
                    }
                    else
                    {
                        Profile currentProfile = ProfileManager.CurrentProfile;

                        volume = currentProfile == null || !currentProfile.EnableMusic ? 0 : currentProfile.MusicVolume / SOUND_DELTA;
                    }


                    if (volume < -1 || volume > 1f)
                    {
                        return;
                    }

                    _currentMusic[i].Volume = i == 0 && _currentMusic[1] != null ? 0 : volume;
                }
            }
        }

        public void UpdateCurrentSoundsVolume()
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            if (_output == null)
            {
                return;
            }

            Profile currentProfile = ProfileManager.CurrentProfile;

            float volume = currentProfile == null || !currentProfile.EnableSound ? 0 : currentProfile.SoundVolume / SOUND_DELTA;

            if (volume < -1 || volume > 1f)
            {
                return;
            }

            for (LinkedListNode<UOSound> soundNode = _currentSounds.First; soundNode != null; soundNode = soundNode.Next)
            {
                soundNode.Value.Volume = volume;
            }
        }

        public void StopMusic()
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            for (int i = 0; i < 2; i++)
            {
                if (_currentMusic[i] != null)
                {
                    _currentMusic[i].Stop();
                    _currentMusic[i].Dispose();
                    _currentMusic[i] = null;
                }
            }
        }

        public void StopWarMusic()
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            PlayMusic(_currentMusicIndices[0]);
        }

        public void StopSounds()
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            LinkedListNode<UOSound> first = _currentSounds.First;

            while (first != null)
            {
                LinkedListNode<UOSound> next = first.Next;

                first.Value.Stop();

                _currentSounds.Remove(first);

                first = next;
            }
        }

        public void Update()
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.Audio(); return; }
#endif
            if (_output == null)
            {
                return;
            }

            bool runninWarMusic = _currentMusic[1] != null;
            Profile currentProfile = ProfileManager.CurrentProfile;

            for (int i = 0; i < 2; i++)
            {
                if (_currentMusic[i] != null && currentProfile != null)
                {
                    if (Client.Game.IsActive)
                    {
                        if (!currentProfile.ReproduceSoundsInBackground)
                        {
                            _currentMusic[i].Volume = i == 0 && runninWarMusic || !currentProfile.EnableMusic ? 0 : currentProfile.MusicVolume / SOUND_DELTA;
                        }
                    }
                    else if (!currentProfile.ReproduceSoundsInBackground && _currentMusic[i].Volume != 0.0f)
                    {
                        _currentMusic[i].Volume = 0;
                    }
                }

                _currentMusic[i]?.Update();
            }


            LinkedListNode<UOSound> first = _currentSounds.First;

            while (first != null)
            {
                LinkedListNode<UOSound> next = first.Next;

                if (!first.Value.IsPlaying(Time.Ticks))
                {
                    first.Value.Stop();
                    _currentSounds.Remove(first);
                }

                first = next;
            }
        }

        /// <summary>event_loop_idle_wait: ms until Update must feed the playing music (UOMusic.MsUntilUpdateNeeded).</summary>
        public double MsUntilMusicUpdate()
        {
            double ms = double.PositiveInfinity;

            for (int i = 0; i < 2; i++)
            {
                if (_currentMusic[i] != null)
                {
                    ms = Math.Min(ms, _currentMusic[i].MsUntilUpdateNeeded());
                }
            }

            return ms;
        }

        public bool MusicStarved => _currentMusic[0] is { Starved: true } || _currentMusic[1] is { Starved: true };

        public UOMusic GetCurrentMusic()
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active != null) return null;
#endif
            for (int i = 0; i < 2; i++)
            {
                if (_currentMusic[i] != null && _currentMusic[i].IsPlaying(Time.Ticks))
                {
                    return _currentMusic[i];
                }
            }
            return null;
        }
    }
}
