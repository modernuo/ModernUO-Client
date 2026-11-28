// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Ecs;
using ClassicUO.Game.Data;
using ClassicUO.Utility;

namespace ClassicUO.Game
{
    /// <summary>
    /// The pure parts of ClassicUO's mobile drawing (Mobile, MobileView, Animations), ported for the ECS sprite extract.
    /// Each method names the legacy code it reproduces; the unit tests (DynamicSpriteTests) and the golden captures check them.
    /// </summary>
    internal static class AnimationRules
    {
        public const int SIT_OFFSET_Y = 4;

        // Mobile.IsHuman
        public static bool IsHumanBody(ushort g) =>
            g >= 0x0190 && g <= 0x0193
            || g >= 0x00B7 && g <= 0x00BA
            || g >= 0x025D && g <= 0x0260
            || g == 0x029A
            || g == 0x029B
            || g == 0x02B6
            || g == 0x02B7
            || g == 0x03DB
            || g == 0x03DF
            || g == 0x03E2
            || g == 0x02E8
            || g == 0x02E9
            || g == 0x04E5;

        // MobileView's isGargoyle (CV_7000+)
        public static bool IsGargoyleDrawBody(ushort g, bool cv7000) => cv7000 && (g == 666 || g == 667 || g == 0x02B7 || g == 0x02B6);

        // Mobile.IsGargoyle, operator precedence included
        public static bool IsGargoyleProp(ushort g, bool cv7000) => cv7000 && g == 0x029A || g == 0x029B;

        // Mobile.IsDead without the server-set flag
        public static bool IsDeadBody(ushort g) => g == 0x0192 || g == 0x0193 || (g >= 0x025F && g <= 0x0260) || g == 0x2B6 || g == 0x02B7;

        // Mobile.GetGraphicForAnimation
        public static ushort BodyForAnimation(ushort g)
        {
            switch (g)
            {
                case 0x0192:
                case 0x0193:
                    return (ushort)(g - 2);

                case 0x02B6:
                    return 667;

                case 0x02B7:
                    return 666;
            }

            return g;
        }

        // Item.GetGraphicForAnimation for an item on Layer.Mount (shared with the converter and Uo.Client)
        public static ushort MountBody(ushort itemGraphic, ushort animId) => Uo.Pack.MountTable.MountBody(itemGraphic, animId);

        public static ushort VisualMountBody(ushort itemGraphic, ushort animId) => RenderFactResolver.Current.MountBody(itemGraphic, animId);

        /// <summary>Mobile.IsMounted for its mount-layer item (0 = none): not a boat's tiller (IsDrivingBoat), and a mount
        /// body (Item.GetGraphicForAnimation) other than 0xFFFF.</summary>
        public static bool IsMountedBy(uint mountItem, ushort mountGraphic, ushort mountAnimId) =>
            mountItem != 0 && mountGraphic != 0x3E96 && MountBody(mountGraphic, mountAnimId) != 0xFFFF;

        // The Mounts table's per-item rider offset (keyed by the mount item graphic), set for the default (aos) art
        public static sbyte MountOffsetY(ushort itemGraphic) => Uo.Pack.MountTable.OffsetY(itemGraphic);

        /// <summary>
        /// The rider offset every renderer uses (Gpu, Legacy draw and pick, Uo.Client): the pack's seat for the mount body
        /// (<see cref="Renderer.Animations.Animation.GetMountSeat"/>) applied to the item. Relative seats add their shift
        /// to the Mounts table's per-item offset (default packs: the table value exactly; other art changes move the rider
        /// by the mount-height difference). A mount body drawn as a Body.def stand-in it doesn't draw by default has an
        /// absolute seat, the stand-in's own offset, for listed and unlisted items alike (t2a: skeletal mount 793 as horse
        /// 200 and unicorn 122 as horse 228 sit at 0, also on unlisted item 0x007A). See docs/modern-client/bodies.md.
        /// The result is an int (-256..254), never clamped.
        /// </summary>
        public static int MountOffsetY(ushort itemGraphic, Uo.Pack.MountSeat seat) => RenderFactResolver.Current.MountOffsetY(itemGraphic, seat);

        /// <summary>
        /// Animations.GetAnimDirection: UO direction 0..7 to the stored direction 0..4 plus mirroring. Directions 3 and 7
        /// leave <paramref name="mirror"/> as it was, which is why the ECS keeps it as persistent state.
        /// </summary>
        public static void MapDirection(ref byte dir, ref bool mirror)
        {
            switch (dir)
            {
                case 2:
                case 4:
                    mirror = dir == 2;
                    dir = 1;

                    break;

                case 1:
                case 5:
                    mirror = dir == 1;
                    dir = 2;

                    break;

                case 0:
                case 6:
                    mirror = dir == 0;
                    dir = 3;

                    break;

                case 3:
                    dir = 0;

                    break;

                case 7:
                    dir = 4;

                    break;
            }
        }

        /// <summary>
        /// The slots' paint order for a facing (slot indices into <paramref name="order"/>; returns the count): the data's
        /// interned direction orders (EquipDirOrders), else the layer evaluator for looks with effective capability facts when that table is full (legacy cloak fallback otherwise). Used by
        /// MobileSpriteExtract and the checkers, so they see the same order.
        /// </summary>
        public static int PaintOrder(in EquipmentSlots eq, byte facing, Span<byte> order)
        {
            int n = eq.Count;

            if (eq.DirOrder != 0)
            {
                EquipDirOrders.Get(eq.DirOrder, EquipDirOrders.ClassOf(facing), n).CopyTo(order);

                return n;
            }

            if (eq.DirectionCount != 0)
            {
                Span<byte> full = stackalloc byte[PaperdollOrder.N];
                ((ReadOnlySpan<byte>)eq.DirectionLayers).Slice(0, eq.DirectionCount).CopyTo(full);
                int count = LayerRuleEval.Rules.ApplyDirection(Uo.Pack.LayerRuleSet.World, full, eq.DirectionCount, facing,
                    eq.DirectionKey, new Uo.Pack.LayerSubject(eq.DirectionGroup, eq.DirectionFlags, eq.DirectionBody));
                int drawn = 0;
                for (int i = 0; i < count; i++)
                    for (int j = 0; j < n; j++)
                        if (eq.Slots[j].Layer == full[i]) { order[drawn++] = (byte)j; break; }
#if CUO_DEVTOOLS
                global::ClassicUO.Rendering.Diagnostics.RenderCapabilityCheck.ObserveDirection(eq, facing, order.Slice(0, drawn));
#endif
                return drawn;
            }

            Span<byte> layerOf = stackalloc byte[EquipmentSlots.MAX];

            for (int i = 0; i < n; i++)
            {
                order[i] = (byte)i;
                layerOf[i] = eq.Slots[i].Layer;
            }

            return ApplyDirectionCloak(order, n, layerOf, facing, eq.CloakAnchor);
        }

        /// <summary>
        /// The classic in-world cloak move on a slot index list (used only when EquipDirOrders is full): the cloak goes on
        /// top facing north (0), behind facing south (3), else just below the helmet. The full-order move puts it where
        /// Helmet is listed and skips empty layers afterwards; the slots hold only drawn layers, so "below the helmet" is
        /// <paramref name="helmetAnchor"/>, the number of drawn non-cloak slots before Helmet's place in the full order
        /// (<see cref="CloakAnchor"/>). With no helmet drawn the cloak still goes under the weapons, as in MobileView.
        /// </summary>
        public static int ApplyDirectionCloak(Span<byte> order, int count, ReadOnlySpan<byte> layerOf, byte dir, byte helmetAnchor)
        {
            int idx = -1;

            for (int i = 0; i < count; i++)
            {
                if (layerOf[order[i]] == (byte)Layer.Cloak)
                {
                    idx = i;

                    break;
                }
            }

            if (idx < 0)
            {
                return count;
            }

            byte cloak = order[idx];

            for (int i = idx; i < count - 1; i++)
            {
                order[i] = order[i + 1];
            }

            count--;

            int insert;

            if (dir == 0)
            {
                insert = count;
            }
            else if (dir == 3)
            {
                insert = 0;
            }
            else
            {
                insert = Math.Min(helmetAnchor, count);
            }

            for (int i = count; i > insert; i--)
            {
                order[i] = order[i - 1];
            }

            order[insert] = cloak;

            return count + 1;
        }

        /// <summary>
        /// The cloak's "below the helmet" slot for <see cref="ApplyDirectionCloak"/>: how many drawn layers
        /// (<paramref name="slotLayers"/>), not counting the cloak, come before Helmet in <paramref name="fullOrder"/>, the
        /// full layer order (the data's order plus Filter, which always lists Helmet).
        /// </summary>
        public static byte CloakAnchor(ReadOnlySpan<Layer> fullOrder, ReadOnlySpan<byte> slotLayers)
        {
            int anchor = 0;

            foreach (Layer layer in fullOrder)
            {
                if (layer == Layer.Helmet)
                {
                    break;
                }

                if (layer != Layer.Cloak && slotLayers.IndexOf((byte)layer) >= 0)
                {
                    anchor++;
                }
            }

            return (byte)anchor;
        }

        /// <summary>
        /// MobileView.DrawInternal's hue choice for one layer. Returns the hue (0x8000 already folded into
        /// <paramref name="partial"/>) to pass to ShaderHueTranslator.GetHueVector.
        /// </summary>
        public static ushort LayerHue(ushort overrideHue, ushort layerHue, bool isMount, bool isItem, bool itemPartial, ushort hueFromFile, ushort convColor, out bool partial)
        {
            partial = false;
            ushort hue = overrideHue;

            if (hue == 0)
            {
                hue = layerHue;
                partial = !isMount && isItem && itemPartial;

                if ((hue & 0x8000) != 0)
                {
                    partial = true;
                    hue &= 0x7FFF;
                }

                if (hue == 0)
                {
                    hue = hueFromFile;

                    if (hue == 0)
                    {
                        hue = convColor;
                    }

                    partial = false;
                }
            }

            return hue;
        }

        /// <summary>
        /// MobileView.DrawInternal splits an unseated sprite into horizontal strips (depth + 1 + 2i each) so a mobile
        /// walking between tiles sorts against statics. Writes (y, height) of each strip relative to the frame top;
        /// zero-height strips are kept (the batcher draws nothing for them). Returns the strip count.
        /// </summary>
        public static int Strips(int frameHeight, int centerY, int mountOffset, Span<(int Y, int H)> dest)
        {
            int diffY = frameHeight + centerY - mountOffset;
            int value = Math.Max(1, diffY);
            int count = Math.Max(frameHeight / value + 1, 2);

            int y = 0;
            int h = Math.Min(value, frameHeight);
            int remains = frameHeight - h;
            int n = Math.Min(count, dest.Length);

            for (int i = 0; i < n; i++)
            {
                dest[i] = (y, h);
                y += h;
                h = remains;
                remains -= h;
            }

            return n;
        }

        // the most strips Strips can produce for a frame of this height (count = height / 1 + 1 in the worst case)
        public static int MaxStrips(int frameHeight) => Math.Max(frameHeight + 1, 2);

        public struct OverrideHueInput
        {
            public bool HighlightSelected, IsHealthbarTarget, OutOfRange, PlayerDeadGray, Hidden, Dead, Human;
            public bool PoisonHighlight, Poisoned, ParalyzeHighlight, Paralyzed, InvulHighlight, YellowHits, Invulnerable;
            public bool IsPlayer, IsLastAttack, UnderMouseWhileTargeting;
            public ushort NotorietyHue, PoisonHue, ParalyzedHue, InvulnerableHue;
        }

        /// <summary>MobileView.Draw's overriding hue: highlight, healthbar target, range, death screen, hidden, dead, status highlights, attack/target notoriety.</summary>
        public static ushort OverrideHue(in OverrideHueInput i)
        {
            ushort hue;

            if (i.HighlightSelected)
            {
                hue = Constants.HIGHLIGHT_CURRENT_OBJECT_HUE;
            }
            else if (i.IsHealthbarTarget)
            {
                hue = i.NotorietyHue;
            }
            else if (i.OutOfRange)
            {
                hue = Constants.OUT_RANGE_COLOR;
            }
            else if (i.PlayerDeadGray)
            {
                hue = Constants.DEAD_RANGE_COLOR;
            }
            else if (i.Hidden)
            {
                hue = 0x038E;
            }
            else
            {
                hue = 0;

                if (i.Dead)
                {
                    if (!i.Human)
                    {
                        hue = 0x0386;
                    }
                }
                else
                {
                    if (i.PoisonHighlight && i.Poisoned)
                    {
                        hue = i.PoisonHue;
                    }

                    if (i.ParalyzeHighlight && i.Paralyzed && !i.Invulnerable)
                    {
                        hue = i.ParalyzedHue;
                    }

                    if (i.InvulHighlight && !i.Invulnerable && i.YellowHits)
                    {
                        hue = i.InvulnerableHue;
                    }
                }
            }

            if (!i.IsPlayer && (i.IsLastAttack || i.UnderMouseWhileTargeting))
            {
                hue = i.NotorietyHue;
            }

            return hue;
        }
    }

    // T5b: the frame-advance state Advance steps is the ECS component ClassicUO.Ecs.AnimationTimer (its first eight fields)

    internal enum AnimationAdvance : byte
    {
        Continue,

        // a server animation finished its repeats: the caller resets to the default action (SetAnimation(0xFF))
        Finished,

        // a normal animation wrapped to frame 0 (a dying mobile's corpse is removed then)
        Wrapped
    }

    internal static class AnimationTiming
    {
        /// <summary>
        /// One frame step of Mobile.ProcessAnimation for an action with <paramref name="frames"/> frames: updates the
        /// frame index and repeat state and returns the delay in ms until the next step.
        /// </summary>
        public static int Advance(ref AnimationTimer t, int frames, out AnimationAdvance result)
        {
            result = AnimationAdvance.Continue;
            int delay = Constants.CHARACTER_ANIMATION_DELAY;
            int fc = frames;
            int frameIndex = t.Frame + (t.FromServer && !t.Forward ? -1 : 1);
            t.ActionFrames = (byte)Math.Min(frames, byte.MaxValue);

            if (t.FromServer)
            {
                delay += delay * (t.Interval + 1);

                if (t.FrameCount == 0)
                {
                    t.FrameCount = (byte)fc;
                }
                else
                {
                    fc = t.FrameCount;
                }

                bool ended = true;

                if (t.Forward && frameIndex >= fc)
                {
                    frameIndex = 0;
                }
                else if (!t.Forward && frameIndex < 0)
                {
                    frameIndex = fc == 0 ? 0 : (byte)(frames - 1);
                }
                else
                {
                    ended = false;
                }

                if (ended && t.RepeatMode != 0 && --t.RepeatMode == 0)
                {
                    if (t.Repeat)
                    {
                        t.RepeatModeCount = t.RepeatMode;
                        t.Repeat = false;
                    }
                    else
                    {
                        result = AnimationAdvance.Finished;
                    }
                }
            }
            else if (frameIndex >= fc)
            {
                frameIndex = 0;
                result = AnimationAdvance.Wrapped;
            }

            t.Frame = (byte)(frameIndex % frames);

            return delay;
        }
    }
}
