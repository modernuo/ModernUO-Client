// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using Uo.Render;
using MUOC.Game;
using MUOC.Game.GameObjects;
using MUOC.Game.Map;
using MUOC.Graphics;
using MUOC.Renderer;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MUOC.Game.Scenes
{
    internal enum GumpCommandKind : byte
    {
        Callback,
        /// <summary><see cref="RenderedText.Draw(UltimaBatcher2D, int, int, float, float, ushort, float)"/>, skipped when the text no longer has content.</summary>
        Text,
        /// <summary><c>batcher.Draw(texture, destination, source, hue, depth)</c></summary>
        Sprite,
        /// <summary><c>batcher.Draw(texture, destination, hue, depth)</c> (the whole texture)</summary>
        SpriteStretched,
        /// <summary><c>batcher.Draw(texture, new Vector2(x, y), source, hue, depth)</c></summary>
        SpriteAt,
        /// <summary><c>batcher.DrawTiled(texture, destination, source, hue, depth)</c></summary>
        Tiled,
        /// <summary><c>batcher.DrawRectangle(texture, x, y, w, h, hue, depth)</c> (an outline)</summary>
        Outline,
        /// <summary><see cref="IGumpDeferredDraw.DrawDeferred"/> on the queued control.</summary>
        Deferred
    }

    /// <summary>A control that queues itself and draws later, during the gump layer flush, instead of queueing a closure.</summary>
    internal interface IGumpDeferredDraw
    {
        bool DrawDeferred(UltimaBatcher2D batcher, int x, int y, float layerDepth, int arg);
    }

    /// <summary>
    /// A queued draw into one of the gump layers. A plain value: queueing one allocates nothing, unlike a
    /// closure per control per frame. Use the typed kinds (text, sprites, tiles, outlines, a deferred control);
    /// <see cref="Callback"/> remains for one-off compound draws.
    ///
    /// Text entries keep a reference to the <see cref="RenderedText"/> and are skipped when it was
    /// destroyed/recycled (pooled via <see cref="RenderedText"/>'s internal pool) between queue and flush.
    /// </summary>
    internal readonly struct GumpCommand
    {
        public readonly GumpCommandKind Kind;
        public readonly RenderedText Text;
        public readonly GfxTexture Texture;
        public readonly IGumpDeferredDraw Target;
        public readonly Func<UltimaBatcher2D, bool> Callback;
        public readonly int X;
        public readonly int Y;
        public readonly int Width;
        public readonly int Height;
        public readonly Rectangle Source;
        public readonly Vector3 HueVector;
        public readonly float LayerDepth;
        public readonly float Alpha;
        public readonly ushort Hue;
        public readonly int Arg;

        private GumpCommand
        (
            GumpCommandKind kind,
            RenderedText text,
            GfxTexture texture,
            IGumpDeferredDraw target,
            Func<UltimaBatcher2D, bool> callback,
            int x,
            int y,
            int width,
            int height,
            Rectangle source,
            Vector3 hueVector,
            float layerDepth,
            float alpha,
            ushort hue,
            int arg
        )
        {
            Kind = kind;
            Text = text;
            Texture = texture;
            Target = target;
            Callback = callback;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Source = source;
            HueVector = hueVector;
            LayerDepth = layerDepth;
            Alpha = alpha;
            Hue = hue;
            Arg = arg;
        }

        public GumpCommand(RenderedText text, int x, int y, float layerDepth, float alpha, ushort hue)
            : this(GumpCommandKind.Text, text, null, null, null, x, y, 0, 0, default, default, layerDepth, alpha, hue, 0) { }

        public GumpCommand(Func<UltimaBatcher2D, bool> callback)
            : this(GumpCommandKind.Callback, null, null, null, callback, 0, 0, 0, 0, default, default, 0f, 0f, 0, 0) { }

        public Rectangle Destination => new Rectangle(X, Y, Width, Height);

        public static GumpCommand Sprite(GfxTexture texture, Rectangle destination, Rectangle source, Vector3 hue, float layerDepth)
            => new(GumpCommandKind.Sprite, null, texture, null, null, destination.X, destination.Y, destination.Width, destination.Height, source, hue, layerDepth, 0f, 0, 0);

        public static GumpCommand SpriteStretched(GfxTexture texture, Rectangle destination, Vector3 hue, float layerDepth)
            => new(GumpCommandKind.SpriteStretched, null, texture, null, null, destination.X, destination.Y, destination.Width, destination.Height, default, hue, layerDepth, 0f, 0, 0);

        public static GumpCommand SpriteAt(GfxTexture texture, int x, int y, Rectangle source, Vector3 hue, float layerDepth)
            => new(GumpCommandKind.SpriteAt, null, texture, null, null, x, y, 0, 0, source, hue, layerDepth, 0f, 0, 0);

        public static GumpCommand Tiled(GfxTexture texture, Rectangle destination, Rectangle source, Vector3 hue, float layerDepth)
            => new(GumpCommandKind.Tiled, null, texture, null, null, destination.X, destination.Y, destination.Width, destination.Height, source, hue, layerDepth, 0f, 0, 0);

        public static GumpCommand Outline(GfxTexture texture, int x, int y, int width, int height, Vector3 hue, float layerDepth)
            => new(GumpCommandKind.Outline, null, texture, null, null, x, y, width, height, default, hue, layerDepth, 0f, 0, 0);

        public static GumpCommand Deferred(IGumpDeferredDraw target, int x, int y, float layerDepth, int arg = 0)
            => new(GumpCommandKind.Deferred, null, null, target, null, x, y, 0, 0, default, default, layerDepth, 0f, 0, arg);

        public bool Execute(UltimaBatcher2D batcher)
        {
            switch (Kind)
            {
                case GumpCommandKind.Text:
                    // HasContent rejects destroyed/empty text, possible when the instance went back to the pool between queue and flush
                    return Text != null && Text.HasContent && Text.Draw(batcher, X, Y, LayerDepth, Alpha, Hue);

                case GumpCommandKind.Sprite:
                    batcher.Draw(Texture, Destination, Source, HueVector, LayerDepth);

                    return true;

                case GumpCommandKind.SpriteStretched:
                    batcher.Draw(Texture, Destination, HueVector, LayerDepth);

                    return true;

                case GumpCommandKind.SpriteAt:
                    batcher.Draw(Texture, new Vector2(X, Y), Source, HueVector, LayerDepth);

                    return true;

                case GumpCommandKind.Tiled:
                    batcher.DrawTiled(Texture, Destination, Source, HueVector, LayerDepth);

                    return true;

                case GumpCommandKind.Outline:
                    return batcher.DrawRectangle(Texture, X, Y, Width, Height, HueVector, LayerDepth);

                case GumpCommandKind.Deferred:
                    return Target.DrawDeferred(batcher, X, Y, LayerDepth, Arg);

                default:
                    return Callback != null && Callback.Invoke(batcher);
            }
        }
    }

    /// <summary>
    /// Represents an ordered queue of GameObjects to be rendered.
    /// The order is determined by the draw order, not by the insertion order.
    /// Implementation for sorting and processing is passed as delegates.
    /// </summary>
    internal partial class RenderLists
    {
        private readonly List<GameObject> _tiles = [];
        private readonly List<GameObject> _stretchedTiles = [];
        private readonly List<GameObject> _statics = [];
        private readonly List<GameObject> _animations = [];
        private readonly List<GameObject> _effects = [];
        private readonly List<GameObject> _transparentObjects = [];
        private HashSet<GameObject> _meshShadowOnly;
        private readonly List<GumpCommand> _gumpSprites = [];
        private readonly List<GumpCommand> _gumpTexts = [];

#if MUOC_DEVTOOLS
        internal void RouteDeviceEffects() => DeviceFixture.RouteEffects(_effects, _transparentObjects);
#endif

        public void Clear()
        {
            ClearTieReference();
            _tiles.Clear();
            _stretchedTiles.Clear();
            _statics.Clear();
            _animations.Clear();
            _effects.Clear();
            _transparentObjects.Clear();
            _meshShadowOnly?.Clear();
            _gumpSprites.Clear();
            _gumpTexts.Clear();
        }

        internal void AddMeshShadow(Static caster)
        {
            _meshShadowOnly ??= new HashSet<GameObject>(ReferenceEqualityComparer.Instance);
            if (_meshShadowOnly.Add(caster)) _transparentObjects.Add(caster);
        }

        internal bool IsMeshShadowOnly(GameObject obj) => _meshShadowOnly?.Contains(obj) == true;

        public void Add(GameObject toRender, bool isTransparent = false)
        {
            if (isTransparent)
            {
                _transparentObjects.Add(toRender);
                return;
            }

            switch (toRender)
            {
                case Land land:
                    if (land.IsStretched)
                    {
                        _stretchedTiles.Add(toRender);
                    }
                    else
                    {
                        _tiles.Add(toRender);
                    }
                    break;

                case Static:
                case Multi:
                    _statics.Add(toRender);
                    break;

                case Mobile:
                    _animations.Add(toRender);
                    break;

                case Item item:
                    if (item.IsCorpse)
                    {
                        _animations.Add(toRender);
                    }
                    else
                    {
                        _statics.Add(toRender);
                    }
                    break;

                case GameEffect:
                    _effects.Add(toRender);
                    break;

                default:
                    break;
            }
        }

        /// <summary>
        /// This is an intermediate, crappy solution. Rewriting gump rendering would be way too much at this point.
        /// Adding gump elements that use atlas textures for efficient rendering.
        /// </summary>
        /// <param name="toRender"></param>
        public void AddGumpWithAtlas(Func<UltimaBatcher2D, bool> toRender)
        {
            _gumpSprites.Add(new GumpCommand(toRender));
        }

        /// <summary>Queue a typed draw (see <see cref="GumpCommand"/>'s factories) into the atlas gump layer; allocation-free.</summary>
        public void AddGumpWithAtlas(in GumpCommand command)
        {
            _gumpSprites.Add(command);
        }

        /// <summary>Queue a typed draw (see <see cref="GumpCommand"/>'s factories) into the non-atlas gump layer; allocation-free.</summary>
        public void AddGumpNoAtlas(in GumpCommand command)
        {
            _gumpTexts.Add(command);
        }

        /// <summary>
        /// Queue a <see cref="RenderedText"/> draw into the non-atlas gump layer.
        /// This is the preferred path: allocation-free (struct value), insertion-order
        /// preserved alongside <see cref="AddGumpNoAtlas(Func{UltimaBatcher2D, bool})"/>
        /// fallback entries, and flushed with a validity guard against destroyed/recycled
        /// text references.
        /// </summary>
        public void AddGumpNoAtlas(RenderedText text, int x, int y, float layerDepth, float alpha = 1f, ushort hue = 0)
        {
            if (text == null)
            {
                return;
            }

            _gumpTexts.Add(new GumpCommand(text, x, y, layerDepth, alpha, hue));
        }

        /// <summary>
        /// Fallback: queue an arbitrary draw closure into the non-atlas gump layer.
        /// Use this for compound operations (clipping, nested render lists, solid-color
        /// rectangles) that don't fit the <see cref="RenderedText"/> fast path. New code
        /// should prefer the typed overload when drawing text.
        /// </summary>
        public void AddGumpNoAtlas(Func<UltimaBatcher2D, bool> toRender)
        {
            if (toRender == null)
            {
                return;
            }

            _gumpTexts.Add(new GumpCommand(toRender));
        }

        internal void DrawGumpLayer(UltimaBatcher2D batcher, bool text)
            => DrawGumpCommands(batcher, text ? _gumpTexts : _gumpSprites);

        // Test accessors. Kept internal; allow unit tests to inspect what was queued
        // without requiring a live graphics device to invoke the flush path.
        internal int GumpTextsCount => _gumpTexts.Count;
        internal GumpCommand PeekGumpText(int index) => _gumpTexts[index];
        internal int GumpSpritesCount => _gumpSprites.Count;
        internal GumpCommand PeekGumpSprite(int index) => _gumpSprites[index];

        public int DrawRenderLists(UltimaBatcher2D batcher, sbyte maxGroundZ)
        {
            // legacy_instanced_sprites: this overload is the UI pass and the UI controls' child lists; it stays on quads. Only the
            // chunk overload (the world pass) requests instances.
            int result = DrawRenderList(batcher, _tiles, maxGroundZ) +
                   DrawRenderList(batcher, _stretchedTiles, maxGroundZ) +
                   DrawRenderList(batcher, _statics, maxGroundZ) +
                   DrawRenderList(batcher, _animations, maxGroundZ) +
                   DrawRenderList(batcher, _effects, maxGroundZ);

            if (_transparentObjects.Count > 0 || _gumpSprites.Count > 0 || _gumpTexts.Count > 0)
            {
                result += DrawRenderList(batcher, _transparentObjects, maxGroundZ);
                result += DrawRenderListWithAtlas(batcher, _gumpSprites);
                result += DrawRenderListNoAtlas(batcher, _gumpTexts);
            }

            return result;
        }


        // Value-type specialization removes the unused path from each loop, without a mode load per object.
        internal int DrawRenderLists<TSubmission>(UltimaBatcher2D batcher, sbyte maxGroundZ, List<Chunk> visibleChunks, int offsetX, int offsetY, GameScene cached)
            where TSubmission : struct
        {
#if MUOC_DEVTOOLS
            DeviceFixture.BeginLegacy();
            DeviceFixture.BeginLegacyTrace(Time.Ticks, offsetX, offsetY);
            if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.ReferenceLists(_statics, _animations, _effects, _transparentObjects, this);
#endif
            int result = 0;
#if MUOC_DEVTOOLS
            if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.BeginLegacy();
#endif

            int meshSprites = 0;

            // Build visible indices for all chunks (skip rebuild if visibility unchanged)
            foreach (var chunk in visibleChunks)
            {
                var mesh = chunk.Mesh;
                if (mesh.Land.Count > 0)
                    mesh.Land.BuildVisibleIndices();
                if (mesh.Statics.Count > 0)
                    mesh.Statics.BuildVisibleIndices();

                meshSprites += mesh.Land.VisibleSpriteCount + mesh.Statics.VisibleSpriteCount;
            }

            batcher.MeshIndices.Reserve(meshSprites * 6);

            // Draw chunk mesh land tiles from GPU buffers with per-frame visibility
            batcher.SetWorldOffset(offsetX, offsetY);
#if MUOC_DEVTOOLS
            if (DeviceFixture.InstrumentLegacyTraversal) result += DrawMeshLayersDiagnostic<TSubmission>(batcher, visibleChunks, true);
            else
#endif
            foreach (var chunk in visibleChunks)
                result += DrawMeshLayer<TSubmission>(batcher, chunk.Mesh.Land);
            batcher.ResetWorldOffset();

            // legacy_instanced_sprites: the lists from here are the world (the mesh layers draw from GPU buffers); the finally clears it.
            // legacy_flush_lazy / legacy_small_flush act only on instance flushes, so they stay set for the rest of the frame.
            LegacyFlush.Apply(batcher);
            batcher.InstancedSprites = LegacyInstancedSprites.RequestFor(true);

            try
            {
                // Draw excluded land tiles (animated water, etc.)
                bool landBatch = typeof(TSubmission) == typeof(LandSubmission) && batcher.BeginLandBatch();
                bool landComplete = false;
                try
                {
                    result += DrawRenderList<TSubmission>(batcher, _tiles, maxGroundZ);
                    result += DrawRenderList<TSubmission>(batcher, _stretchedTiles, maxGroundZ);
                    landComplete = true;
                }
                finally { if (typeof(TSubmission) == typeof(LandSubmission)) batcher.EndLandBatch(landBatch, landComplete); }

                if (typeof(TSubmission) == typeof(LandSubmission)) cached.RecordLandSurface(batcher, this);

                // Draw chunk mesh statics from GPU buffers with per-frame visibility
                batcher.SetWorldOffset(offsetX, offsetY);
#if MUOC_DEVTOOLS
                if (DeviceFixture.InstrumentLegacyTraversal) result += DrawMeshLayersDiagnostic<TSubmission>(batcher, visibleChunks, false);
                else
#endif
                foreach (var chunk in visibleChunks)
                    result += DrawMeshLayer<TSubmission>(batcher, chunk.Mesh.Statics);
                batcher.ResetWorldOffset();

                bool objectBatch = false;
                bool objectsComplete = false;

                // Draw excluded statics + animations + effects. T7b: mobiles and items through the sink, at the same list position
                // (LegacySpriteSink); T7b part 3: effects through EffectSpriteSink
                LegacySpriteSink.BeginFrame();
                LegacyGeoDepth.BeginFrame(offsetX, offsetY);
#if MUOC_DEVTOOLS
                GoldenCapture.BeginLegacy(batcher);
#endif

                try
                {
                    if (typeof(TSubmission) == typeof(LandSubmission)) objectBatch = batcher.BeginLandBatch();
                    result += DrawWorldRenderListPass<TSubmission>(batcher, _statics, maxGroundZ, null, cached, true) +
                           DrawWorldRenderListPass<TSubmission>(batcher, _animations, maxGroundZ, null, cached) +
                           DrawWorldEffectsAndTransparency<TSubmission>(batcher, _effects, _transparentObjects, maxGroundZ, cached);

                    if (_transparentObjects.Count > 0 || _gumpSprites.Count > 0 || _gumpTexts.Count > 0)
                    {
#if MUOC_DEVTOOLS
                        if (GoldenCapture.Recording)
                        {
                            GoldenCapture.MarkLegacy(null);
                        }
#endif
                        bool gumpBatch = typeof(TSubmission) == typeof(CheckedSubmission) && batcher.BeginLandBatch();
                        bool gumpsComplete = false;
                        try
                        {
                            result += DrawRenderListWithAtlas(batcher, _gumpSprites);
                            result += DrawRenderListNoAtlas(batcher, _gumpTexts);
                            gumpsComplete = true;
                        }
                        finally
                        {
                            if (typeof(TSubmission) == typeof(CheckedSubmission)) batcher.EndLandBatch(gumpBatch, gumpsComplete);
                        }
                    }
                    objectsComplete = true;
                }
                finally
                {
                    try
                    {
                        if (typeof(TSubmission) == typeof(LandSubmission)) batcher.EndLandBatch(objectBatch, objectsComplete);
                    }
                    finally
                    {
                        // An exception in replay must still restore the UI's submission state.
                        batcher.InstancedSprites = LegacyInstancedSprites.RequestFor(false);
#if MUOC_DEVTOOLS
                        if (typeof(TSubmission) != typeof(OrdinarySubmission)) UltimaBatcher2D.LandQueueCheck.AbortObject();
                        GoldenCapture.EndLegacy(batcher);
#endif
                        LegacySpriteSink.EndFrame();
                        EffectMobileFrame.End();
                    }
                }
            }
            finally
            {
#if MUOC_DEVTOOLS
                if (typeof(TSubmission) != typeof(OrdinarySubmission)) UltimaBatcher2D.LandQueueCheck.AbortObject();
#endif
                batcher.InstancedSprites = LegacyInstancedSprites.RequestFor(false);
#if MUOC_DEVTOOLS
                DeviceFixture.EndLegacy();
                DeviceFixture.EndLegacyTrace();
#endif
            }

            return result;
        }

        internal void DrawLandSurface(UltimaBatcher2D batcher, sbyte maxZ, List<Chunk> chunks, int offsetX, int offsetY)
        {
            batcher.SetWorldOffset(offsetX, offsetY);
            foreach (var chunk in chunks) DrawMeshLayer<LandSubmission>(batcher, chunk.Mesh.Land);
            batcher.ResetWorldOffset();
            bool owned = batcher.BeginLandBatch();
            bool completed = false;
            try
            {
                DrawRenderList<LandSubmission>(batcher, _tiles, maxZ);
                DrawRenderList<LandSubmission>(batcher, _stretchedTiles, maxZ);
                completed = true;
            }
            finally { batcher.EndLandBatch(owned, completed); }
#if MUOC_DEVTOOLS
            LandClipCheck.SurfaceSubmitted();
#endif
        }



        /// <summary>Statics queued so far: where the Gpu prepare's cached ground items (GameSceneGpuItemCache) go in capture order.</summary>
        public int StaticsCount => _statics.Count;

        internal void PrepareEffectMobileOrder(List<Chunk> chunks, sbyte maxZ, int offX, int offY, GpuWorldRenderer gpu, uint cameraKey)
        {
            EffectMobileFrame.End();
            if (!EffectMobileFrame.Needed) return;
            bool effects = _effects.Count != 0;
            foreach (var obj in _transparentObjects) effects |= obj is GameEffect;
            if (!effects) return;
            var frame = EffectMobileFrame.Shared;
            frame.Begin(gpu != null, cameraKey);
            CollectOrderMobiles(_statics, maxZ, frame, gpu);
            CollectOrderMobiles(_animations, maxZ, frame, gpu);
            CollectOrderMobiles(_transparentObjects, maxZ, frame, gpu);
            frame.CollectScenery(chunks, maxZ, offX, offY);
        }

        private static void CollectOrderMobiles(List<GameObject> objects, sbyte maxZ, EffectMobileFrame frame, GpuWorldRenderer gpu)
        {
            foreach (var obj in objects)
                if (obj.Z <= maxZ && obj is Mobile mobile) frame.AddMobile(mobile, obj.CalculateDepthZ(), gpu);
        }

        /// <summary>MUOC_GPU_ITEM_CHECK: the statics list's entry <paramref name="index"/>.</summary>
        internal GameObject StaticAt(int index) => _statics[index];

        /// <summary>MUOC_GPU_ITEM_CHECK: a hash of what the walk queued, in order, leaving out <paramref name="skip"/>'s objects.</summary>
        internal ulong DebugHash(Func<GameObject, bool> skip)
        {
            ulong h = 1469598103934665603UL;

            void Mix(List<GameObject> list, ulong salt)
            {
                h = (h ^ salt) * 1099511628211UL;

                foreach (var obj in list)
                {
                    if (!skip(obj))
                    {
                        h = (h ^ (ulong)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj) ^ (ulong)obj.AlphaHue << 32 ^
                             (obj.AllowedToDraw ? 1UL << 40 : 0)) * 1099511628211UL;
                    }
                }
            }

            Mix(_statics, 1);
            Mix(_animations, 2);
            Mix(_effects, 3);
            Mix(_transparentObjects, 4);

            return h;
        }

        /// <summary>MUOC_GPU_ITEM_CHECK (E12): what <see cref="DebugHash"/> hashes, listed.</summary>
        internal void DebugCollect(Func<GameObject, bool> skip, List<(int List, GameObject Obj, byte Alpha, bool Allowed)> into)
        {
            into.Clear();

            void Add(List<GameObject> list, int tag)
            {
                foreach (var obj in list)
                {
                    if (!skip(obj))
                    {
                        into.Add((tag, obj, obj.AlphaHue, obj.AllowedToDraw));
                    }
                }
            }

            Add(_statics, 1);
            Add(_animations, 2);
            Add(_effects, 3);
            Add(_transparentObjects, 4);
        }

        /// <summary>The statics-list index being captured (-1 outside that list): MUOC_GPU_ITEM_CHECK's insertion check.</summary>
        internal static int CaptureStaticsIndex = -1;

        /// <summary>MUOC_GPU_ITEM_CHECK (E7): when on, the capture mixes every object it reaches, and every cached ground item the
        /// item cache emits, into <see cref="CaptureOrderHash"/> in capture order (the dynamic buffer's order).</summary>
        internal static bool CaptureOrderOn;
        internal static ulong CaptureOrderHash;

        /// <summary>One step of the capture-order hash: order-sensitive, keyed by object identity.</summary>
        internal static ulong MixCaptureOrder(ulong h, object obj)
        {
            return (h ^ (ulong)(uint)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj)) * 1099511628211UL + 0x9E3779B97F4A7C15UL;
        }

        /// <summary>GPU world: items, mobiles and corpses (extracts) and multis (their views) go to the world pass (land and statics are baked).
        /// <paramref name="cached"/>: the scene whose cached ground items join the statics list's capture.</summary>
        internal int CaptureRenderLists<TSubmission>(UltimaBatcher2D batcher, sbyte maxGroundZ, GpuWorldRenderer gpu, GameScene cached = null)
            where TSubmission : struct
        {
            gpu.LateOpaqueFirst = HasWorldEffects(_effects, _transparentObjects) || StableTieOrder.On;
            gpu.TieStage = LegacyTieStage.Statics;
            int done = CaptureRenderList<TSubmission>(batcher, _statics, maxGroundZ, gpu, cached, true);
            CaptureStaticsIndex = -1;

            gpu.TieStage = LegacyTieStage.Animations;
            done += CaptureRenderList<TSubmission>(batcher, _animations, maxGroundZ, gpu, null, false);
            gpu.TieStage = LegacyTieStage.Transparent;
            return done + CaptureRenderList<TSubmission>(batcher, _transparentObjects, maxGroundZ, gpu, null, false);
        }

        /// <summary>MUOC_GPU_ITEM_CHECK (E12): <see cref="DrawDeferredRenderLists"/>' effects, captured only.</summary>
        internal int CaptureEffectsOnly<TSubmission>(UltimaBatcher2D batcher, sbyte maxGroundZ, GpuWorldRenderer gpu) where TSubmission : struct
        {
            int result = 0;
            gpu.TieStage = LegacyTieStage.Effects;

            foreach (var obj in _effects)
            {
                if (obj.Z <= maxGroundZ && obj is GameEffect effect && gpu.SubmitEffect<TSubmission>(batcher, effect, obj.CalculateDepthZ()))
                {
                    result++;
                }
            }

            return result;
        }

        /// <summary>GPU world: effects (into the world pass; lightning through FNA over it) and what FNA draws over the world
        /// pass (object handles).</summary>
        internal int DrawDeferredRenderLists<TSubmission>(UltimaBatcher2D batcher, sbyte maxGroundZ, GpuWorldRenderer gpu)
            where TSubmission : struct
        {
            int result = 0;
            long fxStamp = FrameStats.Stamp();

            FrameStats.Set(FrameCounter.Effects, _effects.Count);
            gpu.TieStage = LegacyTieStage.Effects;

            foreach (var obj in _effects)
            {
                if (obj.Z > maxGroundZ)
                {
                    continue;
                }

                // the list holds GameEffects only (Add)
                if (gpu.SubmitEffect<TSubmission>(batcher, Unsafe.As<GameEffect>(obj), obj.CalculateDepthZ()))
                {
                    result++;
                }
            }

            FrameStats.AddSince(FramePhase.WorldDrawEffects, fxStamp);

            if (_gumpSprites.Count > 0 || _gumpTexts.Count > 0)
            {
                result += DrawRenderListWithAtlas(batcher, _gumpSprites);
                result += DrawRenderListNoAtlas(batcher, _gumpTexts);
            }

            return result;
        }

        private static int CaptureRenderList<TSubmission>(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ, GpuWorldRenderer gpu, GameScene cached, bool statics)
            where TSubmission : struct
        {
#if MUOC_DEVTOOLS
            if (DeviceFixture.Active) return CaptureRenderListCore<TSubmission, DiagnosticTraversal>(batcher, renderList, maxGroundZ, gpu, cached, statics);
#endif
            return CaptureRenderListCore<TSubmission, NormalTraversal>(batcher, renderList, maxGroundZ, gpu, cached, statics);
        }

        private static int CaptureRenderListCore<TSubmission, TTraversal>(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ, GpuWorldRenderer gpu, GameScene cached, bool statics) where TSubmission : struct where TTraversal : struct
        {
            int done = 0;
            // FrameStats: time runs of one object kind (a clock read per object cost about 0.5 ms per frame with 20,000
            // objects in view, inflating the capture it measured)
            bool stats = FrameStats.On;
            FramePhase runPhase = FramePhase.PrepCaptureOther;
            long stamp = FrameStats.Stamp();
            // cached ground items (GameSceneGpuItemCache) go where the walk would have queued them
            int nextCached = cached?.GpuItemNextInsert ?? int.MaxValue;
            int count = renderList.Count;

            for (int i = 0; i <= count; i++)
            {
                if (i >= nextCached)
                {
                    stamp = FrameStats.AddSince(runPhase, stamp);
                    done += cached.EmitGpuItemRuns<TSubmission>(gpu, i);
                    stamp = FrameStats.AddSince(FramePhase.PrepCaptureCached, stamp);
                    nextCached = cached.GpuItemNextInsert;
                }

                if (i == count)
                {
                    break;
                }

                var obj = renderList[i];

                if (obj is Land || obj is Static || obj.Z > maxGroundZ)
                {
                    continue;
                }

                if (statics)
                {
                    CaptureStaticsIndex = i;
                }

                if (CaptureOrderOn)
                {
                    CaptureOrderHash = MixCaptureOrder(CaptureOrderHash, obj);
                }

                if (stats)
                {
                    bool mobile = obj is Mobile, item = !mobile && obj is Item;
                    FramePhase phase = mobile ? FramePhase.PrepCaptureMobile : item ? FramePhase.PrepCaptureItem : FramePhase.PrepCaptureOther;

                    if (phase != runPhase)
                    {
                        stamp = FrameStats.AddSince(runPhase, stamp);
                        runPhase = phase;
                    }

                    FrameStats.Inc(mobile ? FrameCounter.CaptureMobiles : item ? FrameCounter.CaptureItems : FrameCounter.CaptureOther);
                }

                if (gpu.DrawObjectForTraversal<TSubmission, TTraversal>(batcher, obj, obj.CalculateDepthZ()))
                {
                    done++;
                }
            }

            FrameStats.AddSince(runPhase, stamp);

            return done;
        }

#if MUOC_DEVTOOLS
        private static int DrawMeshLayersDiagnostic<TSubmission>(UltimaBatcher2D batcher, List<Chunk> chunks, bool land) where TSubmission : struct
        {
            int total = 0;
            foreach (var chunk in chunks)
            {
                var layer = land ? chunk.Mesh.Land : chunk.Mesh.Statics;
                int submitted = DrawMeshLayer<TSubmission>(batcher, layer);
                if (submitted > 0) DeviceFixture.RecordLegacyMesh(layer);
                total += submitted;
            }
            return total;
        }
#endif

        private static int DrawMeshLayer(UltimaBatcher2D batcher, MeshLayer layer)
            => DrawMeshLayer<OrdinarySubmission>(batcher, layer);

        private static int DrawMeshLayer<TSubmission>(UltimaBatcher2D batcher, MeshLayer layer) where TSubmission : struct
        {
            if (layer.VisibleSpriteCount == 0 || layer.VertexBuffer == null || layer.VertexBuffer.IsDisposed)
                return 0;

            if (!layer.FlushAlphaChanges(batcher.Gfx)) return 0;

            if (!layer.PlaceVisibleIndices(batcher.MeshIndices)) return 0;
            GfxBuffer indexBuffer = batcher.MeshIndices.Buffer;

#if MUOC_DEVTOOLS
            if (typeof(TSubmission) != typeof(OrdinarySubmission)) UltimaBatcher2D.LandBatchCheck.BeginMesh(layer);
#endif
            for (int i = 0; i < layer.VisibleRunCount; i++)
            {
                ref var run = ref layer.VisibleRuns[i];
                if (typeof(TSubmission) != typeof(OrdinarySubmission)) batcher.DrawDirectIndexedLand(layer.VerticesOf(run), indexBuffer, run.Texture, layer.FirstIndex + run.Start * 6, run.Count * 6);
                else batcher.DrawDirectIndexed(layer.VerticesOf(run), indexBuffer, run.Texture, layer.FirstIndex + run.Start * 6, run.Count * 6);
            }

#if MUOC_DEVTOOLS
            if (typeof(TSubmission) != typeof(OrdinarySubmission)) UltimaBatcher2D.LandBatchCheck.EndMesh();
#endif
            return layer.VisibleSpriteCount;
        }

        private static int DrawRenderList(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ)
            => DrawRenderList<OrdinarySubmission>(batcher, renderList, maxGroundZ);

        private static int DrawRenderList<TSubmission>(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ)
            where TSubmission : struct
        {
            int done = 0;

            foreach (var obj in renderList)
            {
                if (obj.Z <= maxGroundZ)
                {
                    float depth = obj.CalculateDepthZ();
                    // clip-4: the land views' shapes with depth_model on (nothing with it off)
                    LegacyGeoDepth.BeginView(batcher, obj);
                    if (typeof(TSubmission) == typeof(LandSubmission) && obj is Land land)
                    {
                        bool corners = land.IsStretched && Client.Game.UO.Texmaps.GetTexmap(Client.Game.UO.FileManager.TileData.LandData[land.Graphic].TexID).Texture != null;
                        batcher.BeginLandTile(land.X + land.Y, land.IsStretched && !corners ? 0 : land.Z,
                            (land.X + land.Y) * 22 - 4 * land.Z - 22 - land.RealScreenPosition.Y, corners);
                    }
                    int queued = UltimaBatcher2D.CollectFrameStats ? batcher.SpritesQueued : 0;
#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.BeginObject(obj);
#endif
                    bool drawn = obj.Draw(batcher, obj.RealScreenPosition.X, obj.RealScreenPosition.Y, depth);
                    batcher.EndGeo();
                    if (typeof(TSubmission) == typeof(LandSubmission)) batcher.EndLandAnchor();
#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.EndObject();
#endif

                    if (UltimaBatcher2D.CollectFrameStats)
                    {
                        CountSprites(batcher, obj, queued);
                    }

                    if (drawn)
                    {
                        done++;
                    }
                }
            }

            return done;
        }

        internal static int DrawWorldEffectsAndTransparency(UltimaBatcher2D batcher,
            List<GameObject> effects, List<GameObject> transparentObjects, sbyte maxGroundZ, GameScene cached = null)
            => DrawWorldEffectsAndTransparency<OrdinarySubmission>(batcher, effects, transparentObjects, maxGroundZ, cached);

        internal static int DrawWorldEffectsAndTransparency<TSubmission>(UltimaBatcher2D batcher,
            List<GameObject> effects, List<GameObject> transparentObjects, sbyte maxGroundZ, GameScene cached = null)
            where TSubmission : struct
        {
#if MUOC_DEVTOOLS
            DeviceFixture.ApplyRouting(ref effects, ref transparentObjects);
#endif
            if (!HasWorldEffects(effects, transparentObjects) && !StableTieOrder.On)
            {
                return DrawWorldRenderListPass<TSubmission>(batcher, transparentObjects, maxGroundZ, null, cached);
            }

            // Option A: stable opaque-body order, then stable no-write/translucent order.
            // Each pass is linear; no depth-dependent prefix or effect-list searches.
            return DrawWorldRenderListPass<TSubmission>(batcher, transparentObjects, maxGroundZ, true, cached) +
                   DrawEffectRenderList<TSubmission>(batcher, effects, maxGroundZ) +
                   DrawWorldRenderListPass<TSubmission>(batcher, transparentObjects, maxGroundZ, false, cached);
        }

        private static bool HasWorldEffects(List<GameObject> effects, List<GameObject> transparentObjects)
        {
#if MUOC_DEVTOOLS
            if (DeviceFixture.InstrumentLegacyTraversal) return HasWorldEffectsDiagnostic(effects, transparentObjects);
#endif
            return HasWorldEffectsNormal(effects, transparentObjects);
        }

        private static bool HasWorldEffectsNormal(List<GameObject> effects, List<GameObject> transparentObjects)
        {
            if (effects.Count > 0) return true;
            foreach (var obj in transparentObjects)
            {
                if (obj is GameEffect) return true;
            }
            return false;
        }

#if MUOC_DEVTOOLS
        private static bool HasWorldEffectsDiagnostic(List<GameObject> effects, List<GameObject> transparentObjects)
        {
#if MUOC_DEVTOOLS
            long routeStart = DeviceFixture.RouteStart();
            try
            {
#endif
            if (effects.Count > 0) return true;
            foreach (var obj in transparentObjects)
            {
#if MUOC_DEVTOOLS
                if (DeviceFixture.Counting) DeviceFixture.Counts.ScanVisit();
#endif
                if (obj is GameEffect) return true;
            }
            return false;
#if MUOC_DEVTOOLS
            }
            finally { DeviceFixture.RouteEnd(routeStart); }
#endif
        }
#endif

        // the Legacy world's effect list (GameEffects only: Add) through EffectSpriteSink
        private static int DrawEffectRenderList(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ)
            => DrawEffectRenderList<OrdinarySubmission>(batcher, renderList, maxGroundZ);

        private static int DrawEffectRenderList<TSubmission>(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ)
            where TSubmission : struct
        {
#if MUOC_DEVTOOLS
            if (DeviceFixture.InstrumentLegacyTraversal) return DrawEffectRenderListDiagnostic<TSubmission>(batcher, renderList, maxGroundZ);
#endif
            return DrawEffectRenderListNormal<TSubmission>(batcher, renderList, maxGroundZ);
        }

        private static int DrawEffectRenderListNormal<TSubmission>(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ) where TSubmission : struct
        {
            if (renderList.Count == 0)
            {
                return 0;
            }

            int done = 0;

            // Blended effects add without writing world depth; later transparent objects and UI use Default again.
            try
            {
                batcher.SetStencil(GfxDepth.Read);
                foreach (var obj in renderList)
                {
#if MUOC_DEVTOOLS
                    if (GoldenCapture.Recording)
                    {
                        GoldenCapture.MarkLegacy(obj);
                    }
#endif
                    int queued = UltimaBatcher2D.CollectFrameStats ? batcher.SpritesQueued : 0;

#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.BeginObject(obj);
#endif
                    if (obj.Z <= maxGroundZ && (typeof(TSubmission) == typeof(LandSubmission)
                        ? EffectSpriteSink.DrawLegacyLand(batcher, Unsafe.As<GameEffect>(obj), obj.CalculateDepthZ())
                        : EffectSpriteSink.DrawLegacy<TSubmission>(batcher, Unsafe.As<GameEffect>(obj), obj.CalculateDepthZ())))
                    {
                        done++;
                    }

#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.EndObject();
#endif
                    if (UltimaBatcher2D.CollectFrameStats)
                    {
                        CountSprites(batcher, obj, queued);
                    }
                }
            }
            finally
            {
                batcher.SetStencil(GfxDepth.ReadWrite);
            }

            return done;
        }

#if MUOC_DEVTOOLS
        private static int DrawEffectRenderListDiagnostic<TSubmission>(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ) where TSubmission : struct
        {
            if (renderList.Count == 0)
            {
                return 0;
            }

            int done = 0;

            // Blended effects add without writing world depth; later transparent objects and UI use Default again.
            try
            {
                batcher.SetStencil(GfxDepth.Read);
                foreach (var obj in renderList)
                {
#if MUOC_DEVTOOLS
                    long routeStart = DeviceFixture.RouteStart();
                    if (DeviceFixture.Counting) DeviceFixture.Counts.EffectVisit();
                    DeviceFixture.RouteEnd(routeStart);
#endif
#if MUOC_DEVTOOLS
                    if (GoldenCapture.Recording)
                    {
                        GoldenCapture.MarkLegacy(obj);
                    }
#endif
                    int queued = UltimaBatcher2D.CollectFrameStats ? batcher.SpritesQueued : 0;

#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.BeginObject(obj);
#endif
                    if (obj.Z <= maxGroundZ && (typeof(TSubmission) == typeof(LandSubmission)
                        ? EffectSpriteSink.DrawLegacyLand(batcher, Unsafe.As<GameEffect>(obj), obj.CalculateDepthZ())
                        : EffectSpriteSink.DrawLegacy<TSubmission>(batcher, Unsafe.As<GameEffect>(obj), obj.CalculateDepthZ())))
                    {
                        done++;
                    }

#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.EndObject();
#endif
                    if (UltimaBatcher2D.CollectFrameStats)
                    {
                        CountSprites(batcher, obj, queued);
                    }
                }
            }
            finally
            {
                batcher.SetStencil(GfxDepth.ReadWrite);
            }

            return done;
        }
#endif

        // the Legacy world's lists: DrawRenderList with mobiles and items through LegacySpriteSink
        private static int DrawWorldRenderList(UltimaBatcher2D batcher, List<GameObject> renderList, sbyte maxGroundZ)
            => DrawWorldRenderListPass(batcher, renderList, maxGroundZ, null);

        private static int DrawWorldRenderListPass(UltimaBatcher2D batcher, List<GameObject> renderList,
            sbyte maxGroundZ, bool? opaquePass, GameScene cached = null, bool residentRuns = false)
            => DrawWorldRenderListPass<OrdinarySubmission>(batcher, renderList, maxGroundZ, opaquePass, cached, residentRuns);

        private static int DrawWorldRenderListPass<TSubmission>(UltimaBatcher2D batcher, List<GameObject> renderList,
            sbyte maxGroundZ, bool? opaquePass, GameScene cached = null, bool residentRuns = false)
            where TSubmission : struct
        {
#if MUOC_DEVTOOLS
            if (DeviceFixture.InstrumentLegacyTraversal)
                return DrawWorldRenderListDiagnostic<TSubmission>(batcher, renderList, maxGroundZ, opaquePass, cached, residentRuns);
#endif
            return DrawWorldRenderListNormal<TSubmission>(batcher, renderList, maxGroundZ, opaquePass, cached, residentRuns);
        }

        private static int DrawWorldRenderListNormal<TSubmission>(UltimaBatcher2D batcher, List<GameObject> renderList,
            sbyte maxGroundZ, bool? opaquePass, GameScene cached = null, bool residentRuns = false) where TSubmission : struct
        {
            int done = 0;
            // the draws don't change the list (the List enumerator this loop used would have thrown)
            ReadOnlySpan<GameObject> list = CollectionsMarshal.AsSpan(renderList);

            bool emitResidentRuns = residentRuns && cached != null && cached.HasLegacyItemRuns;
            bool effectRun = false;
            try
            {
                for (int i = 0; i <= list.Length; i++)
                {
                    if (emitResidentRuns) done += cached.EmitLegacyItemRuns<TSubmission>(batcher, i);
                    if (i == list.Length) break;
                    GameObject obj = list[i];
                    float depth = obj.CalculateDepthZ();
                    bool shadowOnly = cached?.IsMeshShadowOnly(obj) == true;
                    bool splitStatic = shadowOnly || opaquePass.HasValue && obj is Static st && st.HasOpaqueWorldSprite;
                    bool opaqueMulti = opaquePass.HasValue && obj is Multi multi && multi.HasOpaqueWorldSprite;
                    if (opaquePass == true && (shadowOnly || !splitStatic && !opaqueMulti) || opaquePass == false && opaqueMulti)
                    {
                        continue;
                    }
                    LegacySpriteSink.Prefetch(list, i);
                    // Fading/translucent effects keep their transparent-list position. Only run boundaries flush.
                    bool effect = obj is GameEffect;
                    if (obj.Z <= maxGroundZ && effect != effectRun)
                    {
                        if (effect)
                        {
                            effectRun = true;
                            batcher.SetStencil(GfxDepth.Read);
                        }
                        else
                        {
                            effectRun = false;
                            batcher.SetStencil(GfxDepth.ReadWrite);
                        }
                    }
#if MUOC_DEVTOOLS
                    if (GoldenCapture.Recording)
                    {
                        GoldenCapture.MarkLegacy(obj);
                    }
#endif
                    int queued = UltimaBatcher2D.CollectFrameStats ? batcher.SpritesQueued : 0;

#if MUOC_DEVTOOLS
                    if (obj is Item item && obj.Z <= maxGroundZ) cached?.LegacyItemCheckSubmit(item, residentRuns ? i : -1, false);
#endif
#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.BeginObject(obj);
#endif
                    bool drawn = false;
                    if (obj.Z <= maxGroundZ)
                    {
                        if (splitStatic)
                        {
                            // Shadows keep their key; preparing their unused shape would repeat the tile's Land scan.
                            if (opaquePass == true) LegacyGeoDepth.BeginView(batcher, obj);
                            if (typeof(TSubmission) == typeof(LandSubmission)) batcher.BeginLandAnchor(shadowOnly || opaquePass == false ? LandSurfaceClip.ShadowCasterAnchor(obj) : LandSurfaceClip.Anchor(obj));
                            try
                            {
                                drawn = ((Static)obj).DrawParts(batcher, obj.RealScreenPosition.X, obj.RealScreenPosition.Y,
                                    depth, shadowOnly || opaquePass == false, !shadowOnly && opaquePass == true);
                            }
                            finally
                            {
                                if (opaquePass == true) batcher.EndGeo();
                                if (typeof(TSubmission) == typeof(LandSubmission)) batcher.EndLandAnchor();
                            }
                        }
                        else
                        {
                            drawn = typeof(TSubmission) == typeof(LandSubmission)
                                ? LegacySpriteSink.DrawLand(batcher, obj, depth)
                                : LegacySpriteSink.Draw<TSubmission>(batcher, obj, depth);
                        }
                    }
#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.EndObject();
#endif
                    if (drawn && !(splitStatic && opaquePass == true))
                    {
                        done++;
                    }

                    if (UltimaBatcher2D.CollectFrameStats)
                    {
                        CountSprites(batcher, obj, queued, !splitStatic || opaquePass == true);
                    }
                }
            }
            finally
            {
                if (effectRun)
                {
                    batcher.SetStencil(GfxDepth.ReadWrite);
                }
            }

            return done;
        }

#if MUOC_DEVTOOLS
        private static int DrawWorldRenderListDiagnostic<TSubmission>(UltimaBatcher2D batcher, List<GameObject> renderList,
            sbyte maxGroundZ, bool? opaquePass, GameScene cached = null, bool residentRuns = false) where TSubmission : struct
        {
            int done = 0;
            // the draws don't change the list (the List enumerator this loop used would have thrown)
            ReadOnlySpan<GameObject> list = CollectionsMarshal.AsSpan(renderList);

            bool emitResidentRuns = residentRuns && cached != null && cached.HasLegacyItemRuns;
            bool effectRun = false;
            try
            {
                for (int i = 0; i <= list.Length; i++)
                {
                    if (emitResidentRuns) done += cached.EmitLegacyItemRuns<TSubmission>(batcher, i);
                    if (i == list.Length) break;
                    GameObject obj = list[i];
#if MUOC_DEVTOOLS
                    long routeStart = DeviceFixture.RouteStart();
                    if (DeviceFixture.Counting)
                    {
                        if (DeviceFixture.LatePass) DeviceFixture.Counts.BodyVisit();
                        else DeviceFixture.Counts.StaticVisits++;
                    }
#endif
                    float depth = obj.CalculateDepthZ();
                    bool shadowOnly = cached?.IsMeshShadowOnly(obj) == true;
                    bool splitStatic = shadowOnly || opaquePass.HasValue && obj is Static st && st.HasOpaqueWorldSprite;
                    bool opaqueMulti = opaquePass.HasValue && obj is Multi multi && multi.HasOpaqueWorldSprite;
                    if (opaquePass == true && (shadowOnly || !splitStatic && !opaqueMulti) || opaquePass == false && opaqueMulti)
                    {
#if MUOC_DEVTOOLS
                        DeviceFixture.RouteEnd(routeStart);
#endif
                        continue;
                    }
#if MUOC_DEVTOOLS
                    DeviceFixture.RouteEnd(routeStart);
#endif
                    LegacySpriteSink.Prefetch(list, i);
                    // Fading/translucent effects keep their transparent-list position. Only run boundaries flush.
                    bool effect = obj is GameEffect;
                    if (obj.Z <= maxGroundZ && effect != effectRun)
                    {
                        if (effect)
                        {
                            effectRun = true;
                            batcher.SetStencil(GfxDepth.Read);
                        }
                        else
                        {
                            effectRun = false;
                            batcher.SetStencil(GfxDepth.ReadWrite);
                        }
                    }
#if MUOC_DEVTOOLS
                    if (GoldenCapture.Recording)
                    {
                        GoldenCapture.MarkLegacy(obj);
                    }
#endif
                    int queued = UltimaBatcher2D.CollectFrameStats ? batcher.SpritesQueued : 0;

#if MUOC_DEVTOOLS
                    if (obj is Item item && obj.Z <= maxGroundZ) cached?.LegacyItemCheckSubmit(item, residentRuns ? i : -1, false);
#endif
#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.BeginObject(obj);
#endif
                    bool drawn = false;
#if MUOC_DEVTOOLS
                    DeviceFixture.BeginLegacyObject(batcher, obj);
                    try
                    {
#endif
                    if (obj.Z <= maxGroundZ)
                    {
                        if (splitStatic)
                        {
                            // Shadows keep their key; preparing their unused shape would repeat the tile's Land scan.
                            if (opaquePass == true) LegacyGeoDepth.BeginView(batcher, obj);
                            if (typeof(TSubmission) == typeof(LandSubmission)) batcher.BeginLandAnchor(shadowOnly || opaquePass == false ? LandSurfaceClip.ShadowCasterAnchor(obj) : LandSurfaceClip.Anchor(obj));
                            try
                            {
                                drawn = ((Static)obj).DrawParts(batcher, obj.RealScreenPosition.X, obj.RealScreenPosition.Y,
                                    depth, shadowOnly || opaquePass == false, !shadowOnly && opaquePass == true);
                            }
                            finally
                            {
                                if (opaquePass == true) batcher.EndGeo();
                                if (typeof(TSubmission) == typeof(LandSubmission)) batcher.EndLandAnchor();
                            }
                        }
                        else
                        {
                            drawn = typeof(TSubmission) == typeof(LandSubmission)
                                ? LegacySpriteSink.DrawLand(batcher, obj, depth)
                                : LegacySpriteSink.Draw<TSubmission>(batcher, obj, depth);
                        }
                    }
#if MUOC_DEVTOOLS
                    if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandClipCheck.EndObject();
#endif
#if MUOC_DEVTOOLS
                    }
                    finally { DeviceFixture.EndLegacyObject(batcher); }
#endif
                    if (drawn && !(splitStatic && opaquePass == true))
                    {
                        done++;
                    }

                    if (UltimaBatcher2D.CollectFrameStats)
                    {
                        CountSprites(batcher, obj, queued, !splitStatic || opaquePass == true);
                    }
                }
            }
            finally
            {
                if (effectRun)
                {
                    batcher.SetStencil(GfxDepth.ReadWrite);
                }
            }

            return done;
        }
#endif

        // legacy-sprite-split (FrameStats leg_spr_*): which kinds of world object the batcher's per-frame sprites come from,
        // to size a Legacy vertex cache (static kinds can be kept between frames, mobiles cannot)
        internal static int SpriteKind(GameObject obj) => obj switch
        {
            Land => 0,
            Static or Multi => 1,
            Item item => item.IsCorpse ? 3 : 2,
            Mobile => 4,
            GameEffect => 5,
            _ => 6
        };

        private static void CountSprites(UltimaBatcher2D batcher, GameObject obj, int queued, bool countObject = true)
        {
            int n = batcher.SpritesQueued - queued;

            if (n > 0)
            {
                int kind = SpriteKind(obj);
                UltimaBatcher2D.FrameSpriteSplit[kind] += n;
                if (countObject)
                {
                    UltimaBatcher2D.FrameObjectSplit[kind]++;
                }
            }
        }

        private static int DrawRenderListWithAtlas(UltimaBatcher2D batcher, List<GumpCommand> renderList)
            => DrawGumpCommands(batcher, renderList);

        private static int DrawRenderListNoAtlas(UltimaBatcher2D batcher, List<GumpCommand> renderList)
            => DrawGumpCommands(batcher, renderList);

        private static int DrawGumpCommands(UltimaBatcher2D batcher, List<GumpCommand> renderList)
        {
            int done = 0;

            // A span, not the List<T> enumerator. Commands never queue into the list being drawn (nested
            // controls such as ResizePic draw their children through their own RenderLists).
            var span = CollectionsMarshal.AsSpan(renderList);
            for (int i = 0; i < span.Length; i++)
            {
                if (span[i].Execute(batcher))
                {
                    done++;
                }
            }

            return done;
        }
    }
}
