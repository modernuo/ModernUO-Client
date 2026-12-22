// SPDX-License-Identifier: BSD-2-Clause

using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics
{
    public readonly struct GfxClear
    {
        public GfxClear(Vector4 colour, float depth = 1f, int stencil = 0)
        {
            Colour = colour;
            Depth = depth;
            Stencil = stencil;
        }

        /// <summary>Not a packed colour: the land surface clears to a value outside 0..1.</summary>
        public readonly Vector4 Colour;
        public readonly float Depth;
        public readonly int Stencil;
    }

    /// <summary>The parameters of every program. Compared as bytes, so it must have no padding.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct GfxUniforms
    {
        public Matrix MatrixTransform;
        public Matrix WorldMatrix;
        public Vector2 ViewportSize;
        public float Brightlight;
        public float CircleOfTransparencyRadius;

        /// <summary><see cref="GfxProgram.HueGeo"/>: the tile sum the depths are relative to.</summary>
        public float GeoCam;

        /// <summary><see cref="GfxProgram.LandClip"/> and <see cref="GfxProgram.LandSurface"/>.</summary>
        public float LandCameraQ;
    }
}
