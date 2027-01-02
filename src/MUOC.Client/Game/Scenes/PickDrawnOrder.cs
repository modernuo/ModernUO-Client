using System;
using System.Runtime.CompilerServices;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Ecs;
using MUOC.Game.GameObjects;
using MUOC.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack;

namespace MUOC.Game.Scenes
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
    /// Switch <c>pick_drawn_order</c> (default off); <c>MUOC_PICK_DRAWN_ORDER=1|0</c> overrides it and
    /// <c>MUOC_PICK_ORDER_CHECK=1</c> runs both pick chains through the walk and logs the frames whose final picks differ
    /// (developer builds). The walk's current winner keeps its drawn depth (<see cref="BeginWalk"/> clears it), so each hit
    /// computes only its own.
    /// </summary>
    internal static class PickDrawnOrder
    {
        /// <summary>Tests: the switch (null: the setting).</summary>
        internal static bool? OverrideForTests;

#if MUOC_DEVTOOLS
        private static readonly bool? s_env = Environment.GetEnvironmentVariable("MUOC_PICK_DRAWN_ORDER") switch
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

#if MUOC_DEVTOOLS
                if (s_env.HasValue)
                {
                    return s_env.Value;
                }
#endif
                return Settings.GlobalSettings != null && Settings.GlobalSettings.PickDrawnOrder;
            }
        }

        /// <summary>A hit under the cursor in the walk: it takes the selection when there is none yet or <see cref="Takes"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Pick(GameObject obj)
        {
            if (obj is Item or Mobile && (_thing == null || Takes(obj, _thing)))
            {
                _thing = obj;
            }

            if (SelectedObject.Object is GameObject prev)
            {
                if (Takes(obj, prev))
                {
                    SelectedObject.Object = obj;
                }
            }
            else
            {
                SelectedObject.Object = obj;
            }
#if MUOC_DEVTOOLS
            MUOC.OrderDiagnostics.PickOrderCheck.Hit(obj);
#endif
        }

        // the walk's topmost see-through floor and its topmost item or mobile under the cursor
        private static GameObject _floor, _thing;

        /// <summary>A hit on a floor that the circle of transparency makes faint. It waits for <see cref="ResolveFloor"/>.</summary>
        public static void PickFloor(GameObject obj)
        {
            if (_floor == null || Takes(obj, _floor))
            {
                _floor = obj;
            }
        }

        /// <summary>End of a walk: a faint floor is selected unless something is drawn over it, or an item or mobile under it was
        /// hit, which shows through.</summary>
        public static void ResolveFloor()
        {
            if (_floor != null && !(SelectedObject.Object is GameObject over && Takes(over, _floor)))
            {
                SelectedObject.Object = _thing ?? _floor;
            }

            _floor = null;
            _thing = null;
        }

        /// <summary>Start of a walk (GameScene.FillGameObjectListCore): the winner's kept depth is forgotten.</summary>
        public static void BeginWalk()
        {
            _winner = null;
            _floor = null;
            _thing = null;
#if MUOC_DEVTOOLS
            MUOC.OrderDiagnostics.PickOrderCheck.BeginWalk();
#endif
        }

#if MUOC_DEVTOOLS
        /// <summary>End of a walk (GameScene.FlushWalkCounters): the checker compares the two chains' final picks.</summary>
        public static void EndWalk() => MUOC.OrderDiagnostics.PickOrderCheck.EndWalk(SelectedObject.Object as GameObject, On);
#endif

        /// <summary>Whether <paramref name="obj"/>, hit after <paramref name="prev"/> in the walk, takes the selection.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Takes(GameObject obj, GameObject prev)
        {
            if (On)
            {
                return TakesDrawn(obj, prev);
            }

            return obj.CalculateDepthZ() >= prev.CalculateDepthZ();
        }

        // the walk's current winner and its drawn depth at the cursor (pick_drawn_order): a later hit computes only its own;
        // kept for one walk (BeginWalk) and one cursor position
        private static GameObject _winner;
        private static float _winnerDepth;
        private static Point _winnerMouse;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TakesDrawn(GameObject obj, GameObject prev)
        {
            Point mouse = SelectedObject.TranslatedMousePositionByViewport;
            float prevDrawn = ReferenceEquals(prev, _winner) && mouse == _winnerMouse ? _winnerDepth : DrawnDepth(prev, mouse);
            float objDrawn = DrawnDepth(obj, mouse);
            bool takes = objDrawn >= prevDrawn;
            _winner = takes ? obj : prev;
            _winnerDepth = takes ? objDrawn : prevDrawn;
            _winnerMouse = mouse;

            return takes;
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

                    return ItemDepth(_items, in input, LegacySpriteSink.HasPackAnims(anims), anims, item.RealScreenPosition.X, item.RealScreenPosition.Y, depth, mouse);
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

        /// <summary>An item's drawn depth under <paramref name="mouse"/> from <paramref name="extract"/>'s select (art: its one
        /// depth; a corpse: its strips); none under the point: the base depth.</summary>
        internal static float ItemDepth(ItemSpriteExtract extract, in ItemSpriteInput input, bool hasAnims, AnimationsLoader anims, int x, int y, float depth, Point mouse)
        {
            extract.Select(in input, hasAnims, x, y, depth);

            return AtPoint(extract.Selected, anims, mouse, depth, true);
        }

        private static float MobileDepth(Mobile mobile, float depth, Point mouse)
        {
            if (mobile.IsDestroyed || !MobileEntityLookup.TryGet(mobile, out Record e))
            {
                return depth;
            }

            EcsRow data = Records.Row(e);

            if (!data.Has<AnimationState>() || !data.Has<EquipmentSlots>() || !data.Has<MobileRenderState>())
            {
                return depth;
            }

            AnimationsLoader anims = Client.Game.UO.FileManager.Animations;

            if (!ReferenceEquals(_mobilesOwner, anims))
            {
                _mobilesOwner = anims;
                _mobiles = new MobileSpriteExtract(anims);
            }

            ReadOnlySpan<DynamicSprite> records = _mobiles.SelectForPick(e, in data, mobile.RealScreenPosition.X, mobile.RealScreenPosition.Y, depth, mobile.FrameCache);

            return AtPoint(records, anims, mouse, depth, true);
        }

        /// <summary>
        /// The deepest-drawn (largest) depth of the non-shadow <paramref name="records"/> under <paramref name="mouse"/>: an
        /// animation record whose source pixel there is opaque (<paramref name="pixels"/>; a corpse's body through Corpse.def
        /// as RenderCorpsePicking resolves it), else any animation record whose drawn rows and columns hold the point (seated
        /// records by their sections), else any art record (an art item's records are one depth), else <paramref name="fallback"/>.
        /// </summary>
        internal static float AtPoint(ReadOnlySpan<DynamicSprite> records, AnimationsLoader anims, Point mouse, float fallback, bool pixels)
        {
            float opaque = float.NegativeInfinity, covering = float.NegativeInfinity;
            AnimFrameEntry[] frames = anims?.PackFrames;

            foreach (ref readonly DynamicSprite s in records)
            {
                if ((int)s.Hue.Y == ShaderHueTranslator.SHADER_SHADOW)
                {
                    continue;
                }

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
                    // every section holding the point, each with its own source pixel (RenderPosePicking.TryPick)
                    for (int section = 0; section < 3; section++)
                    {
                        if (!RenderProfileGeometry.TrySeatedPixel(w, frame.Sprite.OrigH, s.X, s.Y, s.Flipped, s.SitMod, section,
                                new RenderPoint(mouse.X, mouse.Y), out RenderPoint sp))
                        {
                            continue;
                        }

                        covering = Math.Max(covering, s.Depth);

                        if (pixels && s.Depth > opaque && Opaque(in s, anims, sp))
                        {
                            opaque = s.Depth;
                        }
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

                if (pixels && s.Depth > opaque && Opaque(in s, anims, p))
                {
                    opaque = s.Depth;
                }
            }

            if (opaque != float.NegativeInfinity)
            {
                return opaque;
            }

            return covering != float.NegativeInfinity ? covering : fallback;
        }

        private static bool Opaque(in DynamicSprite s, AnimationsLoader anims, RenderPoint p)
        {
            if ((s.Flags & DynamicSpriteFlags.Corpse) != 0)
            {
                // PixelCheck's fallback is Body.def; the corpse drew the Corpse.def art (RenderCorpsePicking.TryPick)
                ushort body = anims.ResolveBody(s.Body, true, out _);

                return Client.Game.UO.Animations.PixelCheckResolved(body, s.Group, s.Dir, s.Frame, p.X, p.Y);
            }

            return Client.Game.UO.Animations.PixelCheck(s.Body, s.Group, s.Dir, false, s.Frame, p.X, p.Y);
        }
    }
}
