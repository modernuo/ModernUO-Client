// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;

namespace MUOC.Renderer
{
    public static class ScissorStack
    {
        private static readonly Stack<Rectangle> _scissors = new Stack<Rectangle>();

        public static bool HasScissors => _scissors.Count - 1 > 0;

        /// <summary>
        /// Clips <paramref name="scissor"/> to <paramref name="bounds"/> (the current render target). The device rejects a
        /// scissor rect with a negative x, y, width or height, which a gump partly off the
        /// top or left edge produced, e.g. the login gump centred in a window that was briefly smaller than it. Returns
        /// false when nothing is left to draw.
        /// </summary>
        public static bool ClipToBounds(Rectangle scissor, Rectangle bounds, out Rectangle result)
        {
            int minX = Math.Max(bounds.X, scissor.X);
            int minY = Math.Max(bounds.Y, scissor.Y);
            int maxX = Math.Min(bounds.X + bounds.Width, scissor.X + scissor.Width);
            int maxY = Math.Min(bounds.Y + bounds.Height, scissor.Y + scissor.Height);

            if (maxX - minX < 1 || maxY - minY < 1)
            {
                result = Rectangle.Empty;

                return false;
            }

            result = new Rectangle(minX, minY, maxX - minX, maxY - minY);

            return true;
        }

        /// <summary>False when nothing is left to draw. <paramref name="clip"/> is <paramref name="scissor"/> inside the outer
        /// clip and <paramref name="bounds"/>, those of the current target.</summary>
        public static bool PushScissors(Rectangle bounds, Rectangle scissor, out Rectangle clip)
        {
            clip = default;

            if (!ClipToBounds(scissor, bounds, out scissor))
            {
                return false;
            }

            if (_scissors.Count > 0)
            {
                Rectangle parent = _scissors.Peek();
                int minX = Math.Max(parent.X, scissor.X);
                int maxX = Math.Min(parent.X + parent.Width, scissor.X + scissor.Width);

                if (maxX - minX < 1)
                {
                    return false;
                }

                int minY = Math.Max(parent.Y, scissor.Y);
                int maxY = Math.Min(parent.Y + parent.Height, scissor.Y + scissor.Height);

                if (maxY - minY < 1)
                {
                    return false;
                }

                scissor.X = minX;
                scissor.Y = minY;
                scissor.Width = maxX - minX;
                scissor.Height = Math.Max(1, maxY - minY);
            }

            _scissors.Push(scissor);
            clip = scissor;

            return true;
        }

        /// <summary>The clip that is outside of the ended one; empty when there is none.</summary>
        public static Rectangle PopScissors()
        {
            _scissors.Pop();

            return _scissors.Count == 0 ? Rectangle.Empty : _scissors.Peek();
        }

        public static Rectangle CalculateScissors(Matrix batchTransform, int sx, int sy, int sw, int sh)
        {
            Vector2 tmp = new Vector2(sx, sy);
            Vector2.Transform(ref tmp, ref batchTransform, out tmp);

            Rectangle newScissor = new Rectangle
            {
                X = (int) tmp.X, Y = (int) tmp.Y
            };

            tmp.X = sx + sw;
            tmp.Y = sy + sh;
            Vector2.Transform(ref tmp, ref batchTransform, out tmp);
            newScissor.Width = (int) tmp.X - newScissor.X;
            newScissor.Height = (int) tmp.Y - newScissor.Y;

            return newScissor;
        }
    }
}