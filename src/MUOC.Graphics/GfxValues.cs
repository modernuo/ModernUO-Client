using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace MUOC.Graphics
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

    /// <summary>What the backend sent and could not skip, for FrameStats: it adds, the reader resets.</summary>
    public static class GfxCounters
    {
        /// <summary>Applies of a program with its uniforms.</summary>
        public static long Applies;

        /// <summary>Changes of the program.</summary>
        public static int Programs;

        /// <summary>Bindings of vertex or instance buffers.</summary>
        public static int VertexBuffers;
    }

    /// <summary>The parameters of every program. Compared as bytes, so it must have no padding.</summary>
    /// <remarks>
    /// <para>The matrices are for row vectors, as those of XNA: a position is multiplied as
    /// position * <see cref="WorldMatrix"/> * <see cref="MatrixTransform"/>, with the translation in the fourth row.</para>
    /// <para>Pixel centres are at half coordinates (Direct3D 10 and later). IsometricWorld.fx then moves every vertex left and
    /// up by 0.5 / <see cref="ViewportSize"/> in clip space, a quarter of a pixel, and nothing undoes that: a port of the shader
    /// keeps the shift, or its pictures differ.</para>
    /// </remarks>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct GfxUniforms
    {
        public Matrix MatrixTransform;
        public Matrix WorldMatrix;
        public Vector2 ViewportSize;
        public float Brightlight;

        /// <summary>Target pixels. 0: no circle. Above 0: the Full circle, a hole with a soft edge. Below 0: the Gradient circle
        /// of that size, whose alpha is the cube of the distance over the radius.</summary>
        public float CircleOfTransparencyRadius;

        /// <summary>The circle's centre from the viewport's centre, in target pixels, up positive as in clip space.</summary>
        public Vector2 CircleOfTransparencyCentre;

        /// <summary><see cref="GfxProgram.HueGeo"/>: the tile sum the depths are relative to.</summary>
        public float GeoCam;

        /// <summary><see cref="GfxProgram.LandClip"/> and <see cref="GfxProgram.LandSurface"/>.</summary>
        public float LandCameraQ;
    }
}
