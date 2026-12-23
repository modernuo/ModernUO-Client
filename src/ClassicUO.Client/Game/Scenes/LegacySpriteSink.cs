// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// T7b part 2a: the Legacy world's batcher sink for the dynamic-sprite extract. At the
    /// render list's view.Draw position (painter order unchanged) a mobile or world item is drawn from the ECS: the mobile
    /// through MobileAnimationSystem + <see cref="MobileSpriteExtract.Select"/>, the item through
    /// <see cref="ItemSpriteInput.Gather"/> + <see cref="ItemSpriteExtract.Select"/>, each record through
    /// <see cref="LegacySpriteResolve"/>. What the views did besides drawing comes from the extract's side outputs, as on the
    /// Gpu path (GpuWorldRenderer.DrawMobileEcs/EmitItem): the mobile's FrameInfo and mirror bit, the corpse's mirror bit,
    /// the item art entry's picking offset (written by the select), the aura, and the lights. Picking reads the same pick
    /// state from <see cref="SpritePickTable"/> (2b), which the sink records from the select. Effects have their own sink
    /// (EffectSpriteSink), also when a translucent one is in the transparent list. T9 deleted the switch <c>legacy_ecs_sprites</c>
    /// (its off path drew every mobile and item through its view) and the checker CUO_LEGACY_ECS_PARITY; T9 S8a deleted the view
    /// bodies: a mobile without a mirror record is not drawn (<see cref="NoteMobileWithoutRecord"/>), and only Land, Static and
    /// Multi still draw through their views.
    /// </summary>
    internal static class LegacySpriteSink
    {
        private static bool _hasAnims;
        private static GameScene _scene;
        private static readonly ItemSpriteExtract _items = new ItemSpriteExtract();

        /// <summary>Start of the Legacy world's render-list draw.</summary>
        public static void BeginFrame()
        {
            _scene = Client.Game.GetScene<GameScene>();
            // the pack's animation tables are loaded once at startup: read per frame, not per item
            _hasAnims = HasPackAnims(Client.Game.UO.FileManager.Animations);
            ItemSpriteInput.BeginFrame();
            SpritePickTable.BeginDraw();
        }

        /// <summary>Whether corpses can be drawn from the pack's animations (DrawItem's select input).</summary>
        internal static bool HasPackAnims(AnimationsLoader anims) => anims.PackFrames != null;

        /// <summary>End of the Legacy world's render-list draw (the render lists are also drawn by UI controls).</summary>
        public static void EndFrame()
        {
            _scene = null;
            SpritePickTable.Commit();
        }

        /// <summary>The render list's draw of one object: the sinks for mobiles, items and effects, the view for the rest.</summary>
        internal static bool DrawLand(UltimaBatcher2D batcher, GameObject obj, float depth)
        {
#if CUO_DEVTOOLS
            LandClipCheck.Object(batcher.LandClipOn, obj is not GameEffect);
#endif
            if (obj is GameEffect effect) return EffectSpriteSink.DrawLegacyLand(batcher, effect, depth);
            batcher.BeginLandAnchor(LandSurfaceClip.Anchor(obj));
            try { return Draw<Uo.Render.LandSubmission>(batcher, obj, depth); }
            finally { batcher.EndLandAnchor(); }
        }

        public static bool Draw(UltimaBatcher2D batcher, GameObject obj, float depth)
            => Draw<Uo.Render.OrdinarySubmission>(batcher, obj, depth);

        internal static bool Draw<TSubmission>(UltimaBatcher2D batcher, GameObject obj, float depth) where TSubmission : struct
        {
#if CUO_DEVTOOLS
            if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.EnterLegacy(batcher, obj);
#endif
            // items first: most of the list, and Item is sealed (one type compare)
            if (obj is Item)
            {
                bool itemDrawn = DrawItem(batcher, Unsafe.As<Item>(obj), depth);
#if CUO_DEVTOOLS
                if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.ExitLegacy(batcher);
#endif
                return itemDrawn;
            }

            if (obj is Mobile)
            {
                bool mobileDrawn = DrawMobileOrSkip<TSubmission>(batcher, Unsafe.As<Mobile>(obj), depth);
#if CUO_DEVTOOLS
                if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.ExitLegacy(batcher);
#endif
                return mobileDrawn;
            }

            // a translucent effect fades into the transparent list (GameScene's ProcessAlpha)
            if (obj is GameEffect)
            {
                bool effectDrawn = EffectSpriteSink.DrawLegacy<TSubmission>(batcher, Unsafe.As<GameEffect>(obj), depth);
#if CUO_DEVTOOLS
                if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.ExitLegacy(batcher);
#endif
                return effectDrawn;
            }

            if (!batcher.GeoDepthOn)
            {
                bool viewDrawn = obj.Draw(batcher, obj.RealScreenPosition.X, obj.RealScreenPosition.Y, depth);
#if CUO_DEVTOOLS
                if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.ExitLegacy(batcher);
#endif
                return viewDrawn;
            }

            // clip-4: statics and multis out of the chunk mesh (trees, foliage, animated art) with their shapes
            LegacyGeoDepth.BeginView(batcher, obj);
            bool drawn = obj.Draw(batcher, obj.RealScreenPosition.X, obj.RealScreenPosition.Y, depth);
            batcher.EndGeo();

#if CUO_DEVTOOLS
            if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.ExitLegacy(batcher);
#endif
            return drawn;
        }

        // how many render-list entries ahead DrawWorldRenderList prefetches an object's own memory, then an item's record
        // slot (the node stage), then the row stage, which fetches nothing now (the row is in the slot)
        private const int OBJECT_AHEAD = 16, NODE_AHEAD = 8, ROW_AHEAD = 4;

#if CUO_DEVTOOLS
        // CUO_LEGACY_PREFETCH=obj,node,row overrides the three distances for timing arms (0 = stage off)
        private static readonly (int Obj, int Node, int Row) _ahead = ParsePrefetch(Environment.GetEnvironmentVariable("CUO_LEGACY_PREFETCH"));
#else
        private static readonly (int Obj, int Node, int Row) _ahead = (OBJECT_AHEAD, NODE_AHEAD, ROW_AHEAD);
#endif

        /// <summary>The prefetch distances (object, node, row) of <c>CUO_LEGACY_PREFETCH=obj,node,row</c>; the defaults when
        /// it is unset or malformed. 0 turns a stage off.</summary>
        internal static (int Obj, int Node, int Row) ParsePrefetch(string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                string[] parts = value.Split(',');

                if (parts.Length == 3 && int.TryParse(parts[0], out int obj) && int.TryParse(parts[1], out int node) &&
                    int.TryParse(parts[2], out int row) && obj >= 0 && node >= 0 && row >= 0 && obj <= 64 && node <= 64 && row <= 64)
                {
                    return (obj, node, row);
                }
            }

            return (OBJECT_AHEAD, NODE_AHEAD, ROW_AHEAD);
        }

        internal static (int Obj, int Node, int Row) PrefetchDistances => _ahead;

        // the byte offset of Entity.EcsEntity from an object's first field (the line the node stage reads); -1 until measured
        private static nint _handleOffset = -1;

        /// <summary>
        /// legacy-sprites-fix: called by the render-list loop before it draws entry <paramref name="i"/>.
        /// Three prefetch stages, each reading only what the stage before fetched: the object <see cref="OBJECT_AHEAD"/>
        /// entries ahead (its header and its mirror handle, from the list's reference alone), the record slot of the item
        /// <see cref="NODE_AHEAD"/> ahead, and the record values
        /// <see cref="ItemSpriteInput.ReadRecord(Item, Assets.StaticTiles[], ref ItemSpriteInput, out ushort)"/> reads of the
        /// item <see cref="ROW_AHEAD"/> ahead. Those values are in the slot, so the last stage has nothing left to
        /// fetch. The item draw otherwise waits on these reads (the large scene's ~25k items per frame).
        /// Prefetches only: a stale handle costs a wasted fetch, never a wrong read. (A tiledata stage was tried and cost more than it saved; measured.)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Prefetch(ReadOnlySpan<GameObject> list, int i) => Prefetch(list, i, _ahead);

        /// <summary><see cref="Prefetch(ReadOnlySpan{GameObject}, int)"/> with explicit distances (tests).</summary>
        internal static void Prefetch(ReadOnlySpan<GameObject> list, int i, (int Obj, int Node, int Row) ahead)
        {
            (int obj, int node, int row) = ahead;
            int j = i + obj;

            if (obj != 0 && (uint)j < (uint)list.Length)
            {
                PrefetchObject(list[j]);
            }

            j = i + node;

            if (node != 0 && (uint)j < (uint)list.Length && list[j] is Item far && far.EcsEntityHeld)
            {
                Records.PrefetchNode(far.EcsEntity);
            }

            j = i + row;

            if (row != 0 && (uint)j < (uint)list.Length && list[j] is Item near && near.EcsEntityHeld)
            {
                // the row Gather reads; it is part of the slot, so this fetches nothing more
                Records.PrefetchRow<ClassicUO.Ecs.ItemDrawRow>(near.EcsEntity);
            }
        }

        // the object's header line (its type, which the node stage tests) and the line of its mirror handle, without reading
        // the object
        private static unsafe void PrefetchObject(GameObject obj)
        {
            if (!System.Runtime.Intrinsics.X86.Sse.IsSupported || obj == null)
            {
                return;
            }

            nint offset = _handleOffset;

            if (offset < 0 && obj is Entity entity)
            {
                offset = _handleOffset = HandleOffset(entity);
            }

            byte* p = (byte*)Unsafe.As<GameObject, nint>(ref obj);
            System.Runtime.Intrinsics.X86.Sse.Prefetch0(p);

            if (offset >= 0)
            {
                System.Runtime.Intrinsics.X86.Sse.Prefetch0(p + sizeof(nint) + offset);
            }
        }

        internal static nint HandleOffset(Entity entity) =>
            Unsafe.ByteOffset(ref Unsafe.As<RawObject>(entity).Data, ref Unsafe.As<Record, byte>(ref entity.EcsEntity));

        private sealed class RawObject
        {
            public byte Data;
        }

        private static bool DrawMobileOrSkip<TSubmission>(UltimaBatcher2D batcher, Mobile mobile, float depth) where TSubmission : struct
        {
            if (!TryMobileEntity(mobile, out Record e))
            {
                if (!mobile.IsDestroyed && mobile.AllowedToDraw)
                {
                    NoteMobileWithoutRecord(mobile);
                }

                return false;
            }

            return DrawMobile<TSubmission>(batcher, mobile, e, depth);
        }

#if CUO_DEVTOOLS
        // how many listed mobiles had no mirror record with an AnimationState (not drawn)
        internal static long MobilesWithoutRecord;
#endif

        // the serials [mobile-no-record] already logged (dev only; created at the first miss, bounded: after
        // NO_RECORD_LOG_MAX serials nothing more is logged, so mobiles drawn every frame never log or allocate per frame)
        private const int NO_RECORD_LOG_MAX = 64;
        private static System.Collections.Generic.HashSet<uint> _noRecordLogged;

        /// <summary>Whether <paramref name="serial"/> is a record-less mobile not logged yet (and room is left): true once per serial.</summary>
        internal static bool FirstNoRecord(uint serial)
        {
            _noRecordLogged ??= new System.Collections.Generic.HashSet<uint>();

            return _noRecordLogged.Count < NO_RECORD_LOG_MAX && _noRecordLogged.Add(serial);
        }

        /// <summary>Tests: forgets the logged serials.</summary>
        internal static void ResetNoRecordLog() => _noRecordLogged?.Clear();

        /// <summary>
        /// T9 S8a (case M1 of the view-fallback inventory): a live, drawable mobile in a render list with no mirror record that
        /// has an AnimationState is not drawn (MobileView.Draw, which drew it, is deleted). Reachable only for an instance the
        /// World no longer holds under its serial: the detached player (a 0x25 under the player's serial, a misconfigured
        /// server; RemoveMobile also takes it off its tile, so it is normally not listed), or a serial reused by an item
        /// between a death re-key and the sweep. Shared by both worlds; dev builds count it and log each new serial.
        /// </summary>
        internal static void NoteMobileWithoutRecord(Mobile mobile)
        {
#if CUO_DEVTOOLS
            MobilesWithoutRecord++;

            if (FirstNoRecord(mobile.Serial))
            {
                ClassicUO.Utility.Logging.Log.Warn($"[mobile-no-record] mobile 0x{mobile.Serial:X8} has no mirror record: not drawn ({MobilesWithoutRecord} so far)");
            }
#endif
        }

        /// <summary>GameScene's house placement preview (a record-less multi item, not in a render list): the item extract, with
        /// its light, as ItemView.Draw drew it (T9 S8a). Not recorded for picking (the preview was never picked).</summary>
        internal static bool DrawPreviewLand(UltimaBatcher2D batcher, Item item, float depth)
        {
            bool owned = batcher.BeginLandBatch();
            bool completed = false;
            try
            {
                batcher.BeginLandAnchor(LandSurfaceClip.Anchor(item));
                try { bool drawn = DrawPreview(batcher, item, depth); completed = true; return drawn; }
                finally { batcher.EndLandAnchor(); }
            }
            finally { batcher.EndLandBatch(owned, completed); }
        }

#if CUO_DEVTOOLS
        internal static bool DrawPreviewChecked(UltimaBatcher2D batcher, Item item, float depth)
        {
            LandClipCheck.BeginObject(item);
            try { return DrawPreview(batcher, item, depth); }
            finally { LandClipCheck.EndObject(); }
        }
#endif

        public static bool DrawPreview(UltimaBatcher2D batcher, Item item, float depth)
        {
            RenderEmitterInput.Gather(item, out ItemSpriteInput input);
            bool drawn = _items.SelectDraw(batcher, ClientLegacySpriteSource.Instance, in input, _hasAnims, item.RealScreenPosition.X,
                item.RealScreenPosition.Y, depth);

            if (_items.Light)
            {
                Client.Game.GetScene<GameScene>()?.AddLight(item, item, _items.LightX, _items.LightY);
            }

            return drawn;
        }

        // E5 (shared with GpuWorldRenderer.DrawMobileEcs): false = not mirrored with an AnimationState, or not drawn
        private static bool TryMobileEntity(Mobile mobile, out Record e)
        {
            if (mobile.IsDestroyed || !mobile.AllowedToDraw)
            {
                e = default;

                return false;
            }

            return MobileEntityLookup.TryGet(mobile, out e);
        }

        private static bool DrawMobile<TSubmission>(UltimaBatcher2D batcher, Mobile mobile, Record e, float depth) where TSubmission : struct
        {
            World world = mobile.World;
            WorldEcs ecs = world.Ecs;
            int posX = mobile.RealScreenPosition.X, posY = mobile.RealScreenPosition.Y;

            // The effect prepass already selected this mobile's current animation, including
            // uncached random actions. Reuse that state when prepared in this active draw.
            EcsRow data = EffectMobileFrame.ReadAnimation(mobile, e);
            ref AnimationState state = ref data.Get<AnimationState>();
            ref MobileRenderState render = ref data.Get<MobileRenderState>();

            mobile.DrawAura<TSubmission>(batcher, posX, posY, depth);
            MobileSpriteExtract extract = ecs.MobileExtract;

            if (batcher.GeoDepthOn && (state.Flags & AnimStateFlags.CharSitting) == 0)
            {
                // clip-4: every layer around the composite's anchor (MobileSpriteExtract.GeoAnchor); seated mobiles keep the
                // key, as the Gpu's seated sections do
                MobileSpriteExtract.GeoAnchor(in state, in render, posX, posY, out int ax, out int ay);
                LegacyGeoDepth.BeginMobile(batcher, ax, ay, mobile.Z);
            }

            // the select and resolve, or their calls replayed from the mobile's MobileFrameCache (as the Gpu path's Emit)
            extract.DrawLegacy(batcher, ClientLegacySpriteSource.Instance, e, data, in state, in render, posX, posY, depth, mobile.FrameCache);
            batcher.EndGeo();
            bool mirror = (state.Flags & AnimStateFlags.Mirror) != 0;
            // picking reads these (the views' FrameInfo and mirror bit below stay: other readers, the mirror history)
            SpritePickTable.RecordMobile(mobile, extract.FrameInfo, mirror);
            // the view's side effects: picking, text and health bars read FrameInfo and the mirror bit
            mobile.FrameInfo = extract.FrameInfo;
            mobile.ViewFlipped = mirror;
            AddMobileLights(mobile, extract);

            return true;
        }

        private static void AddMobileLights(Mobile mobile, MobileSpriteExtract extract)
        {
            if (_scene == null)
            {
                return;
            }

            foreach (ref readonly MobileSpriteExtract.LightRequest light in extract.Lights)
            {
                Item item = mobile.World.FindItem(light.Item);

                if (item != null)
                {
                    _scene.AddLight(mobile, item, light.X, light.Y, light.Authored);
                }
            }
        }

        private static bool DrawItem(UltimaBatcher2D batcher, Item item, float depth)
        {
            RenderEmitterInput.Gather(item, out ItemSpriteInput input);

            if (batcher.GeoDepthOn)
            {
                // clip-4: the item's tiledata shape on its tile, a corpse's composite
                LegacyGeoDepth.BeginItem(batcher, in input, item.RealScreenPosition.X, item.RealScreenPosition.Y);
            }

            // the records are drawn as the select makes them (the batcher calls of a select + DrawAll); the side effects below
            // do not touch the batcher
            bool drawn = _items.SelectDraw(batcher, ClientLegacySpriteSource.Instance, in input, _hasAnims, item.RealScreenPosition.X,
                item.RealScreenPosition.Y, depth);
            batcher.EndGeo();

            SpritePickTable.RecordItem(item, _items);

            if (_items.SetsFlipped)
            {
                item.ViewFlipped = _items.Flipped;
            }

            if (_items.Light)
            {
                _scene?.AddLight(item, item, _items.LightX, _items.LightY);
            }

            return drawn;
        }
    }
}
