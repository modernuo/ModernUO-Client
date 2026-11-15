// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System;
using System.Runtime.InteropServices;

namespace MUOC.Renderer.Batching
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SetIndexDataCommand
    {
        public int type;

        public IntPtr id;
        public IntPtr indices_buffer_ptr;
        public int indices_buffer_length;
    }
}