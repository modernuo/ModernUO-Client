// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Collections.Generic;
using ClassicUO.Ecs;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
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
    private MobileSpriteExtract _extract;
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
        Gpu = gpu;
        CameraKey = cameraKey;
        Generation++;
        Current = this;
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

    internal void AddMobile(Mobile mobile, float depth, GpuWorldRenderer gpuRenderer)
    {
        foreach (var seen in Mobiles) if (ReferenceEquals(seen, mobile)) return;
        if (mobile.IsDestroyed || !mobile.AllowedToDraw || !MobileEntityLookup.TryGet(mobile, out var entity)) return;
        var data = EcsRead.Row(entity);
        bool dirty = MobileAnimationSystem.TakeDirty(entity, in data);
        if (dirty) data = EcsRead.Row(entity);
        mobile.World.Ecs.Animation.UpdateInPlace(mobile.World, mobile, entity, in data, dirty,
            ref data.Get<AnimationState>(), ref data.Get<MobileRenderState>());
        var anims = Client.Game.UO.FileManager.Animations;
        Add(ref _mobiles, ref _mobileCount, mobile);
        if (gpuRenderer != null)
        {
            gpuRenderer.CollectMobileOrder(mobile, entity, in data, depth, this);
            return;
        }
        _extract ??= new MobileSpriteExtract(anims);
        var replay = _extract.SelectOrder(entity, in data, mobile.RealScreenPosition.X, mobile.RealScreenPosition.Y, depth, mobile.FrameCache,
            ClientLegacySpriteSource.Instance);
        if (!replay.IsEmpty)
        {
            ref readonly var rs = ref data.Get<MobileRenderState>();
            CollectLegacy(replay, mobile.RealScreenPosition.X + rs.OffsetX, mobile.RealScreenPosition.Y + rs.OffsetY,
                unchecked((int)mobile.Serial), mobile.X, depth);
        }
        else Collect(_extract.Selected, anims.PackFrames, unchecked((int)mobile.Serial), depth + 1f);
    }

    internal void CollectLegacy(ReadOnlySpan<MobileFrameCache.LegacyEntry> entries, int x, int y, int owner, int tileX, float depth)
    {
        foreach (ref readonly var entry in entries)
        {
            if (entry.Mode == SpriteCaptureMode.Shadow || entry.Hue.Z <= 0) continue;
            Add(ref _strips, ref _stripCount, new EffectOrderPiece(new Rectangle(x + entry.X, y + entry.Y, entry.Source.Width, entry.Source.Height),
                MobileSpriteExtract.DepthOf(depth, entry.Kind, entry.Add), tileX, 7, owner, depth + 1));
        }
    }

    internal void CollectGpu(ReadOnlySpan<SpriteInstance> instances, int offX, int offY, int owner, int tileX, float anchor)
    {
        foreach (ref readonly var entry in instances)
        {
            if (entry.Mode == HueMode.Shadow) continue;
            float depth = (MathF.Round(anchor * 100) + unchecked((int)(entry.Depth >> 7) - (int)(EffectMobileOrder.Key(anchor, tileX, 7) >> 7))) / 100f;
            Add(ref _strips, ref _stripCount, new EffectOrderPiece(new Rectangle(entry.X - offX, entry.Y - offY, entry.Width, entry.Height), depth, tileX, 7, owner, anchor));
        }
    }

    internal void Collect(ReadOnlySpan<DynamicSprite> sprites, AnimFrameEntry[] frames, int owner, float anchor)
    {
        foreach (ref readonly var s in sprites)
        {
            if ((int)s.Hue.Y == ShaderHueTranslator.SHADER_SHADOW || s.Hue.Z <= 0 || s.Id >= frames.Length) continue;
            ref readonly var sp = ref frames[s.Id].Sprite;
            if (!sp.Present) continue;
            int y0 = Math.Max(s.SrcY, sp.TrimY), y1 = Math.Min(s.SrcY + s.SrcH, sp.TrimY + sp.H);
            int x0 = Math.Max(0, (int)sp.TrimX), x1 = Math.Min(sp.OrigW, sp.TrimX + sp.W);
            if (x1 <= x0 || y1 <= y0) continue;
            var rect = new Rectangle(s.X + (s.Flipped ? sp.OrigW - x1 : x0), s.Y + y0 - s.SrcY, x1 - x0, y1 - y0);
            Add(ref _strips, ref _stripCount, new EffectOrderPiece(rect, s.Depth, s.ObjX, s.Rank, owner, anchor));
        }
    }

    internal void CollectScenery(List<Chunk> chunks, sbyte maxZ, int offX, int offY)
    {
        var art = Client.Game.UO.FileManager.Arts.PackSpriteEntries;
        foreach (var chunk in chunks)
        for (int cell = 0; cell < 64; cell++)
        for (var obj = TileWalk.Begin(chunk, cell, out var walk); obj != null; obj = walk.Next())
        {
            if (obj is Mobile or GameEffect || obj.IsDestroyed || !obj.AllowedToDraw || obj.Z > maxZ) continue;
            float sceneryDepth = obj.CalculateDepthZ() + .5f;
            bool boundary = false;
            foreach (ref readonly var strip in Strips)
                if (MathF.Abs(MathF.Round(sceneryDepth * 100) - MathF.Round(strip.Depth * 100)) <= 1) { boundary = true; break; }
            if (!boundary) continue;
            int px = (obj.X - obj.Y) * 22 - offX - 22;
            int py = (obj.X + obj.Y) * 22 - obj.Z * 4 - offY - 22;
            Rectangle bounds;
            if (obj is Item)
            {
                // Corpses use animation geometry and stack art can change the footprint. Unknown
                // item coverage at a boundary blocks conservatively rather than crossing it.
                bounds = new Rectangle(-1_000_000, -1_000_000, 2_000_000, 2_000_000);
            }
            else if (obj is Land land)
            {
                // Include the whole stretched quad, conservatively, rather than only its diamond pixels.
                int min = Math.Min(Math.Min(land.YOffsets.Top, land.YOffsets.Right), Math.Min(land.YOffsets.Left, land.YOffsets.Bottom));
                int max = Math.Max(Math.Max(land.YOffsets.Top, land.YOffsets.Right), Math.Max(land.YOffsets.Left, land.YOffsets.Bottom));
                bounds = new Rectangle(px, py - Math.Abs(min) - 44, 44, 88 + Math.Abs(min) + Math.Abs(max));
            }
            else
            {
                ushort drawn = obj is Static ? Static.DrawnGraphic(obj.Graphic, ClassicUO.Game.Data.StaticFilters.IsTree(obj.Graphic, out _)) : obj.Graphic;
                drawn = (ushort)(drawn + Client.Game.UO.FileManager.Arts.GetEntry(drawn + 0x4000).AnimOffset);
                uint graphic = (uint)drawn + 0x4000;
                if (graphic >= art.Length) continue;
                ref readonly var sp = ref art[graphic];
                if (!sp.Present || sp.OrigW == 0) continue;
                bounds = new Rectangle(px - ((sp.OrigW >> 1) - 22), py - (sp.OrigH - 44), sp.OrigW, sp.OrigH);
            }
            // Baked equal-priority ranks depend on tile insertion. Keep all eight possibilities: a
            // conservative blocked move is preferable to crossing unseen scenery at a packed tie.
            for (int rank = 0; rank < (Gpu ? 8 : 1); rank++)
                Add(ref _scenery, ref _sceneryCount, new EffectOrderPiece(bounds, sceneryDepth, obj.X, rank, 0, 0));
        }
    }

    internal EffectOrderResult Apply(Rectangle bounds, float depth, int x) =>
        EffectMobileOrder.Resolve(bounds, depth, x, Strips, Scenery, EffectMobileOrder.On, Gpu, CameraKey);
}
