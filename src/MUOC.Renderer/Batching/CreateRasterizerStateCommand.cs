// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace MUOC.Renderer.Batching
{
    [StructLayout(LayoutKind.Sequential)]
    public struct CreateRasterizerStateCommand
    {
        public int type;

        public IntPtr id;
        public CullMode CullMode;
        public FillMode FillMode;
        public float DepthBias;
        public bool MultiSample;
        public bool ScissorTestEnabled;
        public float SlopeScaleDepthBias;
    }
}