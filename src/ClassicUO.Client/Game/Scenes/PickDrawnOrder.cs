// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// pick_drawn_order: of two objects under the cursor, the walk's pick keeps the later one when its bare
    /// <see cref="View.CalculateDepthZ"/> is at least the earlier one's, without the per-type offsets the draw adds, so it
    /// could select an object drawn behind the one shown (a mobile's lower strip, base + 3, over a static one diagonal ahead,
    /// base + 1.5, still picked the static). With the switch on both objects are compared by their drawn depth at the cursor:
    /// a mobile's and an item's (corpse strips included) from the records their extract's select makes for the draw, in
    /// both renderers (the same MobileSpriteExtract and ItemSpriteExtract code, with the mobile's frame cache's chair,
    /// submerged and wall-scan inputs, so mobile_wall_order, mobile_strip_order and wet_surface_depth adds are the drawn
    /// ones); a multi piece's from <see cref="EffectMobileFrame.MultiDraw"/> (its transparent - 0.01); land and statics
    /// + 0.5 (LandView, View.DrawStatic, ChunkMesh). Equal depths keep the walk's later object, as Legacy's LessEqual does.
    /// Switch <c>pick_drawn_order</c> (default off); <c>CUO_PICK_DRAWN_ORDER=1|0</c> overrides it and
    /// <c>CUO_PICK_ORDER_CHECK=1</c> computes both picks and logs those that differ (developer builds).
    /// </summary>
    internal static class PickDrawnOrder
    {
        /// <summary>Tests: the switch (null: the setting).</summary>
        internal static bool? OverrideForTests;

#if CUO_DEVTOOLS
        private static readonly bool? s_env = Environment.GetEnvironmentVariable("CUO_PICK_DRAWN_ORDER") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };
#endif

        public static bool On
        {
            get
            {
                if (OverrideForTests.HasValue)
                {
                    return OverrideForTests.Value;
                }

#if CUO_DEVTOOLS
                if (s_env.HasValue)
                {
                    return s_env.Value;
                }
#endif
                return Settings.GlobalSettings != null && Settings.GlobalSettings.PickDrawnOrder;
            }
        }

        /// <summary>Whether <paramref name="obj"/>, hit after <paramref name="prev"/> in the walk, takes the selection.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Takes(GameObject obj, GameObject prev)
        {
#if CUO_DEVTOOLS
            if (On || ClassicUO.OrderDiagnostics.PickOrderCheck.On)
#else
            if (On)
#endif
            {
                return TakesDrawn(obj, prev);
            }

            return obj.CalculateDepthZ() >= prev.CalculateDepthZ();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TakesDrawn(GameObject obj, GameObject prev)
        {
            Point mouse = SelectedObject.TranslatedMousePositionByViewport;
            float objDrawn = DrawnDepth(obj, mouse), prevDrawn = DrawnDepth(prev, mouse);
            bool drawn = objDrawn >= prevDrawn;
#if CUO_DEVTOOLS
            bool old = obj.CalculateDepthZ() >= prev.CalculateDepthZ();
            ClassicUO.OrderDiagnostics.PickOrderCheck.Observe(obj, prev, old, drawn, objDrawn, prevDrawn, On);

            return On ? drawn : old;
#else
            return drawn;
#endif
        }

        private static MobileSpriteExtract _mobiles;
        private static AnimationsLoader _mobilesOwner;
        private static readonly ItemSpriteExtract _items = new ItemSpriteExtract();

        /// <summary>The depth <paramref name="obj"/> is drawn at under <paramref name="mouse"/> (Legacy's scalar; the Gpu key is
        /// round(depth * 100) - 50 of it).</summary>
        internal static float DrawnDepth(GameObject obj, Point mouse)
        {
            float depth = obj.CalculateDepthZ();

            switch (obj)
            {
                case Mobile mobile:
                    return MobileDepth(mobile, depth, mouse);

                case Item item:
                {
                    RenderEmitterInput.Gather(item, out ItemSpriteInput input);
                    AnimationsLoader anims = Client.Game.UO.FileManager.Animations;
                    _items.Select(in input, LegacySpriteSink.HasPackAnims(anims), item.RealScreenPosition.X, item.RealScreenPosition.Y, depth);

                    return AtPoint(_items.Selected, anims.PackFrames, mouse, ArtDepth(depth), true);
                }

                case Multi multi:
                {
                    int x = 0, y = 0;
                    EffectMobileFrame.MultiDraw(multi, ref x, ref y, ref depth);

                    return depth;
                }

                default:
                    return ArtDepth(depth);
            }
        }

        /// <summary>Land, statics and art: the draw's + 0.5 on the base key.</summary>
        internal static float ArtDepth(float depth) => depth + 0.5f;

        private static float MobileDepth(Mobile mobile, float depth, Point mouse)
        {
            if (mobile.IsDestroyed || !MobileEntityLookup.TryGet(mobile, out Friflo.Engine.ECS.Entity e))
            {
                return MobileSpriteExtract.DepthOf(depth, 1, 0f);
            }

            AnimationsLoader anims = Client.Game.UO.FileManager.Animations;

            if (!ReferenceEquals(_mobilesOwner, anims))
            {
                _mobilesOwner = anims;
                _mobiles = new MobileSpriteExtract(anims);
            }

            EcsRow data = EcsRead.Row(e);

            if (!data.Has<AnimationState>() || !data.Has<EquipmentSlots>())
            {
                return MobileSpriteExtract.DepthOf(depth, 1, 0f);
            }

            ReadOnlySpan<DynamicSprite> records = _mobiles.SelectForPick(e, in data, mobile.RealScreenPosition.X, mobile.RealScreenPosition.Y, depth, mobile.FrameCache);

            return AtPoint(records, anims.PackFrames, mouse, MobileSpriteExtract.DepthOf(depth, 1, 0f), true);
        }

        /// <summary>
        /// The deepest-drawn (largest) depth of the non-shadow <paramref name="records"/> under <paramref name="mouse"/>: an
        /// animation record whose source pixel there is opaque (<paramref name="pixels"/>; tests pass false and take the
        /// record's rows and columns alone), else any animation record whose rows and columns hold the point, else any art
        /// record (an art item's records are one depth), else the largest record depth, else <paramref name="fallback"/>.
        /// </summary>
        internal static float AtPoint(ReadOnlySpan<DynamicSprite> records, AnimFrameEntry[] frames, Point mouse, float fallback, bool pixels)
        {
            float opaque = float.NegativeInfinity, covering = float.NegativeInfinity, any = float.NegativeInfinity;

            foreach (ref readonly DynamicSprite s in records)
            {
                if ((int)s.Hue.Y == ShaderHueTranslator.SHADER_SHADOW)
                {
                    continue;
                }

                any = Math.Max(any, s.Depth);

                if (s.Kind != DynamicSpriteKind.Animation)
                {
                    covering = Math.Max(covering, s.Depth);

                    continue;
                }

                if (frames == null || s.Id >= (uint)frames.Length)
                {
                    continue;
                }

                ref readonly AnimFrameEntry frame = ref frames[s.Id];
                int w = frame.Sprite.OrigW;

                if ((s.Flags & DynamicSpriteFlags.Sitted) != 0)
                {
                    // the seated sections move the rows: the frame's box at its anchor holds the point
                    if (mouse.X >= s.X && mouse.X < s.X + w && mouse.Y >= s.Y - s.SrcY && mouse.Y < s.Y - s.SrcY + frame.Sprite.OrigH)
                    {
                        covering = Math.Max(covering, s.Depth);
                    }

                    continue;
                }

                RenderPoint p = RenderPosePicking.SourcePoint(s, w, mouse.X, mouse.Y);
                int width = s.SrcW == 0 ? w : s.SrcW;

                if (p.X < s.SrcX || p.X >= s.SrcX + width || p.Y < s.SrcY || p.Y >= s.SrcY + s.SrcH)
                {
                    continue;
                }

                covering = Math.Max(covering, s.Depth);

                if (pixels && s.Depth > opaque && Client.Game.UO.Animations.PixelCheck(s.Body, s.Group, s.Dir, false, s.Frame, p.X, p.Y))
                {
                    opaque = s.Depth;
                }
            }

            if (opaque != float.NegativeInfinity)
            {
                return opaque;
            }

            if (covering != float.NegativeInfinity)
            {
                return covering;
            }

            return any != float.NegativeInfinity ? any : fallback;
        }
    }
}
