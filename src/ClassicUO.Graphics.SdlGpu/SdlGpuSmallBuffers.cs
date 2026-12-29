// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Collections.Generic;

namespace ClassicUO.Graphics.SdlGpu
{
    public sealed unsafe partial class SdlGpuGfxDevice
    {
        internal sealed class SmallBlock
        {
            public IntPtr Handle;
            public readonly byte[] Units = new byte[256]; // free, used, retired until drawing is submitted
            public SmallBlock Next; // reuse bookkeeping after releasing native memory, without warm-frame allocations
        }

        private const int BlockBytes = 1 << 20, UnitBytes = 4096;
        private List<SmallBlock> _blocks = new(); // creation order
        private long _bufferEpoch;
        private bool _retiredSlots;
        private SmallBlock _freeBlock;
        private long _lostBlockBytes; // a lost device frees none of them
        private string _writeError;

        /// <summary>No memory for another place of a buffer: it keeps what it had.</summary>
        public override string WriteError => _writeError;

        /// <summary>For a frame that is not presented: what was given up since is free, unless recorded draws may read it.</summary>
        internal void FreeWithoutPresent()
        {
            if (_retiredSlots && _commands == IntPtr.Zero && !IsLost)
            {
                _uploads.Submit();
                SubmittedSlots();
            }
        }

        public (long LiveBytes, long BlockBytes, int BlockCount) BufferMemory
        {
            get
            {
                long live = 0;
                foreach (GfxBuffer buffer in _buffers) live += IsLost ? 0 : buffer.SizeInBytes;
                return (live, (long)_blocks.Count * BlockBytes, _blocks.Count);
            }
        }

        private SdlGpuBuffer MakeBuffer(GfxBufferKind kind, int bytes, bool dynamic)
        {
            var buffer = new SdlGpuBuffer(this, IntPtr.Zero, kind, bytes, dynamic);
            if (dynamic && kind == GfxBufferKind.QuadVertices && bytes <= 256 * 1024) AssignSlot(buffer);
            else buffer.Handle = NewBuffer(kind, bytes);
            return buffer;
        }

        /// <returns>False when there is no memory and <paramref name="mayRefuse"/> is set; without it that throws.</returns>
        private bool AssignSlot(SdlGpuBuffer buffer, bool mayRefuse = false)
        {
            int units = (buffer.SizeInBytes + UnitBytes - 1) / UnitBytes;
            for (;;)
            {
                if (IsLost) return true;
                foreach (SmallBlock block in _blocks)
                {
                    int run = 0;
                    for (int i = 0; i < block.Units.Length; i++)
                    {
                        run = block.Units[i] == 0 ? run + 1 : 0;
                        if (run != units) continue;
                        int first = i + 1 - units;
                        Array.Fill(block.Units, (byte)1, first, units);
                        (buffer.Block, buffer.Handle, buffer.Offset) = (block, block.Handle, (uint)(first * UnitBytes));
                        return true;
                    }
                }

                // Even without a present, repeated writes must not accumulate retired slots indefinitely.
                if (_retiredSlots && _commands == IntPtr.Zero) { _uploads.Submit(); SubmittedSlots(); continue; }
                IntPtr handle = NewBuffer(GfxBufferKind.QuadVertices, BlockBytes, mayRefuse);
                if (handle == IntPtr.Zero) return IsLost;
                SmallBlock fresh = _freeBlock ?? new SmallBlock();
                _freeBlock = fresh.Next;
                (fresh.Handle, fresh.Next) = (handle, null);
                _blocks.Add(fresh);
            }
        }

        private void RetireSlot(SmallBlock block, uint offset, int bytes)
        {
            Array.Fill(block.Units, (byte)2, (int)offset / UnitBytes, (bytes + UnitBytes - 1) / UnitBytes);
            _retiredSlots = true;
        }

        // An upload submit alone cannot free slots while a drawing command buffer is open.
        private void SubmittedSlots()
        {
            if (IsLost) return;
            _bufferEpoch++;
            if (!_retiredSlots) return; // no block became empty
            _retiredSlots = false;
            bool spare = false;
            for (int b = 0; b < _blocks.Count; b++)
            {
                SmallBlock block = _blocks[b];
                bool used = false;
                for (int i = 0; i < block.Units.Length; i++)
                {
                    if (block.Units[i] == 2) block.Units[i] = 0;
                    used |= block.Units[i] != 0;
                }
                if (used) continue;
                if (!spare) { spare = true; continue; }
                _api.ReleaseBuffer(_device, block.Handle);
                _blocks.RemoveAt(b--);
                (block.Next, _freeBlock) = (_freeBlock, block);
            }
        }
    }
}
