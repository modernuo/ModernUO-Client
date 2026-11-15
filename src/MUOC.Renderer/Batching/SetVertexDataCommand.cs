// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System;
using System.Runtime.InteropServices;

namespace MUOC.Renderer.Batching
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SetVertexDataCommand
    {
        public int type;

        public IntPtr id;
        public IntPtr vertex_buffer_ptr;
        public int vertex_buffer_length;
    }
}