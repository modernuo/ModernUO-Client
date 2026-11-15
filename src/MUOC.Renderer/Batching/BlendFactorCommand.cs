// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace MUOC.Renderer.Batching
{
    [StructLayout(LayoutKind.Sequential)]
    public struct BlendFactorCommand
    {
        public int type;

        public Color color;
    }
}