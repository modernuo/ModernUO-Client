// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Collections.Generic;
using System.Threading;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Managers;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Buffers;
using Uo.Pack;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

/// <summary>Current draw geometry, including mobiles in the later transparent list. No targets or extra draw passes.</summary>
internal sealed class EffectMobileFrame
{
    internal static readonly EffectMobileFrame Shared = new();
    internal static EffectMobileFrame Current;
    private EffectOrderPiece[] _strips = Array.Empty<EffectOrderPiece>(), _scenery = Array.Empty<EffectOrderPiece>();
    private Mobile[] _mobiles = Array.Empty<Mobile>();
    private int _stripCount, _sceneryCount, _mobileCount;
    // Membership of _mobiles: a mobile is in the list when its EffectOrderStamp equals _stamp.
    // Stamps come from one process-wide counter and are renewed at Begin and End, so a stale or
    // never-set stamp (0) cannot match. Replaces a linear scan per added and drawn mobile.
    private static int s_lastStamp;
    private int _stamp = NextStamp();
    private readonly EffectOrderQuery _orderQuery = new();
    private int _queryGeneration = -1, _queryStripCount = -1, _querySceneryCount = -1;
    private float[] _boundaryDepths = Array.Empty<float>();
    private int _boundaryGeneration = -1, _boundaryCount = -1;
    private MobileSpriteExtract _extract;
    private ItemSpriteExtract _items;
    private SpriteInstance[] _seated = Array.Empty<SpriteInstance>();
    private Map.Map _map;
    internal bool Gpu;
    internal uint CameraKey;
    internal int Generation;
    internal ReadOnlySpan<EffectOrderPiece> Strips => _strips.AsSpan(0, _stripCount);
    internal ReadOnlySpan<EffectOrderPiece> Scenery => _scenery.AsSpan(0, _sceneryCount);
    internal ReadOnlySpan<Mobile> Mobiles => _mobiles.AsSpan(0, _mobileCount);

    internal static bool Needed
    {
        get
        {
            bool needed = EffectMobileOrder.On;
#if CUO_DEVTOOLS
            needed |= ClassicUO.OrderDiagnostics.OrderInvariantCheck.On;
#endif
            return needed && !DepthModel.On;
        }
    }

    internal void Begin(bool gpu, uint cameraKey)
    {
        Array.Clear(_mobiles, 0, _mobileCount);
        _stripCount = _sceneryCount = _mobileCount = 0;
        _map = null;
        _stamp = NextStamp();
        Gpu = gpu;
        CameraKey = cameraKey;
        Generation++;
        Current = this;
    }

    internal static void End()
    {
        var frame = Current;
        Current = null;
        if (frame == null) return;
        // Snapshots retain capacity, not mobiles (and their world), after the draw completes.
        Array.Clear(frame._mobiles, 0, frame._mobileCount);
        frame._mobileCount = 0;
        frame._stamp = NextStamp();
        frame._map = null;
    }

    private static int NextStamp()
    {
        int stamp = Interlocked.Increment(ref s_lastStamp);
        return stamp != 0 ? stamp : Interlocked.Increment(ref s_lastStamp);
    }

    // The stamp lives on the mobile, so membership holds for one frame instance at a time; production uses only Shared.
    internal bool Contains(Mobile mobile) => mobile.EffectOrderStamp == _stamp;

    internal void Track(Mobile mobile)
    {
        Add(ref _mobiles, ref _mobileCount, mobile);
        mobile.EffectOrderStamp = _stamp;
    }

    private static void Add<T>(ref T[] buffer, ref int count, T value)
    {
        if (count == buffer.Length)
        {
            T[] next = BufferPool.Rent<T>(Math.Max(64, count * 2));
            buffer.AsSpan(0, count).CopyTo(next);
            if (buffer.Length != 0) BufferPool.Return(buffer, clearArray: true);
            buffer = next;
        }
        buffer[count++] = value;
    }

    // Identity belongs to this active draw only; another mobile with the same serial is not prepared.
    internal bool IsPrepared(Mobile mobile)
    {
        return ReferenceEquals(Current, this) && Contains(mobile);
    }

    // Preparation and both draw sinks share one update boundary. Read the row afresh because
    // another mobile's dirty-tag removal may have moved component storage since preparation.
    internal static EcsRow ReadAnimation(Mobile mobile, Friflo.Engine.ECS.Entity entity)
    {
        var data = EcsRead.Row(entity);
        if (Current?.IsPrepared(mobile) == true) return data;
        bool dirty = MobileAnimationSystem.TakeDirty(entity, in data);
        if (dirty) data = EcsRead.Row(entity);
        mobile.World.Ecs.Animation.UpdateInPlace(mobile.World, mobile, entity, in data, dirty,
            ref data.Get<AnimationState>(), ref data.Get<MobileRenderState>());
        return data;
    }

    internal void AddMobile(Mobile mobile, float depth, GpuWorldRenderer gpuRenderer)
    {
        if (Contains(mobile)) return;
        if (mobile.IsDestroyed || !mobile.AllowedToDraw || !MobileEntityLookup.TryGet(mobile, out var entity)) return;
        var data = ReadAnimation(mobile, entity);
        var anims = Client.Game.UO.FileManager.Animations;
        Track(mobile);
        _map = mobile.World.Map;
        if (gpuRenderer != null)
        {
            gpuRenderer.CollectMobileOrder(mobile, entity, in data, depth, this);
            return;
        }
        _extract ??= new MobileSpriteExtract(anims);
        var replay = _extract.SelectOrder(entity, in data, mobile.RealScreenPosition.X, mobile.RealScreenPosition.Y, depth, mobile.FrameCache,
            ClientLegacySpriteSource.Instance);
        ref readonly var rs = ref data.Get<MobileRenderState>();
        MobileSpriteExtract.GeoAnchor(in data.Get<AnimationState>(), in rs,
            mobile.RealScreenPosition.X, mobile.RealScreenPosition.Y, out int ax, out int ay);
        var screenAnchor = new Point(ax, ay);
        if (!replay.IsEmpty)
        {
            CollectLegacy(replay, mobile.RealScreenPosition.X + rs.OffsetX, mobile.RealScreenPosition.Y + rs.OffsetY,
                unchecked((int)mobile.Serial), mobile.X, depth, screenAnchor, mobile.X + mobile.Y);
        }
        else
        {
            Collect(_extract.Selected, anims.PackFrames, unchecked((int)mobile.Serial), depth + 1f, screenAnchor, mobile.X + mobile.Y);
        }
    }

    internal void CollectLegacy(ReadOnlySpan<MobileFrameCache.LegacyEntry> entries, int x, int y, int owner, int tileX, float depth,
        Point? screenAnchor = null, int tileSum = EffectMobileOrder.NoTileSum)
    {
        foreach (ref readonly var entry in entries)
        {
            if (entry.Mode == SpriteCaptureMode.Shadow || entry.Hue.Z <= 0) continue;
            var bounds = entry.PoseOrderBounds ?? new Rectangle(entry.X, entry.Y, entry.Source.Width, entry.Source.Height);
            if (entry.PoseOrderBounds.HasValue && bounds.IsEmpty) continue;
            bounds.Offset(x, y);
            Add(ref _strips, ref _stripCount, new EffectOrderPiece(bounds,
                MobileSpriteExtract.DepthOf(depth, entry.Kind, entry.Add), tileX, 7, owner, depth + 1,
                screenAnchor ?? new Point(x + 22, y + 19), tileSum));
        }
    }

    internal void CollectGpu(ReadOnlySpan<SpriteInstance> instances, int offX, int offY, int owner, int tileX, float anchor,
        Point screenAnchor = default, int tileSum = EffectMobileOrder.NoTileSum)
    {
        foreach (ref readonly var entry in instances)
        {
            if (entry.Mode == HueMode.Shadow) continue;
            float depth = (MathF.Round(anchor * 100) + (GpuDepthKey.Primary(entry.Depth) - GpuDepthKey.Primary(EffectMobileOrder.Key(anchor, tileX, 7)))) / 100f;
            int shear = (entry.Flags & SpriteInstance.FlagDeform) != 0 ? (sbyte)(entry.Corners >> 16) : 0;
            var bounds = new Rectangle(entry.X - offX + Math.Min(0, shear), entry.Y - offY,
                entry.Width + Math.Abs(shear), entry.Height);
            Add(ref _strips, ref _stripCount, new EffectOrderPiece(bounds, depth, tileX, 7, owner, anchor, screenAnchor, tileSum));
        }
    }

    internal void Collect(ReadOnlySpan<DynamicSprite> sprites, AnimFrameEntry[] frames, int owner, float anchor,
        Point screenAnchor = default, int tileSum = EffectMobileOrder.NoTileSum)
    {
        foreach (ref readonly var s in sprites)
        {
            if ((int)s.Hue.Y == ShaderHueTranslator.SHADER_SHADOW || s.Hue.Z <= 0 || s.Id >= frames.Length) continue;
            ref readonly var sp = ref frames[s.Id].Sprite;
            if (!sp.Present) continue;
            if ((s.Flags & DynamicSpriteFlags.Sitted) != 0)
            {
                if ((s.Flags & DynamicSpriteFlags.AuthoredSeat) != 0)
                {
                    if (_seated.Length == 0) _seated = BufferPool.Rent<SpriteInstance>(4);
                    var tables = new GpuSpriteTables(Array.Empty<SpriteEntry>(), frames, null, int.MaxValue, 0, false);
                    int count = 0;
                    GpuSpriteResolve.Resolve(in tables, in s, 0, 0, ref _seated, ref count);
                    for (int j = 0; j < count; j++)
                    {
                        ref readonly var section = ref _seated[j];
                        int shear = (section.Flags & SpriteInstance.FlagDeform) != 0 ? (sbyte)(section.Corners >> 16) : 0;
                        var bounds = new Rectangle(section.X + Math.Min(0, shear), section.Y,
                            section.Width + Math.Abs(shear), section.Height);
                        Add(ref _strips, ref _stripCount, new EffectOrderPiece(bounds, s.Depth, s.ObjX, s.Rank, owner, anchor, screenAnchor, tileSum));
                    }
                    continue;
                }
                // Legacy draws untrimmed atlas sections: the upper edge shifts eight pixels,
                // the middle shears back and the legs stay at the original x.
                float bottom = Math.Max(s.SitMod.X, Math.Max(s.SitMod.Y, s.SitMod.Z));
                if (bottom <= 0) continue;
                bool shifted = s.SitMod.X != 0 || s.SitMod.Y != 0;
                var seated = new Rectangle(s.X - (shifted && s.Flipped ? 8 : 0), s.Y,
                    sp.OrigW + (shifted ? 8 : 0), (int)MathF.Ceiling(sp.OrigH * bottom));
                Add(ref _strips, ref _stripCount, new EffectOrderPiece(seated, s.Depth, s.ObjX, s.Rank, owner, anchor, screenAnchor, tileSum));
                continue;
            }
            var rect = RenderProfileGeometry.VisibleBounds(in sp, s.X, s.Y - s.SrcY, s.Flipped,
                s.SrcX, s.SrcY, s.SrcW == 0 ? sp.OrigW : s.SrcW, s.SrcH);
            if (rect.IsEmpty) continue;
            Add(ref _strips, ref _stripCount, new EffectOrderPiece(rect, s.Depth, s.ObjX, s.Rank, owner, anchor, screenAnchor, tileSum));
        }
    }

    internal void CollectScenery(List<Chunk> chunks, sbyte maxZ, int offX, int offY)
    {
        var art = Client.Game.UO.FileManager.Arts.PackSpriteEntries;
        var frames = Client.Game.UO.FileManager.Animations.PackFrames;
        ItemSpriteInput.BeginFrame();
        foreach (var chunk in chunks)
        for (int cell = 0; cell < 64; cell++)
        for (var obj = TileWalk.Begin(chunk, cell, out var walk); obj != null; obj = walk.Next())
        {
            if (obj is Mobile or GameEffect || obj.IsDestroyed || !obj.AllowedToDraw || obj.Z > maxZ) continue;
            float baseDepth = obj.CalculateDepthZ();
            int px = (obj.X - obj.Y) * 22 - offX - 22;
            int py = (obj.X + obj.Y) * 22 - obj.Z * 4 - offY - 22;
            if (obj is Item item)
            {
                if (!item.IsCorpse && !Boundary(baseDepth + .5f)) continue;
                _items ??= new ItemSpriteExtract();
                ItemSpriteInput.Gather(item, out var input);
                _items.Select(in input, frames != null, px, py, baseDepth);
                CollectScenerySprites(_items.Selected, art, frames);
                continue;
            }
            float sceneryDepth = baseDepth;
            if (obj is Multi multi)
            {
                if (!MultiDraw(multi, ref px, ref py, ref sceneryDepth)) continue;
            }
            else sceneryDepth += .5f;
            if (!Boundary(sceneryDepth)) continue;
            Rectangle bounds;
            if (obj is Land land)
            {
                bounds = LandBounds(px, py, land.Z, land.IsStretched, in land.YOffsets);
            }
            else
            {
                ushort drawn = ClassicUO.Game.Data.StaticRenderFacts.Drawn(obj);
                drawn = (ushort)(drawn + ClassicUO.Game.Data.RenderAnimationPhase.For(obj, drawn).Offset);
                uint graphic = (uint)drawn + 0x4000;
                if (graphic >= art.Length) continue;
                ref readonly var sp = ref art[graphic];
                if (!sp.Present || sp.OrigW == 0) continue;
                bounds = StaticBounds(px, py, sp.OrigW, sp.OrigH,
                    obj is Static stat && stat.ItemData.IsWet && ProfileManager.CurrentProfile?.AnimatedWaterEffect == true);
            }
            // Baked equal-priority ranks depend on tile insertion. Keep all eight possibilities: a
            // conservative blocked move is preferable to crossing unseen scenery at a packed tie.
            for (int rank = 0; rank < (Gpu ? 8 : 1); rank++)
                Add(ref _scenery, ref _sceneryCount, new EffectOrderPiece(bounds, sceneryDepth, obj.X, rank, 0, 0));
        }
    }

    internal EffectOrderResult Apply(Rectangle bounds, float depth, int x, int anchoredOwner = 0, Point effectAnchor = default,
        int y = NoTile) =>
        Resolve(bounds, depth, x, EffectMobileOrder.On, Gpu, anchoredOwner, effectAnchor, y);

    internal const int NoTile = int.MinValue;

    internal EffectOrderResult Resolve(Rectangle bounds, float depth, int x, bool enabled, bool gpu,
        int anchoredOwner = 0, Point effectAnchor = default, int y = NoTile)
    {
        if (!enabled) return EffectMobileOrder.Resolve(bounds, depth, x, default, default, false, gpu, CameraKey);
        Query(bounds, out var strips, out var scenery);
        var result = EffectMobileOrder.Resolve(bounds, depth, x, strips, scenery, true, gpu, CameraKey, anchoredOwner, effectAnchor,
            _orderQuery.ConflictIndex, y == NoTile ? EffectMobileOrder.NoTileSum : x + y);
        // Land floor: an adjustment never lowers an effect through the land of its own tile or
        // the tiles one diagonal ahead (the V cut). Both renderers keep the original depth.
        if (result.Ordered && y != NoTile && LandCrossing(x, y, depth, result.Depth) != 0)
            return EffectMobileOrder.Resolve(bounds, depth, x, default, default, false, gpu, CameraKey)
                with { Decision = EffectOrderDecision.LandFloorBlocked, ChosenMobile = result.ChosenMobile };
        return result;
    }

    internal Func<int, int, float> LandDepthForTests;

    // The lands an adjusted effect passed before and fails after: its own tile and the two tiles
    // one diagonal ahead. Only a lowering move can cross; raising moves return 0 at once.
    internal int LandCrossing(int x, int y, float original, float adjusted)
    {
        float from = MathF.Round(original * 100f), to = MathF.Round(adjusted * 100f);
        if (to >= from) return 0;
        int crossings = 0;
        for (int i = 0; i < 3; i++)
        {
            float land = LandDepth(x + (i == 1 ? 1 : 0), y + (i == 2 ? 1 : 0));
            if (float.IsNaN(land)) continue;
            float l = MathF.Round(land * 100f);
            if (from >= l && to < l) crossings++;
        }
        return crossings;
    }

    private float LandDepth(int x, int y)
    {
        if (LandDepthForTests != null) return LandDepthForTests(x, y);
        if (_map == null) return float.NaN;
        for (var obj = _map.GetTile(x, y, false); obj != null; obj = obj.TNext)
            if (obj is Land land && !land.IsDestroyed)
                return land.CalculateDepthZ() + .5f;
        return float.NaN;
    }

    internal void Query(Rectangle bounds, out ReadOnlySpan<EffectOrderPiece> strips, out ReadOnlySpan<EffectOrderPiece> scenery)
    {
        if (_queryGeneration != Generation || _queryStripCount != _stripCount || _querySceneryCount != _sceneryCount)
        {
            _orderQuery.Build(Strips, Scenery);
            _queryGeneration = Generation;
            _queryStripCount = _stripCount;
            _querySceneryCount = _sceneryCount;
        }
        _orderQuery.Select(bounds, Strips, Scenery);
        strips = _orderQuery.Strips;
        scenery = _orderQuery.Scenery;
    }

    internal ReadOnlySpan<EffectOrderPiece> OwnerPieces(int owner) => _orderQuery.OwnerPieces(owner, Strips);

    private bool Boundary(float depth)
    {
        if (_boundaryGeneration != Generation || _boundaryCount != _stripCount)
        {
            if (_boundaryDepths.Length < _stripCount)
                Array.Resize(ref _boundaryDepths, Math.Max(_stripCount, Math.Max(64, _boundaryDepths.Length * 2)));
            for (int i = 0; i < _stripCount; i++) _boundaryDepths[i] = MathF.Round(_strips[i].Depth * 100);
            Array.Sort(_boundaryDepths, 0, _stripCount);
            _boundaryGeneration = Generation;
            _boundaryCount = _stripCount;
        }
        float rounded = MathF.Round(depth * 100);
        if (!float.IsFinite(rounded)) return false;
        int index = Array.BinarySearch(_boundaryDepths, 0, _stripCount, rounded);
        if (index >= 0) return true;
        index = ~index;
        return index < _stripCount && MathF.Abs(rounded - _boundaryDepths[index]) <= 1
            || index > 0 && MathF.Abs(rounded - _boundaryDepths[index - 1]) <= 1;
    }

    internal void CollectScenerySprites(ReadOnlySpan<DynamicSprite> sprites, SpriteEntry[] art, AnimFrameEntry[] frames)
    {
        foreach (ref readonly var s in sprites)
        {
            if (s.Hue.Z <= 0 || (int)s.Hue.Y == ShaderHueTranslator.SHADER_SHADOW || !Boundary(s.Depth)) continue;
            SpriteEntry sp;
            int x = s.X, y = s.Y, height;
            if (s.Kind == DynamicSpriteKind.Animation)
            {
                if (frames == null || s.Id >= frames.Length || s.SrcH <= 0) continue;
                sp = frames[s.Id].Sprite;
                if (s.SrcW > 0)
                {
                    var bounds = RenderProfileGeometry.VisibleBounds(in sp, s.X, s.Y - s.SrcY, s.Flipped, s.SrcX, s.SrcY, s.SrcW, s.SrcH);
                    if (!bounds.IsEmpty)
                        Add(ref _scenery, ref _sceneryCount, new EffectOrderPiece(bounds, s.Depth, s.ObjX, s.Rank, 0, 0));
                    continue;
                }
                height = s.SrcH;
            }
            else
            {
                bool missing = (s.Flags & DynamicSpriteFlags.MissingArt) != 0;
                uint index = missing ? 0 : s.Id + 0x4000;
                if (index >= art.Length) continue;
                sp = art[index];
                height = sp.OrigH;
                if (missing)
                {
                    x -= (sp.OrigW >> 1) - 22;
                    y -= sp.OrigH - 44;
                }
            }
            if (!sp.Present || sp.OrigW == 0 || height <= 0) continue;
            Add(ref _scenery, ref _sceneryCount, new EffectOrderPiece(new Rectangle(x, y, sp.OrigW, height), s.Depth, s.ObjX, s.Rank, 0, 0));
        }
    }

    internal static bool MultiDraw(Multi multi, ref int x, ref int y, ref float depth)
    {
        if (multi.IgnoredInRender) return false;
        multi.DrawPosition(ref x, ref y);
        if ((multi.State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT) != 0) depth -= .01f;
        depth += .5f;
        return true;
    }

    internal static Rectangle LandBounds(int x, int y, int z, bool stretched, in UltimaBatcher2D.YOffsets offsets)
    {
        // Flat water also has a copy scaled by at most 1.2 about the top-left.
        if (!stretched) return new Rectangle(x, y, 54, 54);
        int min = Math.Min(Math.Min(offsets.Top, offsets.Right), Math.Min(offsets.Left, offsets.Bottom));
        int max = Math.Max(Math.Max(offsets.Top, offsets.Right), Math.Max(offsets.Left, offsets.Bottom));
        // DrawStretchedLand cancels the tile Z in its anchor; corner offsets contain absolute Z.
        return new Rectangle(x, y + z * 4 - max, 44, 44 + max - min);
    }

    internal static Rectangle StaticBounds(int x, int y, int width, int height, bool wet) =>
        // Animated water adds a copy scaled about this same untrimmed top-left.
        new Rectangle(x - ((width >> 1) - 22), y - (height - 44),
            wet ? (int)Math.Ceiling(width * 1.2) : width, wet ? (int)Math.Ceiling(height * 1.15) : height);
}
