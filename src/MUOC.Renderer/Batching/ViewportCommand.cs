// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System.Runtime.InteropServices;

namespace MUOC.Renderer.Batching
{
    [StructLayout(LayoutKind.Sequential)]
    public struct ViewportCommand
    {
        public int Type;

        public int X;
        public int y;
        public int w;
        public int h;
    }
}