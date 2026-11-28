// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Runtime.CompilerServices;
using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.IO;
using MUOC.Assets;
using MUOC.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MUOC.Game.GameObjects
{
    enum ObjectHandlesStatus
    {
        NONE,
        OPEN,
        CLOSED,
        DISPLAYING
    }

    internal abstract partial class GameObject
    {
        public byte AlphaHue;
        // mobile_fade_in off: the next walk sets AlphaHue to its target at once (MobileFadeIn.Created)
        public bool AlphaSnap;
        public bool AllowedToDraw = true;
        public bool InChunkMesh;
        public int MeshSpriteIndex = -1;
        // GameScene's frame stamp when the list fill decided to draw this object (the GPU world pass reads it)
        public uint DrawnFrame;
        // T7b part 2b: this object's entry in SpritePickTable (the draw stamp it was recorded under, and its slot)
        internal uint PickStamp;
        internal int PickSlot;
        public ObjectHandlesStatus ObjectHandlesStatus;
        public Rectangle FrameInfo;
        protected bool IsFlipped;

        /// <summary>The mirror bit Draw keeps (GetAnimDirection history) for mobiles and corpses; the ECS sprite path writes it back for picking.</summary>
        internal bool ViewFlipped
        {
            get => IsFlipped;
            set => IsFlipped = value;
        }

        /// <summary>The view's draw: Land, Static and Multi only. Mobiles, items and effects draw through the ECS extracts' sinks
        /// (LegacySpriteSink, EffectSpriteSink, GpuWorldRenderer); T9 S8a deleted their view bodies, so they draw nothing here.</summary>
        public virtual bool Draw(UltimaBatcher2D batcher, int posX, int posY, float depth) => false;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float CalculateDepthZ()
        {
            int x = X;
            int y = Y;
            int z = PriorityZ;
            Vector3 offset = ScreenOffset;

            // Offsets are in SCREEN coordinates
            if (offset.X > 0 && offset.Y < 0)
            {
                // North
            }
            else if (offset.X > 0 && offset.Y == 0)
            {
                // Northeast
                x++;
            }
            else if (offset.X > 0 && offset.Y > 0)
            {
                // East
                z += Math.Max(0, (int)offset.Z);
                x++;
            }
            else if (offset.X == 0 && offset.Y > 0)
            {
                // Southeast
                x++;
                y++;
            }
            else if (offset.X < 0 && offset.Y > 0)
            {
                // South
                z += Math.Max(0, (int)offset.Z);
                y++;
            }
            else if (offset.X < 0 && offset.Y == 0)
            {
                // Southwest
                y++;
            }
            else if (offset.X < 0 && offset.Y > 0)
            {
                // West
            }
            else if (offset.X == 0 && offset.Y < 0)
            {
                // Northwest
            }

            float result = (x + y) + (127 + z) * 0.01f;
#if MUOC_DEVTOOLS
            if (MUOC.Game.Scenes.DeviceFixture.Active) result = MUOC.Game.Scenes.DeviceFixture.Depth(this, result);
#endif
            return result;
        }

        public Rectangle GetOnScreenRectangle()
        {
            Rectangle prect = Rectangle.Empty;

            Vector3 offset = ScreenOffset;
            prect.X = (int)(RealScreenPosition.X - FrameInfo.X + 22 + offset.X);
            prect.Y = (int)(RealScreenPosition.Y - FrameInfo.Y + 22 + (offset.Y - offset.Z));
            prect.Width = FrameInfo.Width;
            prect.Height = FrameInfo.Height;

            return prect;
        }

        public virtual bool TransparentTest(int z)
        {
            return false;
        }

        protected static void DrawStatic(
            UltimaBatcher2D batcher,
            ushort graphic,
            int x,
            int y,
            Vector3 hue,
            float depth,
            bool isWet = false
        )
        {
            ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(graphic);

            if (artInfo.Texture != null)
            {
                ref ArtEntry index = ref Client.Game.UO.FileManager.Arts.GetEntry(graphic + 0x4000);
                index.Width = (short)((artInfo.UV.Width >> 1) - 22);
                index.Height = (short)(artInfo.UV.Height - 44);

                x -= index.Width;
                y -= index.Height;

                var pos = new Vector2(x, y);
                var scale = Vector2.One;
                if (isWet)
                {
                    batcher.Draw(
                        artInfo.Texture,
                        pos,
                        artInfo.UV,
                        hue,
                        0f,
                        Vector2.Zero,
                        scale,
                        SpriteEffects.None,
                        depth + 0.5f
                    );

                    var sin = (float)Math.Sin(Time.Ticks / 1000f);
                    var cos = (float)Math.Cos(Time.Ticks / 1000f);
                    scale = new Vector2(1.1f + sin * 0.1f, 1.1f + cos * 0.5f * 0.1f);
                }

                batcher.Draw(
                    artInfo.Texture,
                    pos,
                    artInfo.UV,
                    hue,
                    0f,
                    Vector2.Zero,
                    scale,
                    SpriteEffects.None,
                    depth + 0.5f
                );
            }
        }

        /// <summary>The art <see cref="DrawStaticAnimated"/> draws for <paramref name="graphic"/> at (x, y): the animated frame
        /// (returned), its sprite and top left (<paramref name="left"/>, <paramref name="top"/>). light_occlusion's masks resolve
        /// statics and multi pieces through it, so a mask is the drawn sprite.</summary>
        internal static ushort StaticArt(ushort graphic, int x, int y, out SpriteInfo art, out int left, out int top)
            => StaticArt(null, graphic, x, y, out art, out left, out top);

        internal static ushort StaticArt(GameObject source, ushort graphic, int x, int y, out SpriteInfo art, out int left, out int top)
        {
            ref ArtEntry index = ref Client.Game.UO.FileManager.Arts.GetEntry(graphic + 0x4000);
            ushort drawn = (ushort)(graphic + (source == null ? index.AnimOffset : RenderAnimationPhase.For(source, graphic).Offset));
            art = Client.Game.UO.Arts.GetArt(drawn);
            left = x - ((art.UV.Width >> 1) - 22);
            top = y - (art.UV.Height - 44);

            return drawn;
        }

        protected static void DrawStaticAnimated(
            UltimaBatcher2D batcher,
            ushort graphic,
            int x,
            int y,
            Vector3 hue,
            bool shadow,
            float depth,
            bool isWet = false,
            bool drawSprite = true,
            Uo.Pack.StaticVisualFacts shadowFacts = default
        )
            => DrawStaticAnimated(null, batcher, graphic, x, y, hue, shadow, depth, isWet, drawSprite, shadowFacts);

        protected static void DrawStaticAnimated(GameObject source, UltimaBatcher2D batcher, ushort graphic,
            int x, int y, Vector3 hue, bool shadow, float depth, bool isWet = false, bool drawSprite = true,
            Uo.Pack.StaticVisualFacts shadowFacts = default)
        {
            var shadowTile = new Uo.Pack.RenderPoint(x, y);
            ushort drawn = StaticArt(source, graphic, x, y, out SpriteInfo artInfo, out x, out y);

            if (artInfo.Texture != null)
            {
                ref ArtEntry index = ref Client.Game.UO.FileManager.Arts.GetEntry(drawn + 0x4000);
                index.Width = (short)((artInfo.UV.Width >> 1) - 22);
                index.Height = (short)(artInfo.UV.Height - 44);

                Vector2 pos = new Vector2(x, y);

                if (shadow)
                {
                    var shadowTop = RenderProfileGeometry.StaticShadowTopLeft(shadowTile, artInfo.UV.Width, artInfo.UV.Height, in shadowFacts);
#if MUOC_DEVTOOLS
                    global::MUOC.Rendering.Diagnostics.RenderShadowFactsCheck.StaticOrigin(graphic, shadowTile, artInfo.UV.Width, artInfo.UV.Height, in shadowFacts, shadowTop);
#endif
                    batcher.DrawShadow(artInfo.Texture, new Vector2(shadowTop.X, shadowTop.Y), artInfo.UV, false, depth + 0.25f);
                }

                if (!drawSprite)
                {
                    return;
                }

                var scale = Vector2.One;
                if (isWet)
                {
                    batcher.Draw(
                        artInfo.Texture,
                        pos,
                        artInfo.UV,
                        hue,
                        0f,
                        Vector2.Zero,
                        scale,
                        SpriteEffects.None,
                        depth + 0.5f
                    );

                    var sin = (float)Math.Sin(Time.Ticks / 1000f);
                    var cos = (float)Math.Cos(Time.Ticks / 1000f);
                    scale = new Vector2(1.1f + sin * 0.1f, 1.1f + cos * 0.5f * 0.1f);
                }

                batcher.Draw(
                    artInfo.Texture,
                    pos,
                    artInfo.UV,
                    hue,
                    0f,
                    Vector2.Zero,
                    scale,
                    SpriteEffects.None,
                    depth + 0.5f
                );
            }
        }
    }
}
