// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Pack;
using Uo.Render;

namespace ClassicUO.Game
{
    /// <summary>
    /// T7b part 3: one effect sprite as the select produces it: the art record (<see cref="DynamicSprite"/>, kind Art, rank 6,
    /// <see cref="DynamicSprite.Id"/> the effect's animation graphic as drawn: effects take no animated-art offset) plus what
    /// only effects have: the rotation, the blend mode, and which of the two effect draws it is.
    /// </summary>
    internal struct EffectSprite
    {
        public DynamicSprite Sprite;

        /// <summary>GameEffectView's angle to the target (radians); 0 for a drag effect.</summary>
        public float Rotation;

        public GraphicEffectBlendMode Blend;

        /// <summary>GameEffectView.Draw: View.DrawStaticRotated's rectangle draw, inside the blend state of
        /// <see cref="Blend"/>. False: DragEffect.Draw's View.DrawStatic (a plain position draw, no blend state set; the Gpu
        /// world still gives it the effect blend, as the capture does for every GameEffect).</summary>
        public bool Rotated;
        internal uint? OrderedKey;
    }

    /// <summary>
    /// T9 S8a: a lightning effect's sprite (LightningEffectView.Draw, deleted): one gump, the effect's animation graphic, drawn
    /// additively by the batcher in both worlds (the Gpu world's capture never mapped gumps, so it always went to FNA). The
    /// resolve (<see cref="ClassicUO.Game.Scenes.EffectSpriteSink.DrawLightning"/>) centres it horizontally on (X, Y) with its
    /// bottom at Y, from the gump's size.
    /// </summary>
    internal struct LightningSprite
    {
        public ushort Gump;
        public int X, Y;
        public Vector3 Hue;
        public float Depth;
    }

    /// <summary>
    /// T7b part 3: what the effect select reads. The effect's own state comes from its <see cref="EffectState"/> (graphic,
    /// animation graphic, hue, blend, position, offset, angle, kind); the scene's from the profile and the player; the draw
    /// permission from the object (IsDestroyed, AllowedToDraw, as the item input); the source object only for the depth and
    /// the light (GameEffectView's <c>SourceObject</c>: the object World holds for the live source).
    /// </summary>
    internal struct EffectSpriteInput
    {
        public byte Kind;
        public GraphicEffectBlendMode Blend;
        public ushort Graphic, AnimGraphic, Hue;

        /// <summary>The effect's tile x (the Gpu depth key's tie break).</summary>
        public ushort X;
        public ushort Y;
        public sbyte Z;

        public float OffsetX, OffsetY, OffsetZ, Angle;
        internal Vector2 VisualOffset;
        internal float ContactWeight;

        /// <summary>GameEffectView: not destroyed and allowed to draw; DragEffect and LightningEffectView: not destroyed.</summary>
        public bool Drawable;

        /// <summary>The tiledata flags of <see cref="Graphic"/> (not the animation graphic, as the views read them).</summary>
        public bool TilePartialHue, TileTranslucent, TileLight;

        /// <summary>The views' hue choice: NoColorObjectsOutOfRange and farther than the view range; else the dead player's
        /// gray.</summary>
        public bool OutOfRange, DeadGray;

        /// <summary>The live source object (null: a ground point or a gone source); its depth + 1 replaces the draw depth of a
        /// GameEffectView draw.</summary>
        public GameObject Source;

        public float SourceDepth;

        private int _lightningOwner;
        internal int OrderOwner => Kind == EffectState.KIND_LIGHTNING ? _lightningOwner
            : Kind != EffectState.KIND_DRAG && Source is Mobile { IsDestroyed: false } mobile
                ? unchecked((int)mobile.Serial) : 0;

        /// <summary>The effect's state and the scene into <paramref name="i"/>. False: the effect has no state (not yet
        /// registered, or destroyed): not drawn (T9 S8a; the views it went to drew nothing for such an effect either).</summary>
        public static bool Gather(GameEffect e, out EffectSpriteInput i)
        {
            i = default;

            if (Records.IsNull(e.EcsEntity) || e.IsDestroyed)
            {
                return false;
            }

            ref readonly EffectState s = ref Records.Get<EffectState>(e.EcsEntity);
            i.Kind = s.Kind;
            i.Blend = (GraphicEffectBlendMode)s.Blend;
            i.Graphic = s.Graphic;
            i.AnimGraphic = s.AnimGraphic;
            i.Hue = s.Hue;
            i.X = s.X;
            i.Y = s.Y;
            i.Z = s.Z;
            i.OffsetX = s.OffsetX;
            i.OffsetY = s.OffsetY;
            i.OffsetZ = s.OffsetZ;
            i.Angle = s.Angle;
            if (s.Kind == EffectState.KIND_MOVING) e.AnchorMotion.Apply(e, in s, ref i);
            i.Drawable = s.Kind == EffectState.KIND_DRAG || s.Kind == EffectState.KIND_LIGHTNING || e.AllowedToDraw;

            TileDataLoader tiles = Client.Game?.UO?.FileManager?.TileData;

            // lightning reads no tile flags (no partial hue, translucency or light in LightningEffectView)
            if (tiles != null && s.Kind != EffectState.KIND_LIGHTNING && s.Graphic < tiles.StaticData.Length)
            {
                ref StaticTiles data = ref tiles.StaticData[s.Graphic];
                i.TilePartialHue = data.IsPartialHue;
                i.TileTranslucent = data.IsTranslucent;
                i.TileLight = data.IsLight;
            }

            World world = e.World;
            Profile profile = ProfileManager.CurrentProfile;

            if (profile != null)
            {
                // GameObject.Distance from the state's position (an effect is never the player and has no steps)
                int distance = world.Player == null
                    ? ushort.MaxValue
                    : Math.Max(Math.Abs(s.X - world.RangeSize.X), Math.Abs(s.Y - world.RangeSize.Y));

                i.OutOfRange = profile.NoColorObjectsOutOfRange && distance > world.ClientViewRange;
                i.DeadGray = !i.OutOfRange && world.Player != null && world.Player.IsDead && profile.EnableBlackWhiteEffect;
            }

            // GameEffectView reads the source for its depth always, DragEffect only for a light, lightning never
            if (s.Kind != EffectState.KIND_LIGHTNING && (s.Kind != EffectState.KIND_DRAG || i.TileLight))
            {
                i.Source = e.SourceObject;

                if (i.Source != null && s.Kind != EffectState.KIND_DRAG)
                {
                    i.SourceDepth = i.Source.CalculateDepthZ() + 1f;
                }
            }

            // Lightning's gump keeps its ordinary depth/light inputs, but an active order frame
            // still needs its live attachment identity. Avoid another endpoint read while inactive.
            if (s.Kind == EffectState.KIND_LIGHTNING && EffectMobileFrame.Current != null
                && e.SourceObject is Mobile { IsDestroyed: false } mobile)
                i._lightningOwner = unchecked((int)mobile.Serial);

            return true;
        }
    }

    /// <summary>
    /// T7b part 3: the renderer-neutral select of an effect's sprite, from
    /// <see cref="EffectSpriteInput"/> and the pack's art table, reproducing GameEffectView.Draw (fixed, moving and explosion
    /// effects: the rotated art draw of the animation graphic, the effect hue, the source's depth, the blend mode, the light
    /// at the source), DragEffect.Draw, and LightningEffectView.Draw (<see cref="LightningSprite"/>, T9 S8a). Side effects
    /// kept: the art entry's draw offset (ArtEntry.Width/Height; art entries are shared with items and statics, whose picking
    /// reads them) and the light request (<see cref="Light"/>; the caller adds it for <see cref="EffectSpriteInput.Source"/>).
    /// Effects are not pickable (GameEffect.CheckMouseSelection), so nothing goes to SpritePickTable.
    /// The resolves: <see cref="GpuEffectResolve"/> (SpriteInstance, as GpuWorldRenderer's capture of the view) and
    /// <see cref="LegacySpriteResolve.ResolveEffect"/> (the view's batcher call).
    /// </summary>
    internal sealed class EffectSpriteExtract
    {
        // Effects follow world objects in Legacy and must accept equal-primary mobile ties.
        private const int RANK_EFFECT = 7;

        private readonly ArtLoader _artsOverride;
        private EffectSprite _sprite;
        private LightningSprite _lightning;
        internal EffectMobileFrame OrderFrame;

        public EffectSpriteExtract() { }

        /// <summary>Tests: the art loader the select reads instead of the client's.</summary>
        internal EffectSpriteExtract(ArtLoader arts)
        {
            _artsOverride = arts;
        }

        internal RenderFactResolver? ResolverForTests { get; set; }

        private ArtLoader Arts => _artsOverride ?? Client.Game.UO.FileManager.Arts;

        /// <summary>The last select produced a sprite (<see cref="Sprite"/>).</summary>
        public bool HasSprite { get; private set; }

        public ref readonly EffectSprite Sprite => ref _sprite;

        /// <summary>The last select was a lightning effect's (<see cref="Lightning"/>).</summary>
        public bool HasLightning { get; private set; }

        public ref readonly LightningSprite Lightning => ref _lightning;

        /// <summary>The art the effect draws has no pixels in the pack (a pack bug: the converter writes every effect graphic):
        /// nothing is drawn and nothing else of the select applies. The deleted view drew Arts.GetArt's placeholder.</summary>
        public bool MissingArt { get; private set; }

        /// <summary>The view would add a light at (LightX, LightY) for the source (GameScene.AddLight(source, source, …)).</summary>
        public bool Light { get; private set; }

        public int LightX { get; private set; }

        public int LightY { get; private set; }

        internal bool AuthoredLightPoint { get; private set; }

        /// <summary>The view's Draw for one effect at screen position (<paramref name="posX"/>, <paramref name="posY"/>) with the
        /// render list's <paramref name="depth"/>. False = not drawn (the view's result).</summary>
        public bool Select(in EffectSpriteInput i, int posX, int posY, float depth)
        {
            HasSprite = false;
            HasLightning = false;
            MissingArt = false;
            Light = false;
            AuthoredLightPoint = false;

            if (!i.Drawable)
            {
                return false;
            }

            ushort hue = i.OutOfRange ? (ushort)Constants.OUT_RANGE_COLOR : i.DeadGray ? (ushort)Constants.DEAD_RANGE_COLOR : i.Hue;

            if (i.Kind == EffectState.KIND_LIGHTNING)
            {
                // LightningEffectView.Draw: the gump at the render-list position with a plain hue, lights shader for hues
                // past the first row; no source depth, no light
                Vector3 lightningHue = ShaderHueTranslator.GetHueVector(hue, false, 1);
                lightningHue.Y = lightningHue.X > 1.0f ? ShaderHueTranslator.SHADER_LIGHTS : ShaderHueTranslator.SHADER_NONE;
                _lightning = new LightningSprite { Gump = i.AnimGraphic, X = posX, Y = posY, Hue = lightningHue, Depth = depth + 0.5f };
                if (OrderFrame != null)
                {
                    Client.Game.UO.FileManager.Gumps.TryGetSize(i.AnimGraphic, out int w, out int h);
                    var bounds = new Rectangle(posX - (w >> 1), posY - h, w, h);
                    // Lightning remains a batcher gump on both worlds, with the batcher's inclusive tie.
                    var result = OrderFrame.Resolve(bounds, _lightning.Depth, i.X,
                        EffectMobileOrder.On, false, i.OrderOwner, new Point(posX, posY), i.Y);
                    _lightning.Depth = result.Depth;
#if CUO_DEVTOOLS
                    ClassicUO.OrderDiagnostics.OrderInvariantCheck.Observe(OrderFrame, bounds, depth + .5f, result, in i, new Point(posX, posY), lightning: true);
#endif
                }
                HasLightning = true;

                return true;
            }

            if (i.Kind == EffectState.KIND_DRAG)
            {
                // DragEffect.Draw: View.DrawStatic at the offset position, plain hue, no source depth
                Art(i.AnimGraphic, posX - ((int)i.OffsetX + 22), posY - ((int)-i.OffsetY + 22), ShaderHueTranslator.GetHueVector(hue), depth, i.X,
                    0f, i.Blend, false, in i);

                if (!MissingArt && i.TileLight && i.Source != null)
                {
                    Light = true;
                    if (!AuthoredLightPoint)
                    {
                        LightX = posX + 22;
                        LightY = posY + 22;
                    }
                }

                return true;
            }

            if (i.AnimGraphic == 0xFFFF)
            {
                return false;
            }

            posX += (int)i.OffsetX + (int)MathF.Round(i.VisualOffset.X);
            posY += (int)(i.OffsetZ + i.OffsetY) + (int)MathF.Round(i.VisualOffset.Y);
            Vector3 hueVec = ShaderHueTranslator.GetHueVector(hue, i.TilePartialHue, i.TileTranslucent ? .5f : 1f, effect: true);

            if (i.Source != null)
            {
                depth = i.SourceDepth;
            }

            Art(i.AnimGraphic, posX, posY, hueVec, depth, i.X, i.Angle, i.Blend, true, in i);

            if (!MissingArt && i.TileLight && i.Source != null)
            {
                Light = true;
                if (!AuthoredLightPoint)
                {
                    LightX = posX + 22;
                    LightY = posY + 22;
                }
            }

            return true;
        }

        // View.DrawStaticRotated / View.DrawStatic: the art graphic (no animated-art offset) at (x, y) less the art entry's
        // draw offset, which the view stores on the entry
        private void Art(ushort graphic, int x, int y, Vector3 hue, float depth, ushort objX, float rotation, GraphicEffectBlendMode blend, bool rotated, in EffectSpriteInput input)
        {
            ArtLoader arts = Arts;
            uint idx = (uint)graphic + 0x4000;
            SpriteEntry[] sprites = arts.PackSpriteEntries;

            if (sprites == null || idx >= sprites.Length || sprites[idx].OrigW == 0 || sprites[idx].OrigH == 0)
            {
                MissingArt = true;

                return;
            }

            ref readonly SpriteEntry sp = ref sprites[idx];
            int ow = sp.OrigW, oh = sp.OrigH;
            ref ArtEntry index = ref arts.GetEntry(graphic + 0x4000);
            index.Width = (short)((ow >> 1) - 22);
            index.Height = (short)(oh - 44);

            var resolver = ResolverForTests ?? RenderFactResolver.Current;
            var facts = resolver.ResolveEffect(input.Graphic, graphic).Facts;
            bool authored = (facts.Fields & (StaticVisualFields.EffectOrigin | StaticVisualFields.EffectPivot | StaticVisualFields.ContactAlignment)) != 0;
            var top = authored ? RenderProfileGeometry.EffectTopLeft(new RenderPoint(x + 22, y + 22), ow, oh, rotation, in facts, input.ContactWeight, new RenderPoint(index.Width + 22, index.Height + 22))
                : new RenderPoint(x - index.Width, y - index.Height);
            AuthoredLightPoint = authored && facts.Has(StaticVisualFields.LightPoint);
            if (AuthoredLightPoint)
            {
                // Effect points are pixel centers in the same rotated quad as the authored origin/pivot/contact.
                float px = facts.LightPoint.X + .5f, py = facts.LightPoint.Y + .5f;
                float sin = MathF.Sin(rotation), cos = MathF.Cos(rotation);
                LightX = top.X + (int)MathF.Round(cos * px - sin * py - .5f);
                LightY = top.Y + (int)MathF.Round(sin * px + cos * py - .5f);
            }
#if CUO_DEVTOOLS
            global::ClassicUO.Rendering.Diagnostics.RenderEffectAnchorCheck.Effect(resolver.Enabled, input.Graphic, graphic, top, new RenderPoint(x + 22, y + 22), ow, oh, rotation, facts, input.ContactWeight, authored);
#endif
            _sprite = new EffectSprite
            {
                Sprite = new DynamicSprite
                {
                    Kind = DynamicSpriteKind.Art,
                    Rank = RANK_EFFECT,
                    Id = graphic,
                    X = top.X,
                    Y = top.Y,
                    SrcH = oh,
                    Hue = hue,
                    Depth = depth + 0.5f,
                    ObjX = objX
                },
                Rotation = rotation,
                Blend = blend,
                Rotated = rotated
            };

            HasSprite = true;
            if (OrderFrame != null)
            {
                var bounds = authored ? RenderProfileGeometry.EffectVisibleBounds(in sp, top, rotation)
                    : Bounds(_sprite.Sprite.X, _sprite.Sprite.Y, ow, oh, rotation);
                var anchor = new Point(x + 22, y + 22);
                var result = OrderFrame.Apply(bounds, _sprite.Sprite.Depth, objX, input.OrderOwner, anchor, input.Y);
                _sprite.Sprite.Depth = result.Depth;
                if (OrderFrame.Gpu && result.Ordered) _sprite.OrderedKey = result.Key;
#if CUO_DEVTOOLS
                ClassicUO.OrderDiagnostics.OrderInvariantCheck.Observe(OrderFrame, bounds, depth + .5f, result, in input, anchor);
#endif
            }
        }

        internal static Rectangle Bounds(int x, int y, int w, int h, float rotation)
        {
            float sn = MathF.Sin(rotation), cs = MathF.Cos(rotation);
            float ax = cs * w, ay = sn * w, bx = -sn * h, by = cs * h;
            int left = (int)MathF.Floor(Math.Min(Math.Min(0, ax), Math.Min(bx, ax + bx)));
            int top = (int)MathF.Floor(Math.Min(Math.Min(0, ay), Math.Min(by, ay + by)));
            int right = (int)MathF.Ceiling(Math.Max(Math.Max(0, ax), Math.Max(bx, ax + bx)));
            int bottom = (int)MathF.Ceiling(Math.Max(Math.Max(0, ay), Math.Max(by, ay + by)));
            return new Rectangle(x + left, y + top, right - left, bottom - top);
        }
    }

    /// <summary>T7b part 3: the Gpu half of the effect extract: an <see cref="EffectSprite"/> to the <see cref="SpriteInstance"/>
    /// GpuWorldRenderer.Emit produces for the view's draw (art rect, trimmed; rotated about the untrimmed top-left; the blend
    /// as GpuWorldRenderer.BlendOf maps it).</summary>
    internal static class GpuEffectResolve
    {
        public static void Resolve(in GpuSpriteTables t, in EffectSprite e, int offsetX, int offsetY, ref SpriteInstance[] buffer, ref int count)
        {
            ref readonly DynamicSprite s = ref e.Sprite;
            uint idx = s.Id + 0x4000;

            if (t.Sprites == null || idx >= t.Sprites.Length)
            {
                return;
            }

            ref readonly SpriteEntry sp = ref t.Sprites[idx];
            Vector3 hue = s.Hue;
            bool cot = hue.Z > 1f;
            float alpha = cot ? hue.Z - 1f : hue.Z;

            if (alpha <= 0f || !sp.Present)
            {
                return;
            }

            if (!GpuSpriteResolve.HueBits(in t, hue, out uint flags, out uint hueRow, out HueMode hueMode))
            {
                return;
            }

            // the art rect is the whole untrimmed sprite: GpuWorldRenderer.Emit's clip to the trimmed rect
            int ix0 = Math.Max(0, (int)sp.TrimX), iy0 = Math.Max(0, (int)sp.TrimY);
            int ix1 = Math.Min(sp.OrigW, sp.TrimX + sp.W), iy1 = Math.Min(sp.OrigH, sp.TrimY + sp.H);

            if (ix1 <= ix0 || iy1 <= iy0)
            {
                return;
            }

            int px = s.X + offsetX, py = s.Y + offsetY;
            float rotation = e.Rotation;
            var trim = RenderProfileGeometry.EffectTrimTopLeft(in sp, new RenderPoint(px, py), rotation);
            int x = trim.X, y = trim.Y;

            if (count >= buffer.Length)
            {
                Array.Resize(ref buffer, buffer.Length * 2);
            }

            ref SpriteInstance inst = ref buffer[count++];
            inst.X = x;
            inst.Y = y;
            inst.Whf = SpriteInstance.PackWhf(ix1 - ix0, iy1 - iy0, flags);
            inst.Uv = (uint)(sp.X + (ix0 - sp.TrimX)) | ((uint)(sp.Y + (iy0 - sp.TrimY)) << 16);
            inst.PageHue = (uint)sp.Page | (hueRow << 16);
            inst.Depth = e.OrderedKey ?? ClassicUO.Game.Scenes.GpuDepthKey.FromD((int)MathF.Round(s.Depth * 100f) - 50, s.ObjX, s.Rank);
            inst.Light = 0;
            inst.Corners = e.OrderedKey.HasValue ? SpriteInstance.EffectOrderedDepth : 0;
            inst.Mode = hueMode;

            if (cot)
            {
                inst.SetLightBits(SpriteInstance.LightCot);
            }

            InstanceBlend blend = GpuWorldRenderer.BlendOf(e.Blend);

            if (blend != InstanceBlend.Normal)
            {
                inst.Blend = blend;
            }

            if (rotation != 0f)
            {
                inst.SetRotation(rotation);
            }

            if (alpha < 1f)
            {
                inst.Alpha = (byte)Math.Clamp((int)(alpha * 255f + 0.5f), 1, 254);
            }
        }
    }
}
