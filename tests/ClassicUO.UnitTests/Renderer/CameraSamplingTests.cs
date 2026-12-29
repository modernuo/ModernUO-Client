// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    /// <summary>Camera.ForPointSampling: no sample of a point-sampled pass on a texel edge, at any zoom step and world offset.</summary>
    public class CameraSamplingTests
    {
        // the sprite shader moves the quad a quarter pixel up and left, so a pixel samples 0.75 past its corner
        private const double SamplePoint = 0.75;

        // the smallest distance, in texels, of any sample from an edge of art on whole or half world pixels
        private static double Clearance(float zoom, bool biased)
        {
            var camera = new Camera(0.5f, 2.5f, 0.1f) { Bounds = new Rectangle(0, 0, 1280, 720), Zoom = zoom };
            double least = double.MaxValue;

            for (int offset = 30000; offset < 30050; offset++)
            {
                camera.SetWorldOffset(offset, -offset);
                Matrix view = camera.ViewTransformMatrix;
                Matrix m = biased ? Camera.ForPointSampling(in view) : view;

                for (int p = 0; p < 720; p++)
                {
                    double x = (p + SamplePoint - m.M41) / m.M11 * 2, y = (p + SamplePoint - m.M42) / m.M22 * 2;
                    least = Math.Min(least, Math.Min(Math.Abs(x - Math.Round(x)), Math.Abs(y - Math.Round(y))) / 2);
                }
            }

            return least;
        }

        [Fact]
        public void EveryZoomStepSamplesClearOfTheTexelEdges()
        {
            for (int step = 5; step <= 25; step++)
            {
                double clearance = Clearance(step / 10f, true);
                Assert.True(clearance > 0.01, $"zoom {step / 10f}: a sample is {clearance} texels from an edge");
            }
        }

        [Theory]
        [InlineData(0.8f)]
        [InlineData(1.2f)]
        public void WithoutTheBiasSomeZoomsSampleOnTheEdges(float zoom) => Assert.True(Clearance(zoom, false) < 0.001);

        [Fact]
        public void TheBiasMovesTheDrawingOnly()
        {
            var camera = new Camera(0.5f, 2.5f, 0.1f) { Bounds = new Rectangle(0, 0, 1280, 720), Zoom = 0.8f };
            Matrix view = camera.ViewTransformMatrix;
            Matrix m = Camera.ForPointSampling(in view);

            Assert.Equal(view, camera.ViewTransformMatrix);
            Assert.Equal(view.M11, m.M11);
            Assert.Equal(view.M22, m.M22);
            Assert.InRange(view.M41 - m.M41, 0.015f, 0.016f);
            Assert.InRange(view.M42 - m.M42, 0.015f, 0.016f);
        }
    }
}
