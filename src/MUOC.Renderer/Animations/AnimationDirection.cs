// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

namespace MUOC.Renderer.Animations
{
    public struct AnimationDirection
    {
        public uint Address;
        public uint Size;
        public byte FrameCount;
        public SpriteInfo[] SpriteInfos;
        public bool IsVerdata;
    }
}
