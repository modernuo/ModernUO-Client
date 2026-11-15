// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System.Runtime.InteropServices;

namespace MUOC.Renderer.Batching
{
    [StructLayout(LayoutKind.Sequential)]
    public struct ScissorCommand
    {
        public int type;

        public int x;
        public int y;
        public int w;
        public int h;
    }
}