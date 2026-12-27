// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.IO.Audio
{
    public class UOSound : Sound
    {
        private readonly byte[] _waveBuffer;
        private LinkedListNode<UOSound> _playingNode;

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

        public bool CalculateByDistance { get; set; }
        public int X, Y;

        protected override ArraySegment<byte> GetBuffer()
        {
            return _waveBuffer ?? ArraySegment<byte>.Empty;
        }
    }
}
