// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using MUOC.Assets;
using MUOC.IO;

namespace MUOC.Renderer.Animations
{
    public class AnimationGroup
    {
        public AnimationDirection[] Direction = new AnimationDirection[
            AnimationsLoader.MAX_DIRECTIONS
        ];
    }

    public class AnimationGroupUop : AnimationGroup
    {
        public uint CompressedLength;
        public uint DecompressedLength;
        public CompressionType CompressionType;
        public int FileIndex;
        public uint Offset;
    }
}
