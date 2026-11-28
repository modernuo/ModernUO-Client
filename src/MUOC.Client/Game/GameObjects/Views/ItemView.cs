// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Collections.Generic;
using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using MUOC.IO;
using MUOC.Assets;
using MUOC.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MathHelper = MUOC.Utility.MathHelper;

namespace MUOC.Game.GameObjects
{
    internal partial class Item
    {
        /// <summary>The draw offset the view (from the atlas UV) and ItemSpriteExtract (from the pack) store for art of this size.</summary>
        internal static void PickEntryFromSize(int width, int height, out int entryWidth, out int entryHeight)
        {
            entryWidth = (short)((width >> 1) - 22);
            entryHeight = (short)(height - 44);
        }

        /// <summary>
        /// The item pick test's reject: the mouse (relative to the art's top left) is outside the art drawn with that
        /// offset, (Width + 23) * 2 by Height + 44 pixels, including the stack's second sprite 5 px further.
        /// </summary>
        internal static bool OutsidePickBounds(int entryWidth, int entryHeight, int mouseX, int mouseY)
            => mouseX < -5 || mouseY < -5 || mouseX >= (entryWidth + 23) * 2 || mouseY >= entryHeight + 44;

        internal static bool OutsidePickBounds(int entryWidth, int entryHeight, int mouseX, int mouseY,
            in ResolvedItemVisual visual)
        {
            if (!visual.Stack) return OutsidePickBounds(entryWidth, entryHeight, mouseX, mouseY);
            int width = (entryWidth + 23) * 2, height = entryHeight + 44;
            return mouseX < System.Math.Min(0, (int)visual.StackOffset.X) || mouseY < System.Math.Min(0, (int)visual.StackOffset.Y) ||
                mouseX >= width + System.Math.Max(0, (int)visual.StackOffset.X) || mouseY >= height + System.Math.Max(0, (int)visual.StackOffset.Y);
        }

        // the art item's pick test after its drawn graphic is resolved: the stored draw offset, the bounds reject, the pixels
        private bool PickArt(ushort graphic, ushort itemGraphic, bool isMulti, ref StaticTiles tile)
        {
            ref ArtEntry index = ref Client.Game.UO.FileManager.Arts.GetEntry(graphic + 0x4000);

            // an item seen for the first time has no stored draw offset yet: store the one the view and ItemSpriteExtract
            // store when they draw it (from the pack's sprite size), so the reject below works before the first draw
            // instead of decoding the art of every new item in the walk (its art decodes on a worker, FirstSightArt). A
            // sprite the pack lacks, and MUOC_ART_SYNC=1, keep the old path
            var packSprites = Client.Game.UO.FileManager.Arts.PackSpriteEntries;
            uint spriteIdx = graphic + 0x4000u;

            // T7b part 2b: the offset the extract stored when it drew this graphic for this item last draw
            // (the Legacy sink, or the Gpu world's extracts), else the art entry's
            bool records = Scenes.SpritePickTable.TryItemArt(this, graphic, in index, out int entryW, out int entryH);

            if (!records)
            {
                entryW = index.Width;
                entryH = index.Height;
            }

            bool sized = (entryW | entryH) != 0;

            if (!sized && global::MUOC.Game.Map.Map.ArtWait && spriteIdx < (uint)packSprites.Length && packSprites[spriteIdx].OrigW != 0 && packSprites[spriteIdx].OrigH != 0)
            {
                PickEntryFromSize(packSprites[spriteIdx].OrigW, packSprites[spriteIdx].OrigH, out entryW, out entryH);
                sized = true;

                if (!records)
                {
                    index.Width = entryW;
                    index.Height = entryH;
                }
            }

            Point position = RealScreenPosition;
            Vector3 offset = ItemOffsets.Read(this);
            position.X += (int)offset.X;
            position.Y += (int)(offset.Y + offset.Z);
            position.X -= entryW;
            position.Y -= entryH;

            // the drawn art is at most (Width + 23) * 2 by Height + 44 pixels (the view and ItemSpriteExtract store
            // those offsets when they draw it; 0, 0 = not drawn yet or 44 x 44, unless sized from the pack above), and
            // a stack is tested 5 px further:
            // reject the mouse outside that before the art lookup (most of the per-item picking cost in big scenes)
            int mouseX = SelectedObject.TranslatedMousePositionByViewport.X - position.X;
            int mouseY = SelectedObject.TranslatedMousePositionByViewport.Y - position.Y;

            var visual = ItemVisualRules.Resolve(RenderFactResolver.Current, itemGraphic, Amount, isMulti, MultiGraphic, tile.IsStackable);
            if (sized && OutsidePickBounds(entryW, entryH, mouseX, mouseY, visual))
            {
                // not under the mouse: its art (the frame drawn now) decodes on a worker if it isn't in the atlas yet
                // (an item whose graphic changed in place, an atlas reload); an item under the mouse decodes below
                global::MUOC.Game.Map.FirstSightArt.RequestStatic(graphic, frames: false);

                if (Scenes.PrepCheck.On)
                {
                    Scenes.PrepCheck.PicksRejected++;

                    if (Client.Game.UO.Arts.GetArt(graphic).Texture != null && (Client.Game.UO.Arts.PixelCheck(graphic, mouseX, mouseY) ||
                        visual.Stack && Client.Game.UO.Arts.PixelCheck(graphic, mouseX - visual.StackOffset.X, mouseY - visual.StackOffset.Y)))
                    {
                        Scenes.PrepCheck.PicksWrong++;
                        Scenes.PrepCheck.Sample ??= $"item 0x{Serial:X8} graphic 0x{graphic:X4} mouse {mouseX},{mouseY} entry {entryW},{entryH}";
                    }
                }

                return false;
            }

            if (Client.Game.UO.Arts.GetArt(graphic).Texture != null)
            {
                if (
                    Client.Game.UO.Arts.PixelCheck(
                        graphic,
                        SelectedObject.TranslatedMousePositionByViewport.X - position.X,
                        SelectedObject.TranslatedMousePositionByViewport.Y - position.Y
                    )
                )
                {
                    return true;
                }
                else if (visual.Stack)
                {
                    if (
                        Client.Game.UO.Arts.PixelCheck(
                            graphic,
                            SelectedObject.TranslatedMousePositionByViewport.X - position.X - visual.StackOffset.X,
                            SelectedObject.TranslatedMousePositionByViewport.Y - position.Y - visual.StackOffset.Y
                        )
                    )
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public override bool CheckMouseSelection()
        {
            // pa-itemprep (perf audit #7): the record graphic read once, its tiledata row selected once, and the cheap
            // IsAnimated test before OnGround (Container probes ContainedIn and EquippedOn); the same values and answers
            ushort itemGraphic = Graphic;

            // pick_early_reject (PickBox): a mouse far from an art item's anchor misses whatever art it draws; no tile data,
            // drawn graphic, sprite or art entry read for it (nor the full test's art request; the draw looks the art up)
            if (Scenes.PickBox.ItemActive && itemGraphic != CORPSE_GRAPHIC)
            {
                if (Scenes.PickBox.RejectsItem(this))
                {
                    return false;
                }
            }

            return FullPick(itemGraphic, out _);
        }

        // the pick test after the early reject; drawn: the art graphic it tested (0 for a corpse, or when it stopped first)
        private bool FullPick(ushort itemGraphic, out ushort drawn)
        {
            drawn = 0;

            if (itemGraphic != CORPSE_GRAPHIC)
            {
                if (
                    ReferenceEquals(SelectedObject.Object, this)
                    || World.TargetManager.TargetingState == CursorTarget.MultiPlacement
                )
                {
                    return false;
                }

                bool isMulti = IsMulti;
                ref StaticTiles tile = ref Client.Game.UO.FileManager.TileData.StaticData[isMulti ? MultiGraphic : itemGraphic];
                ushort graphic = WorldDisplayedGraphicOf(itemGraphic);

                if (ItemVisualRules.HasPresentation(this))
                {
                    graphic = StaticRenderFacts.DrawnFrame(this);
                }
                else if (tile.IsAnimated && OnGround)
                {
                    var resolver = RenderFactResolver.Current;
                    if (ProfileManager.CurrentProfile.FieldsType == 2 &&
                        StaticFilters.FieldAppearance(resolver, itemGraphic, graphic, out var replacement, includeItemPresentation: !isMulti))
                        graphic = replacement.Graphic;
                    else
                    {
                        graphic += (ushort)RenderAnimationPhase.For(this, graphic).Offset;
                    }
                }

                drawn = graphic;

                // pa-itemprep (perf audit #7), item_pick_early_reject: a mouse outside every box this art can be tested in
                // misses (ItemPick); MUOC_ITEM_PICK_CHECK runs the full test too and counts a reject it would have hit
                if (Scenes.ItemPick.Enabled || Scenes.ItemPick.Check)
                {
                    bool reject = Scenes.ItemPick.Outside(this, graphic);
#if MUOC_DEVTOOLS
                    if (Scenes.ItemPick.Check)
                    {
                        // the entry's state before the full test sizes it
                        bool unsized = Scenes.ItemPick.EntryUnsized(graphic);
                        bool hit = PickArt(graphic, itemGraphic, isMulti, ref tile);
                        Scenes.ItemPick.Judge(this, graphic, reject, hit, unsized, global::MUOC.Game.Map.Map.ArtWait);

                        return hit;
                    }
#endif

                    if (reject)
                    {
                        Scenes.ItemPick.Rejected(graphic);

                        return false;
                    }
                }

                return PickArt(graphic, itemGraphic, isMulti, ref tile);
            }
            else
            {
                if (!SerialHelper.IsValid(Serial))
                {
                    return false;
                }

                if (ReferenceEquals(SelectedObject.Object, this))
                {
                    return true;
                }

                if (RenderCorpsePicking.TryPick(this, SelectedObject.TranslatedMousePositionByViewport, out bool posePicked)) return posePicked;

                var animations = Client.Game.UO.Animations;

                Point position = RealScreenPosition;
                position.X += 22;
                position.Y += 22;

                Layer corpseLayer = Layer;
                byte direction = (byte)((byte)corpseLayer & 0x7F & 7);

                // T7b part 2b: the mirror bit from the last draw's records (the Legacy sink, or the Gpu world's extracts). The pick
                // doesn't store it back: GetAnimDirection is idempotent for the corpse's fixed direction, so the draw that
                // recorded it left the same bit. Without a record, the bit on the corpse, advanced as before.
                if (Scenes.SpritePickTable.TryCorpse(this, out bool flipped))
                {
                    animations.GetAnimDirection(ref direction, ref flipped);
                }
                else
                {
                    animations.GetAnimDirection(ref direction, ref IsFlipped);
                    flipped = IsFlipped;
                }

                byte animIndex = AnimIndex;
                // a corpse's amount is its body
                ushort corpseBody = Amount;
                bool ishuman =
                    MathHelper.InRange(corpseBody, 0x0190, 0x0193)
                    || MathHelper.InRange(corpseBody, 0x00B7, 0x00BA)
                    || MathHelper.InRange(corpseBody, 0x025D, 0x0260)
                    || MathHelper.InRange(corpseBody, 0x029A, 0x029B)
                    || MathHelper.InRange(corpseBody, 0x02B6, 0x02B7)
                    || corpseBody == 0x03DB
                    || corpseBody == 0x03DF
                    || corpseBody == 0x03E2
                    || corpseBody == 0x02E8
                    || corpseBody == 0x02E9;

                Span<Layer> layers = stackalloc Layer[PaperdollOrder.N];
                int layerCount = LayerRuleEval.CorpseOrder(this, corpseBody, direction, layers); // T3b: from the layering rules data

                for (int i = -1; i < layerCount; i++)
                {
                    // i == -1 draws the base body first, then each equipped layer
                    Layer layer = i == -1 ? Layer.Invalid : layers[i];

                    ushort graphic;

                    if (layer == Layer.Invalid)
                    {
                        // GetGraphicForAnimation for a corpse: its body (corpseBody), unless its layer reads as Mount
                        graphic = corpseLayer == Layer.Mount ? GetVisualGraphicForAnimation() : corpseBody;
                    }
                    else if (ishuman)
                    {
                        Item itemEquip = FindItemByLayer(layer);

                        if (itemEquip == null)
                        {
                            continue;
                        }

                        graphic = itemEquip.ItemData.AnimID;

                        if (
                            Client.Game.UO.FileManager.Animations.EquipConversions.TryGetValue(
                                graphic,
                                out Dictionary<ushort, EquipConvData> map
                            )
                        )
                        {
                            if (map.TryGetValue(graphic, out EquipConvData data))
                            {
                                graphic = data.Graphic;
                            }
                        }
                    }
                    else
                    {
                        continue;
                    }

                    animations.ConvertBodyIfNeeded(ref graphic, isCorpse: IsCorpse);
                    var animGroup = animations.GetAnimType(graphic);
                    var animFlags = animations.GetAnimFlags(graphic);
                    byte group = Client.Game.UO.FileManager.Animations.GetDeathAction(
                        graphic,
                        animFlags,
                        animGroup,
                        UsedLayer
                    );
                    var frames = animations.GetAnimationFrames(
                        graphic,
                        group,
                        direction,
                        out _,
                        out var isUOP,
                        false,
                        IsCorpse
                    );

                    if (frames.IsEmpty)
                    {
                        continue;
                    }

                    if (animIndex < 0)
                    {
                        animIndex = 0;
                    }

                    if (animIndex >= 0)
                    {
                        animIndex = (byte)(animIndex % frames.Length);
                    }

                    ref var spriteInfo = ref frames[animIndex];

                    if (spriteInfo.Texture != null)
                    {
                        int x =
                            position.X
                            - (
                                flipped
                                    ? spriteInfo.UV.Width - spriteInfo.Center.X
                                    : spriteInfo.Center.X
                            );
                        int y = position.Y - (spriteInfo.UV.Height + spriteInfo.Center.Y);

                        if (
                            animations.PixelCheck(
                                graphic,
                                group,
                                direction,
                                isUOP,
                                animIndex,
                                flipped
                                    ? x
                                        + spriteInfo.UV.Width
                                        - SelectedObject.TranslatedMousePositionByViewport.X
                                    : SelectedObject.TranslatedMousePositionByViewport.X - x,
                                SelectedObject.TranslatedMousePositionByViewport.Y - y
                            )
                        )
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }
}
