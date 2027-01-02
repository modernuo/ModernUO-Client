// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using MUOC.IO;
using MUOC.Assets;
using MUOC.Renderer;
using Microsoft.Xna.Framework;

namespace MUOC.Game.GameObjects
{
    internal partial class Multi
    {
        private int _canBeTransparent;
        public bool IsHousePreview;

        public override bool TransparentTest(int z)
        {
            return RenderRoofFacts.Transparent(this, z, ItemData.Height,
                StaticRenderFacts.CotCapability(this, _canBeTransparent != 0));
        }

        /// <summary>Where Draw draws the piece anchored at (x, y): moved by its render offset (a moving boat); light_occlusion's
        /// masks use it too.</summary>
        internal void DrawPosition(ref int x, ref int y)
        {
            x += (int)Offset.X;
            y += (int)(Offset.Y + Offset.Z);
        }

        /// <summary>
        /// Draw skips the piece: a custom house component ignored in render, or a guide on the edge of the plot while the
        /// selected wall cannot go there. The guide's tile can still be clicked (FullPick reads the flags itself).
        /// </summary>
        internal bool IgnoredInRender =>
            State != 0
            && ((State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_IGNORE_IN_RENDER) != 0
                || (State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_PERIMETER) != 0
                    && World.CustomHouseManager?.ShowPerimeterGuide(this) != true);

        /// <summary>The alpha Draw gives the piece: 192 for a custom house component drawn transparent, else AlphaHue.</summary>
        internal byte DrawnAlpha => (State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT) != 0 ? (byte)192 : AlphaHue;

        // Match Draw's custom-house state, tint overrides, CoT and preview alpha.
        internal bool HasOpaqueWorldSprite
        {
            get
            {
                Vector3 hue = GetDrawHue();
                return !IgnoredInRender && hue.Z == 1f && hue.Y != ShaderHueTranslator.SHADER_SPECTRAL;
            }
        }

        private Vector3 GetDrawHue()
        {
            ushort hue = (State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_INCORRECT_PLACE) != 0 ? (ushort)0x002B : Hue;
            bool partial = ItemData.IsPartialHue;

            Profile currentProfile = ProfileManager.CurrentProfile;

            if (currentProfile.HighlightGameObjects && SelectedObject.Object == this)
            {
                hue = Constants.HIGHLIGHT_CURRENT_OBJECT_HUE;
                partial = false;
            }
            else if (currentProfile.NoColorObjectsOutOfRange && Distance > World.ClientViewRange)
            {
                hue = Constants.OUT_RANGE_COLOR;
                partial = false;
            }
            else if (World.Player.IsDead && currentProfile.EnableBlackWhiteEffect)
            {
                hue = Constants.DEAD_RANGE_COLOR;
                partial = false;
            }
            bool cot = RenderRoofFacts.CotAllowed(this, true) && TransparentTest(World.Player.Z + 5);
            byte alpha = DrawnAlpha;
            var scene = Client.Game.GetScene<Scenes.GameScene>();
            bool gradient = scene is { ShaderGradientActive: true };
            cot |= scene != null && scene.StandingFloor(this);

            if (gradient)
            {
                // a custom house component drawn transparent keeps its alpha instead of the circle's
                byte own = alpha;
                scene.GradientSprite(this, ref alpha, ref cot);

                if (cot && (State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT) != 0)
                {
                    alpha = own;
                    cot = false;
                }
            }

            Vector3 result = ShaderHueTranslator.GetHueVector(hue, partial, alpha / 255f, circletrans: cot);
            if (IsHousePreview)
            {
                // above 1 is the circle's mark, which the Gradient keeps
                result.Z = gradient && cot ? 1f + (result.Z - 1f) * 0.5f : result.Z * 0.5f;
            }
            scene?.MarkFloor(this, ref result);
            return result;
        }

        public override bool Draw(UltimaBatcher2D batcher, int posX, int posY, float depth)
        {
            if (!AllowedToDraw || IsDestroyed)
            {
                return false;
            }

            if (State != 0)
            {
                if (IgnoredInRender)
                {
                    return false;
                }

                if ((State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT) != 0)
                {
                    AlphaHue = 192;
                    depth -= 0.01f;
                }
            }

            ushort graphic = Graphic;
            Vector3 hueVec = GetDrawHue();

            DrawPosition(ref posX, ref posY);

            DrawStaticAnimated(this, batcher, graphic, posX, posY, hueVec, false, depth);

            return true;
        }

        /// <summary>
        /// Where View.DrawStaticAnimated puts the top left of a <paramref name="width"/> x <paramref name="height"/> art
        /// sprite drawn at (<paramref name="x"/>, <paramref name="y"/>): the anchor it stores on the art entry, from the
        /// atlas UV (the pack's untrimmed size).
        /// </summary>
        internal static void SpriteTopLeft(int x, int y, int width, int height, out int left, out int top)
        {
            Item.PickEntryFromSize(width, height, out int entryWidth, out int entryHeight);
            left = x - entryWidth;
            top = y - entryHeight;
        }

        public override bool CheckMouseSelection()
        {
            // pick_early_reject (PickBox): a mouse far from the anchor (moved by the boat's Offset) misses whatever the art;
            // no state, graphic, art entry or sprite read for it
            if (Scenes.PickBox.Active)
            {
                Point anchor = RealScreenPosition;
                Point mouse = SelectedObject.TranslatedMousePositionByViewport;

                if (Scenes.PickBox.Rejects(mouse.X - (anchor.X + (int)Offset.X), mouse.Y - (anchor.Y + (int)(Offset.Y + Offset.Z))))
                {
                    return false;
                }
            }

            return FullPick();
        }

        // the pick test after the early reject
        private bool FullPick()
        {
            if (
                !(
                    SelectedObject.Object == this
                    || IsHousePreview
                    || FoliageIndex != -1
                        && Client.Game.GetScene<GameScene>().FoliageIndex == FoliageIndex
                )
            )
            {
                if (State != 0)
                {
                    if (
                        (
                            State
                            & (
                                CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_IGNORE_IN_RENDER
                                | CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_PREVIEW
                            )
                        ) != 0
                    )
                    {
                        return false;
                    }
                }

                // the sprite Draw draws (DrawStaticAnimated: the current animation frame, the boat's Offset), anchored from
                // the pack's sprite size: the art can be in the atlas (first-sight prefetch) before the first draw stores
                // the anchor on the art entry
                var arts = Client.Game.UO.FileManager.Arts;
                ushort drawn = (ushort)(Graphic + RenderAnimationPhase.For(this, Graphic).Offset);
                var sprites = arts.PackSpriteEntries;
                uint idx = drawn + 0x4000u;

                if (idx >= (uint)sprites.Length || sprites[idx].OrigW == 0 || sprites[idx].OrigH == 0)
                {
                    return false;
                }

                Point position = RealScreenPosition;
                position.X += (int)Offset.X;
                position.Y += (int)(Offset.Y + Offset.Z);
                SpriteTopLeft(position.X, position.Y, sprites[idx].OrigW, sprites[idx].OrigH, out int left, out int top);
                int mouseX = SelectedObject.TranslatedMousePositionByViewport.X - left;
                int mouseY = SelectedObject.TranslatedMousePositionByViewport.Y - top;

                // the picker's mask is the sprite's untrimmed size: a mouse outside it misses without the picker.
                // MUOC_PREP_CHECK=1 counts rejects the picker would have hit
                if (OutsideSprite(sprites[idx].OrigW, sprites[idx].OrigH, mouseX, mouseY))
                {
                    if (Scenes.PrepCheck.On)
                    {
                        Scenes.PrepCheck.StaticPicksRejected++;

                        if (Client.Game.UO.Arts.PixelCheck(drawn, mouseX, mouseY))
                        {
                            Scenes.PrepCheck.StaticPicksWrong++;
                            Scenes.PrepCheck.Sample ??= $"multi at {X},{Y},{Z} graphic 0x{drawn:X4} mouse {mouseX},{mouseY} sprite {sprites[idx].OrigW}x{sprites[idx].OrigH}";
                        }
                    }

                    return false;
                }

                return Client.Game.UO.Arts.PixelCheck(drawn, mouseX, mouseY);
            }

            return false;
        }

        /// <summary>Outside a <paramref name="width"/> x <paramref name="height"/> mask: the pixel picker's size test.</summary>
        internal static bool OutsideSprite(int width, int height, int mouseX, int mouseY)
            => (uint)mouseX >= (uint)width || (uint)mouseY >= (uint)height;
    }
}
