// SPDX-License-Identifier: BSD-2-Clause

using System.Threading;

namespace ClassicUO.Renderer
{
    /// <summary>
    /// device_lost_survive: the GPU device is lost and the session continues without drawing. Texture uploads that can run
    /// outside a draw (atlas sprites from lookups and first-sight drains, the multi map, the minimap) are skipped while this is
    /// set: on a lost SDL_GPU device every upload waits in a command buffer that can never be submitted, and FNA3D's flush of
    /// a full upload buffer leaks it. Nothing reads the textures until a device recreation (B1/B2), which rebuilds every atlas
    /// from the pack, so the skipped pixels are not needed. Set by GpuDeviceLost (client) only.
    /// </summary>
    public static class GpuSuspend
    {
        private static int _active, _epoch;
        private static long _skippedUploads;

        public static bool Active => Volatile.Read(ref _active) != 0;

        /// <summary>Uploads skipped since the device was lost (the live check expects it to grow while texture uploads stay flat).</summary>
        public static long SkippedUploads => Interlocked.Read(ref _skippedUploads);

        /// <summary>
        /// Counts the suspensions (one per lost device). B2 contract: a sprite, glyph or size cached while
        /// <see cref="Active"/> (an empty atlas rectangle, a null texture) belongs to that epoch's suspension and must be
        /// rebuilt after a recreation, not drawn.
        /// </summary>
        public static int Epoch => Volatile.Read(ref _epoch);

        public static void Enter()
        {
            Interlocked.Increment(ref _epoch);
            Volatile.Write(ref _active, 1);
        }

        /// <summary>B1/B2 hook: a recreated device draws again.</summary>
        public static void Exit() => Volatile.Write(ref _active, 0);

        public static void NoteSkipped() => Interlocked.Increment(ref _skippedUploads);

        private static long _bufferUploads;

        /// <summary>Vertex, index and instance buffer uploads while <see cref="Active"/> (main thread; never reset). The
        /// device_lost_survive status line reports it; it must stay 0. Not counted while the device is live.</summary>
        public static long BufferUploads => Volatile.Read(ref _bufferUploads);

        public static void NoteBufferUpload()
        {
            if (Active)
            {
                _bufferUploads++;
            }
        }
    }
}
