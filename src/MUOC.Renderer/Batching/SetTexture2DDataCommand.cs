// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace MUOC.Renderer.Batching
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SetTexture2DDataCommand
    {
        public int type;

        public IntPtr id;
        public SurfaceFormat format;
        public int x;
        public int y;
        public int width;
        public int height;
        public int level;
        public IntPtr data;
        public int data_length;
    }
}