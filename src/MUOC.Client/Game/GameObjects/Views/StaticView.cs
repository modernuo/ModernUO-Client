// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.Game.Scenes;
using MUOC.IO;
using MUOC.Assets;
using MUOC.Renderer;
using Microsoft.Xna.Framework;

namespace MUOC.Game.GameObjects
{
    internal sealed partial class Static
    {
        private int _canBeTransparent;

        public override bool TransparentTest(int z)
        {
            return RenderRoofFacts.Transparent(this, z, ItemData.Height,
                StaticRenderFacts.CotCapability(this, _canBeTransparent != 0));
        }

        /// <summary>The graphic Draw draws for <paramref name="graphic"/>: a tree's stump when <see cref="ShardRules.StumpsTrees"/>
        /// (light_occlusion's masks use it too).</summary>
        internal static ushort DrawnGraphic(ushort graphic, bool isTree) =>
            isTree && ShardRules.StumpsTrees(ProfileManager.CurrentProfile) ? Constants.TREE_REPLACE_GRAPHIC : graphic;

        // AlphaHue alone is insufficient: spectral hues and shader CoT still blend at 255.
        internal bool HasOpaqueWorldSprite
        {
            get
            {
                GetDrawHue(out ushort hue, out _);
                byte alpha = DrawnAlpha(!StaticFilters.IsTree(OriginalGraphic, Graphic, out _), out bool cot);
                return alpha == byte.MaxValue && (hue & 0x4000) == 0 && !cot;
            }
        }

        // Presentation replacement keeps the source identity and can override the inherited CoT intent.
        private byte DrawnAlpha(bool notTree, out bool cot)
        {
            byte alpha = AlphaHue;
            cot = RenderRoofFacts.CotAllowed(this, notTree && !ItemData.IsFoliage) && TransparentTest(World.Player.Z + 5);
            var scene = Client.Game.GetScene<Scenes.GameScene>();
            cot |= scene != null && scene.StandingFloor(this);
            scene?.GradientSprite(this, ref alpha, ref cot);

            return alpha;
        }

        public override bool Draw(UltimaBatcher2D batcher, int posX, int posY, float depth)
            => DrawParts(batcher, posX, posY, depth, true, true);

        internal bool DrawParts(UltimaBatcher2D batcher, int posX, int posY, float depth, bool drawShadow, bool drawSprite)
        {
#if MUOC_DEVTOOLS
            if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.EnterLegacy(batcher, this);
#endif
            if (Map.MapObjectRecycler.Check && InRecycler)
            {
                Map.MapObjectRecycler.Touched(this, Map.MapObjectRecycler.Site.StaticDraw);
            }

            if (!AllowedToDraw || IsDestroyed)
            {
#if MUOC_DEVTOOLS
                if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.ExitLegacy(batcher);
#endif
                return false;
            }

            ushort graphic = Graphic;
            GetDrawHue(out ushort hue, out bool partial);

            bool isTree = StaticFilters.IsTree(OriginalGraphic, graphic, out _);

            graphic = DrawnGraphic(graphic, isTree);
            byte alpha = DrawnAlpha(!isTree, out bool cot);
            Vector3 hueVec = ShaderHueTranslator.GetHueVector(hue, partial, alpha / 255f, circletrans: cot);
            Client.Game.GetScene<Scenes.GameScene>()?.MarkFloor(this, ref hueVec);

            var shadowFacts = StaticRenderFacts.For(this);
            bool canonicalCaster = isTree || ItemData.IsFoliage || StaticFilters.IsRock(OriginalGraphic, graphic);
            bool caster = RenderProfileGeometry.CastsClassicShadow(shadowFacts.ShadowCaster, canonicalCaster);
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderShadowFactsCheck.StaticCaster(Settings.GlobalSettings.RenderMetadata, OriginalGraphic, graphic, in shadowFacts, canonicalCaster, caster);
#endif
            DrawStaticAnimated(
                this,
                batcher,
                graphic,
                posX,
                posY,
                hueVec,
                drawShadow && ProfileManager.CurrentProfile.ShadowsEnabled
                    && ProfileManager.CurrentProfile.ShadowsStatics
                    && caster,
                depth,
                ProfileManager.CurrentProfile.AnimatedWaterEffect && ItemData.IsWet,
                drawSprite,
                shadowFacts
            );

#if MUOC_DEVTOOLS
            if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.ExitLegacy(batcher);
#endif
            return true;
        }

        private void GetDrawHue(out ushort hue, out bool partial)
        {
            hue = Hue;
            partial = ItemData.IsPartialHue;

            if (ProfileManager.CurrentProfile.HighlightGameObjects && SelectedObject.Object == this)
            {
                hue = Constants.HIGHLIGHT_CURRENT_OBJECT_HUE;
                partial = false;
            }
            else if (
                ProfileManager.CurrentProfile.NoColorObjectsOutOfRange
                && Distance > World.ClientViewRange
            )
            {
                hue = Constants.OUT_RANGE_COLOR;
                partial = false;
            }
            else if (World.Player.IsDead && ProfileManager.CurrentProfile.EnableBlackWhiteEffect)
            {
                hue = Constants.DEAD_RANGE_COLOR;
                partial = false;
            }
        }

        public override bool CheckMouseSelection()
        {
            if (Map.MapObjectRecycler.Check && InRecycler)
            {
                Map.MapObjectRecycler.Touched(this, Map.MapObjectRecycler.Site.StaticPick);
            }

            // pick_early_reject (PickBox): a mouse far from the anchor misses whatever the art; no graphic, tree filter or art
            // entry read for it
            if (PickBox.Active)
            {
                Point anchor = RealScreenPosition;
                Point mouse = SelectedObject.TranslatedMousePositionByViewport;

                if (PickBox.Rejects(mouse.X - anchor.X, mouse.Y - anchor.Y))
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
                    || FoliageIndex != -1
                        && Client.Game.GetScene<GameScene>().FoliageIndex == FoliageIndex
                )
            )
            {
                ushort graphic = Graphic;

                bool isTree = StaticFilters.IsTree(OriginalGraphic, graphic, out _);

                if (isTree && ShardRules.StumpsTrees(ProfileManager.CurrentProfile))
                {
                    graphic = Constants.TREE_REPLACE_GRAPHIC;
                }

                var phase = RenderAnimationPhase.For(this, graphic);
                graphic = phase.PickGraphic(graphic);
                ref ArtEntry index = ref Client.Game.UO.FileManager.Arts.GetEntry(graphic + 0x4000);
                if (phase.Active)
                {
                    var sprites = Client.Game.UO.FileManager.Arts.PackSpriteEntries;
                    uint selected = graphic + 0x4000u;
                    if (selected >= sprites.Length) return false;
                    index.Width = (sprites[selected].OrigW >> 1) - 22;
                    index.Height = sprites[selected].OrigH - 44;
                }

                Point position = RealScreenPosition;
                position.X -= index.Width;
                position.Y -= index.Height;
                int mouseX = SelectedObject.TranslatedMousePositionByViewport.X - position.X;
                int mouseY = SelectedObject.TranslatedMousePositionByViewport.Y - position.Y;

                // most drawn statics are not under the mouse: an entry with a stored draw offset bounds the picker's mask,
                // so reject outside it without the picker. An unset entry (0, 0: not drawn yet, or 44 x 44 art) keeps the
                // picker test. MUOC_PREP_CHECK=1 counts rejects the picker would have hit
                if ((index.Width | index.Height) != 0 && OutsidePickBounds(index.Width, index.Height, mouseX, mouseY))
                {
                    if (PrepCheck.On)
                    {
                        PrepCheck.StaticPicksRejected++;

                        if (Client.Game.UO.Arts.PixelCheck(graphic, mouseX, mouseY))
                        {
                            PrepCheck.StaticPicksWrong++;
                            PrepCheck.Sample ??= $"static graphic 0x{graphic:X4} mouse {mouseX},{mouseY} entry {index.Width},{index.Height}";
                        }
                    }

                    return false;
                }

                return Client.Game.UO.Arts.PixelCheck(graphic, mouseX, mouseY);
            }

            return false;
        }

        /// <summary>
        /// The static pick test's reject. Every writer of an art entry stores ((OrigW &gt;&gt; 1) - 22, OrigH - 44) from the
        /// sprite's untrimmed size, and the picker's mask is OrigW x OrigH, so the mask fits in (Width + 23) * 2 by
        /// Height + 44 pixels from the art's top left: a mouse outside that misses.
        /// </summary>
        internal static bool OutsidePickBounds(int entryWidth, int entryHeight, int mouseX, int mouseY)
            => (uint)mouseX >= (uint)((entryWidth + 23) * 2) || (uint)mouseY >= (uint)(entryHeight + 44);
    }
}
