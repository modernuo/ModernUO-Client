// SPDX-License-Identifier: BSD-2-Clause
using System;

namespace ClassicUO.Game.Scenes
{
    internal static class LegacyItemUpload
    {
        internal interface ITarget
        {
            void Write(IntPtr data, int bytes);
        }

        // FNA's typed SetData<byte> calls Marshal.SizeOf<byte>(), which allocates 32 B on NativeAOT.
        // Keep the CPU mirror pinned until the synchronous pointer upload has returned.
        internal static unsafe void Write<T>(byte[] data, int bytes, ref T target) where T : struct, ITarget
        {
            fixed (byte* pointer = data.AsSpan(0, bytes))
                target.Write((IntPtr)pointer, bytes);
        }
    }
}
