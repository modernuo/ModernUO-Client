// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using ClassicUO.Graphics;

namespace ClassicUO.Renderer
{
    /// <summary>Where a caller of <see cref="MeshIndexBuffer.Place"/> has its indices; default: nowhere.</summary>
    public struct MeshIndexRange
    {
        internal MeshIndexBuffer Owner;
        internal int Generation;
        public int Start;
    }

    /// <summary>
    /// The visible indices of all mesh layers that a batcher draws, one range after another in one buffer. A range stays until
    /// its caller has other indices, so a standing frame writes nothing. When the buffer is full it is emptied with a Discard,
    /// which leaves the draws already issued their indices, and begins a new generation: every range of an earlier one is
    /// written again before its next draw. One buffer for all, not one for each layer: with SDL_GPU on Direct3D 12 every buffer
    /// takes at least 64 KiB.
    /// </summary>
    public sealed class MeshIndexBuffer : IDisposable
    {
        private const int MinCapacity = 32 * 1024, MaxCapacity = 4 * 1024 * 1024; // 64 KiB and 8 MiB

        private readonly GfxDevice _gfx;
        private int _generation, _resets;

        internal MeshIndexBuffer(GfxDevice gfx) => _gfx = gfx;

        /// <summary>Read it after <see cref="Place"/>, which can make another one.</summary>
        public GfxBuffer Buffer { get; private set; }

        /// <summary>In indices; 0 before the first use.</summary>
        internal int Capacity => Buffer?.Count ?? 0;

        /// <summary>Up to where indices were written in this generation. At <see cref="Capacity"/> the next write is a Discard.</summary>
        internal int Used { get; private set; }

        /// <summary>
        /// Room for four times the indices of a view, so that walking seldom fills it: a power of two from 64 KiB to 8 MiB. A
        /// view that needs more than half of that gets twice its indices, or it would fill the buffer in every frame.
        /// </summary>
        internal static int CapacityFor(int visible)
        {
            uint four = Math.Clamp(BitOperations.RoundUpToPowerOf2((uint)visible * 4), MinCapacity, MaxCapacity);

            return (int)Math.Max(four, BitOperations.RoundUpToPowerOf2((uint)visible * 2));
        }

        /// <summary>Before the draws of a view with so many visible indices. It grows and never shrinks.</summary>
        public void Reserve(int visible)
        {
            if (visible > 0 && Capacity < CapacityFor(visible))
            {
                Grow(visible);
            }
        }

        /// <summary>Writes <paramref name="indices"/>, unless <paramref name="range"/> says that they are there.</summary>
        /// <returns>False: the device refused them, and the next call tries again.</returns>
        public bool Place(ReadOnlySpan<short> indices, ref MeshIndexRange range)
        {
            // a reset can take the contents of a dynamic buffer, and a new device after a loss (which counts as one) has none
            if (_resets != _gfx.Resets)
            {
                _resets = _gfx.Resets;
                Empty();
            }

            if (range.Owner == this && range.Generation == _generation)
            {
                return true;
            }

            range = default;

            if (indices.Length > Capacity)
            {
                Grow(indices.Length);
            }

            bool full = indices.Length > Capacity - Used;

            if (full)
            {
                Empty();
            }

            int start = full ? 0 : Used;
            bool taken = _gfx.Write(Buffer, start * sizeof(short), MemoryMarshal.AsBytes(indices), full ? GfxWrite.Discard : GfxWrite.Append);
            GpuSuspend.NoteBufferUpload();

            if (UltimaBatcher2D.CollectFrameStats)
            {
                UltimaBatcher2D.FrameMeshIndexBytes += indices.Length * sizeof(short);
            }

            if (!taken)
            {
                return false; // after a Discard the buffer still counts as full, so the next write is one too
            }

            Used = start + indices.Length;
            range = new MeshIndexRange { Owner = this, Generation = _generation, Start = start };

            return true;
        }

        // no range is good any more, and the next write is a Discard
        private void Empty()
        {
            _generation++;
            Used = Capacity;
        }

        private void Grow(int visible)
        {
            Buffer?.Dispose();
            Buffer = null; // if the next line throws
            Buffer = _gfx.CreateBuffer(GfxBufferKind.Indices16, CapacityFor(visible) * sizeof(short), true);
            Empty();
        }

        public void Dispose()
        {
            Buffer?.Dispose();
            Buffer = null;
            Empty();
        }
    }
}
