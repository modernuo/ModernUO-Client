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
        private static int _active;
        private static long _skippedUploads;

        public static bool Active => Volatile.Read(ref _active) != 0;

        /// <summary>Uploads skipped since the device was lost (the live check expects it to grow while texture uploads stay flat).</summary>
        public static long SkippedUploads => Interlocked.Read(ref _skippedUploads);

        public static void Enter() => Volatile.Write(ref _active, 1);

        /// <summary>B1/B2 hook: a recreated device draws again.</summary>
        public static void Exit() => Volatile.Write(ref _active, 0);

        public static void NoteSkipped() => Interlocked.Increment(ref _skippedUploads);
    }
}
