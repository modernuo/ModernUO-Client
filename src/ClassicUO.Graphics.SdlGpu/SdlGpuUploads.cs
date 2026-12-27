// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>
    /// The uploads of a frame: one command buffer with one copy pass, submitted before the one that draws, so an upload ends no
    /// render pass. The data goes through one ring of memory that the CPU writes and the GPU copies from.
    /// </summary>
    /// <remarks>
    /// <para>The ring is never cycled: that would give SDL a buffer of the whole size for every frame in flight, and SDL keeps
    /// them. The fence of each submit tells when its part is free again. When the ring is full the oldest submit is waited for;
    /// if the frame filled it alone, its uploads so far are submitted early, which changes nothing for the draws: they come
    /// later in any case.</para>
    /// <para>An upload that SDL did not take is made again with the next submit: what is written once, a static buffer or a
    /// sprite in an atlas, would otherwise stay empty for good. Its data is still in the ring, which gives nothing back without
    /// proof that the GPU is done: a fence that was waited for or found done, or a successful wait for the idle GPU.</para>
    /// <para>SDL asks for an Unmap before the uploads are recorded. The ring stays mapped until the submit instead: Unmap does
    /// nothing for an upload buffer in the drivers for Vulkan and Direct3D 12, nor in that for Metal, whose memory is
    /// shared.</para>
    /// </remarks>
    internal sealed unsafe class SdlGpuUploads : IDisposable
    {
        internal const int RingSize = 8 << 20;

        // a bigger upload is split, so that the next piece can be written while the GPU copies the last one
        internal const int MaxPiece = RingSize / 2;

        private const int MaxMarks = 16; // submits not known to be done; there are as many as frames in flight, or a few more

        // Direct3D 12's rules for texture data. SDL would otherwise make a buffer for each upload that breaks one, on the
        // chips that do not lift them.
        private const int D3D12Offset = 512, D3D12Pitch = 256;

        private struct Mark
        {
            public IntPtr Fence;
            public long End;
        }

        // One upload, until SDL took the submit that has it.
        private struct Copy
        {
            public SdlGpuBuffer Buffer; // null: to a texture
            public IntPtr Texture;
            public uint Source, Offset, Size; // of a buffer
            public Rectangle Rect; // of a texture
            public uint RowPixels;
            public bool Cycle;
        }

        private readonly List<Copy> _copies = new(); // while _commands is zero, none of them is recorded
        private bool _full; // no room and no way to get any: nothing is taken before the next submit

        private readonly ISdlGpuApi _api;
        private readonly IntPtr _device, _ring;
        private readonly int _textureOffset, _texturePitch;
        private readonly Mark[] _marks = new Mark[MaxMarks]; // the oldest first, from _firstMark on, in a circle
        private int _firstMark, _markCount;

        // Positions only go up; the place in the ring is the position modulo its size. From _tail to _head it is in use.
        private long _head, _tail;
        private byte* _memory; // null: not mapped
        private IntPtr _commands, _pass;
        private bool _refused; // SDL gave no command buffer for this frame

        // An Append that is written but not recorded yet: those of a batch follow each other in the ring and in the buffer, and
        // become one upload.
        private SdlGpuBuffer _appendBuffer;
        private uint _appendSource, _appendOffset, _appendSize;

        private bool _stopped;

        /// <summary>Told of each failure, after it was counted.</summary>
        public Action<string> Failing { get; init; }

        /// <exception cref="InvalidOperationException">There is no memory for the ring.</exception>
        public SdlGpuUploads(ISdlGpuApi api, IntPtr device)
        {
            _api = api;
            _device = device;
            bool d3d12 = api.Driver(device) == "direct3d12";
            _textureOffset = d3d12 ? D3D12Offset : 4;
            _texturePitch = d3d12 ? D3D12Pitch : 1;

            var info = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD, size = RingSize };
            _ring = api.CreateTransferBuffer(device, info);

            if (_ring == IntPtr.Zero)
            {
                throw new InvalidOperationException($"SDL_GPU has no memory for uploads: {api.Error}");
            }
        }

        /// <summary>Submits that failed, and command buffers that SDL did not give.</summary>
        public int Failures { get; private set; }

        /// <summary>Submits since the start, also those that failed.</summary>
        public int Submits { get; private set; }

        /// <summary>SDL's reason for the last failure.</summary>
        public string FailureReason { get; private set; }

        /// <summary>Times that the CPU had to wait for the GPU to get room, since the start.</summary>
        public int Waits { get; private set; }

        /// <summary>Bytes of pixels and buffer data taken for upload, since the start.</summary>
        public long Bytes { get; private set; }

        /// <summary>The device is lost: nothing is taken, sent, waited for or released from here on. On a removed Direct3D 12
        /// device no fence is ever found done.</summary>
        public void Stop()
        {
            _stopped = true;
            _commands = _pass = IntPtr.Zero;
            _memory = null;
            _appendBuffer = null;
            _appendSize = 0;
            _markCount = 0;
            _copies.Clear();
        }

        /// <param name="data">The rows of the rectangle without gaps.</param>
        public void Update(IntPtr texture, int pixelSize, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            int row = rect.Width * pixelSize;
            int pitch = (row + _texturePitch - 1) / _texturePitch * _texturePitch;

            for (int y = 0; y < rect.Height;)
            {
                int rows = Math.Min(rect.Height - y, MaxPiece / pitch);
                byte* to = Reserve(rows * pitch, _textureOffset, out uint offset);

                if (to == null)
                {
                    return;
                }

                ReadOnlySpan<byte> piece = data.Slice(y * row, rows * row);

                if (pitch == row)
                {
                    piece.CopyTo(new Span<byte>(to, piece.Length));
                }
                else
                {
                    for (int i = 0; i < rows; i++)
                    {
                        piece.Slice(i * row, row).CopyTo(new Span<byte>(to + i * pitch, row));
                    }
                }

                Bytes += piece.Length;
                Add(new Copy { Texture = texture, Source = offset, Rect = new Rectangle(rect.X, rect.Y + y, rect.Width, rows), RowPixels = (uint)(pitch / pixelSize) });
                y += rows;
            }
        }

        /// <param name="cycle">Gives the buffer new memory if recorded or running commands use what it has.</param>
        /// <returns>False: the ring took not all of it. True when the device is lost: it is no failure of the write.</returns>
        public bool Write(SdlGpuBuffer buffer, int offset, ReadOnlySpan<byte> data, bool cycle)
        {
            if (_stopped)
            {
                return true;
            }

            if (cycle && _commands == IntPtr.Zero && _copies.Count != 0)
            {
                Forget(buffer, IntPtr.Zero); // lost before, and out of date now
            }

            while (!data.IsEmpty)
            {
                ReadOnlySpan<byte> piece = data.Slice(0, Math.Min(data.Length, MaxPiece));
                byte* to = Reserve(piece.Length, 4, out uint source);

                if (to == null)
                {
                    return _stopped;
                }

                piece.CopyTo(new Span<byte>(to, piece.Length));
                Bytes += piece.Length;

                if (cycle)
                {
                    // at once: the next draw binds the buffer that this gives
                    RecordAppend();
                    Record(buffer, source, (uint)offset, (uint)piece.Length, true);
                    cycle = false;
                }
                else if (_appendSize != 0 && _appendBuffer == buffer && _appendOffset + _appendSize == (uint)offset && _appendSource + _appendSize == source)
                {
                    _appendSize += (uint)piece.Length;
                }
                else
                {
                    RecordAppend();
                    (_appendBuffer, _appendSource, _appendOffset, _appendSize) = (buffer, source, (uint)offset, (uint)piece.Length);
                }

                offset += piece.Length;
                data = data.Slice(piece.Length);
            }

            return true;
        }

        /// <summary>The draws recorded so far still read what was written to the buffer.</summary>
        public void BeforeRelease(SdlGpuBuffer buffer)
        {
            if (_appendBuffer == buffer)
            {
                RecordAppend();
                _appendBuffer = null;
            }

            Forget(buffer, IntPtr.Zero);
        }

        public void BeforeRelease(IntPtr texture) => Forget(null, texture);

        // What is recorded stays so; it is not made again.
        private void Forget(SdlGpuBuffer buffer, IntPtr texture)
        {
            int kept = 0;

            for (int i = 0; i < _copies.Count; i++)
            {
                if (_copies[i].Buffer != buffer || _copies[i].Texture != texture)
                {
                    _copies[kept++] = _copies[i];
                }
            }

            _copies.RemoveRange(kept, _copies.Count - kept);
        }

        private void RecordAppend()
        {
            if (_appendSize != 0)
            {
                Record(_appendBuffer, _appendSource, _appendOffset, _appendSize, false);
                _appendSize = 0;
            }
        }

        private void Record(SdlGpuBuffer buffer, uint source, uint offset, uint size, bool cycle) =>
            Add(new Copy { Buffer = buffer, Source = source, Offset = offset, Size = size, Cycle = cycle });

        private void Add(in Copy copy)
        {
            _copies.Add(copy);

            if (_commands != IntPtr.Zero)
            {
                Record(copy);
            }
        }

        private void Record(in Copy copy)
        {
            if (copy.Buffer != null)
            {
                var from = new SDL_GPUTransferBufferLocation { transfer_buffer = _ring, offset = copy.Source };
                var to = new SDL_GPUBufferRegion { buffer = copy.Buffer.Handle, offset = copy.Offset, size = copy.Size };
                _api.UploadToBuffer(_pass, from, to, copy.Cycle);

                return;
            }

            var source = new SDL_GPUTextureTransferInfo { transfer_buffer = _ring, offset = copy.Source, pixels_per_row = copy.RowPixels, rows_per_layer = (uint)copy.Rect.Height };
            var destination = new SDL_GPUTextureRegion
            {
                texture = copy.Texture, x = (uint)copy.Rect.X, y = (uint)copy.Rect.Y, w = (uint)copy.Rect.Width, h = (uint)copy.Rect.Height, d = 1
            };

            // never cycled: that would lose the rest of an atlas, and keep a second texture for the rest of its life
            _api.UploadToTexture(_pass, source, destination, false);
        }

        /// <summary>Submits what was recorded, if anything. It frees no part of the ring: see <see cref="Done"/>.</summary>
        /// <returns>False: it goes with the next submit.</returns>
        public bool Submit()
        {
            if (_stopped)
            {
                return false;
            }

            RecordAppend();

            if (_commands == IntPtr.Zero && _copies.Count != 0)
            {
                Begin(); // left from a failure, and nothing new came
            }

            bool good = !_refused;
            _refused = _full = false;

            if (_memory != null)
            {
                _api.Unmap(_device, _ring);
                _memory = null;
            }

            if (_commands != IntPtr.Zero)
            {
                _api.EndCopy(_pass);
                Submits++;

                // Without a fence there is nothing to wait for, but the GPU may have got it all the same. The next submit that
                // has one is done after it, and only then is the memory of both free.
                if (_markCount == MaxMarks && !WaitForOldest())
                {
                    good = _api.Submit(_commands);
                }
                else
                {
                    IntPtr fence = _api.SubmitWithFence(_commands);
                    good = fence != IntPtr.Zero;

                    if (good)
                    {
                        _marks[(_firstMark + _markCount++) % MaxMarks] = new Mark { Fence = fence, End = _head };
                    }
                }

                _commands = _pass = IntPtr.Zero;

                if (good)
                {
                    _copies.Clear();
                }
                else
                {
                    Failed();
                }
            }

            return good;
        }

        // A released fence goes straight back into SDL's pool, and the next submit may take and reset it before it looks which
        // command buffers are done. So the fences that are done are counted before a submit and released after it: inside it
        // SDL sees them done and lets go of what their command buffers used.

        /// <summary>How many of the oldest submits are done.</summary>
        public int Done()
        {
            int count = 0;

            while (count < _markCount && _api.IsDone(_device, _marks[(_firstMark + count) % MaxMarks].Fence))
            {
                count++;
            }

            return count;
        }

        /// <param name="count">What <see cref="Done"/> gave before the last submit. Nothing may be freed between the two: these would then be
        /// submits that nobody asked about.</param>
        /// <param name="wait">SDL did not look in that submit which command buffers are done: it does in a wait, which returns at
        /// once here.</param>
        public void Free(int count, bool wait)
        {
            while (count-- > 0 && _markCount != 0)
            {
                if (!wait)
                {
                    FreeOldest();
                }
                else if (!Release())
                {
                    return;
                }
            }
        }

        /// <summary>Counts a failure, of the uploads or of the drawing: there is one reason for both, the last.</summary>
        public void Failed()
        {
            Failures++;
            FailureReason = _api.Error;
            Failing?.Invoke(FailureReason);
        }

        private bool WaitForOldest()
        {
            if (!_api.IsDone(_device, _marks[_firstMark].Fence))
            {
                Waits++;
            }

            return Release();
        }

        // Also when it is done: Vulkan and Direct3D 12 let go of what the command buffer used only in a wait or a submit.
        /// <returns>False: the wait failed, which proves nothing, and nothing is freed.</returns>
        private bool Release()
        {
            if (!_api.Wait(_device, _marks[_firstMark].Fence))
            {
                return false;
            }

            FreeOldest();

            return true;
        }

        private void FreeOldest()
        {
            Mark oldest = _marks[_firstMark];
            _api.ReleaseFence(_device, oldest.Fence);
            _tail = oldest.End;
            _firstMark = (_firstMark + 1) % MaxMarks;
            _markCount--;
        }

        /// <summary>A part of the ring, and a copy pass to record its upload in.</summary>
        /// <param name="bytes">At most <see cref="MaxPiece"/>.</param>
        /// <param name="alignment">A power of two, at most half the ring.</param>
        /// <returns>Null when the ring cannot be mapped or stays full: the upload is lost.</returns>
        private byte* Reserve(int bytes, int alignment, out uint offset)
        {
            offset = 0;

            if (_full || _stopped)
            {
                return null; // asking once a frame is enough
            }

            long start = (_head + alignment - 1) & ~(alignment - 1L);

            if (start % RingSize + bytes > RingSize)
            {
                start = (start / RingSize + 1) * RingSize; // what is left at the end is too short
            }

            while (start + bytes - _tail > RingSize)
            {
                if (!MakeRoom())
                {
                    Failed();
                    _full = true;

                    return null;
                }
            }

            offset = (uint)(start % RingSize);

            if (_commands == IntPtr.Zero)
            {
                Begin();
            }

            if (_memory == null)
            {
                return null;
            }

            _head = start + bytes;

            return _memory + offset;
        }

        // Only on proof: see the class.
        private bool MakeRoom()
        {
            // This frame filled the ring alone. What cannot be sent keeps its memory, so once more after a failure.
            if (_markCount == 0 && !Submit() && !Submit())
            {
                return false;
            }

            if (_markCount != 0 && WaitForOldest())
            {
                return true;
            }

            Waits++;

            // uploads that no submit took yet still need their memory
            if (_commands != IntPtr.Zero || _copies.Count != 0 || !_api.WaitIdle(_device))
            {
                return false;
            }

            while (_markCount != 0)
            {
                FreeOldest();
            }

            _tail = _head;

            return true;
        }

        // Maps the ring and opens the copy pass, with what an earlier submit did not take. Without a command buffer the ring is
        // filled all the same, and the uploads wait for the next one.
        private void Begin()
        {
            if (_refused)
            {
                return; // asking once a frame is enough
            }

            if (_memory == null)
            {
                _memory = _api.Map(_device, _ring, false);
            }

            _commands = _memory == null ? IntPtr.Zero : _api.AcquireCommands(_device);

            if (_commands == IntPtr.Zero)
            {
                _refused = true;
                Failed();

                return;
            }

            _pass = _api.BeginCopy(_commands);

            foreach (ref readonly Copy copy in CollectionsMarshal.AsSpan(_copies))
            {
                if (copy.Cycle)
                {
                    copy.Buffer.Cycles++; // a pass that has it bound binds it again
                }

                Record(copy);
            }
        }

        /// <summary>What is recorded and not submitted is lost.</summary>
        public void Dispose()
        {
            if (_stopped)
            {
                return;
            }

            if (_memory != null)
            {
                _api.Unmap(_device, _ring);
                _memory = null;
            }

            if (_commands != IntPtr.Zero)
            {
                _api.EndCopy(_pass);
                _api.Cancel(_commands);
                _commands = _pass = IntPtr.Zero;
            }

            _appendSize = 0;
            _copies.Clear();

            // A fence that is not done must not go back into SDL's pool: on Direct3D 12 SDL_DestroyGPUDevice would take it for
            // its own wait, the old signal would end that early, and the device would go while the GPU draws.
            // So one that cannot be waited for is left to the device.
            while (_markCount != 0 && Release())
            {
            }

            _api.ReleaseTransferBuffer(_device, _ring);
        }
    }
}
