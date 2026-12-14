// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Utility.Logging;
using ClassicUO.Ecs;
using ClassicUO.Game.Map;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Pack;
using Uo.Render;
using Uo.Buffers;

namespace ClassicUO.Game
{
    /// <summary>
    /// W5: what one mobile's <see cref="MobileAnimationSystem"/> selection and
    /// <see cref="MobileSpriteExtract"/> emission produced, reused while their inputs stay the same. Most mobiles change
    /// animation frame every 80–100 ms, so at hundreds of frames per second nearly every frame repeats the last one.
    /// <list type="bullet">
    /// <item><b>Selection</b> is a function of the sampled state (<see cref="SelectKey"/>): flags, body, server action,
    /// facing, frame, the equipment version and, for the seat lookup, the tile (position, the chunk's content version,
    /// the season). Not reused while the mobile has steps queued (the walk test reads the step) or when the selection
    /// rolled a random action.</item>
    /// <item><b>Instances</b> additionally depend on alpha, override hue, body hue and the pack. They are stored relative
    /// to the mobile's draw origin with the recipe of their depth, so the camera, the walking offset, the base depth and
    /// the tile x are applied again each frame exactly as <see cref="MobileSpriteExtract"/> computes them.</item>
    /// </list>
    /// </summary>
    internal sealed class MobileFrameCache
    {
        public struct SelectKey : IEquatable<SelectKey>
        {
            public AnimStateFlags Flags;
            public uint NextFrameTime;
            public uint TileVersion;
            public uint EquipVersion;
            public ushort Body, Graphic, X, Y;
            public byte ServerGroup, Facing, Frame, Season;
            public sbyte Z;
            // wet_surface_depth (Scenes.WetSurfaceDepth.KeySubmerged): the strips' depths the recorded draws carry
            public bool Submerged;
            public Chunk Tile;
            // mobile_wall_order (Scenes.MobileWallOrder.Resolve): the version of the scan whose walls cap the recorded strips'
            // depths (0: none)
            public uint WallVersion;
            public object MetadataIdentity;
            public bool RenderMetadataEnabled;

            public bool Equals(SelectKey o) =>
                ReferenceEquals(MetadataIdentity, o.MetadataIdentity) && RenderMetadataEnabled == o.RenderMetadataEnabled &&
                Submerged == o.Submerged && WallVersion == o.WallVersion && Flags == o.Flags && NextFrameTime == o.NextFrameTime && TileVersion == o.TileVersion && Body == o.Body && Graphic == o.Graphic &&
                EquipVersion == o.EquipVersion && X == o.X && Y == o.Y && ServerGroup == o.ServerGroup && Facing == o.Facing && Frame == o.Frame &&
                Season == o.Season && Z == o.Z && ReferenceEquals(Tile, o.Tile);

            public override bool Equals(object obj) => obj is SelectKey k && Equals(k);

            public override int GetHashCode() => (int)(NextFrameTime ^ (uint)Flags ^ ((uint)X << 16 | Y));
        }

        // wet_surface_depth: the last tile scan (Scenes.WetSurfaceDepth.KeySubmerged), by position and tile content, and the
        // key-mode rule's result for this frame's selection (MobileSpriteExtract's strips)
        public bool WetValid, WetUnder;
        public ushort WetX, WetY;
        public sbyte WetZ;
        public int WetSurfaceZ;
        public uint WetVersion;
        public Chunk WetChunk;
        public bool Submerged;

        // mobile_wall_order: this frame's scan (Scenes.MobileWallOrder.Resolve; its version is part of the select key) and the
        // inputs it was made from; MobileSpriteExtract caps the strips with it
        public Scenes.MobileWallOrder.Scan Wall = Scenes.MobileWallOrder.Scan.Empty;
        // boxed on the first scan: with mobile_wall_order off (the default) a cache does not carry the ~184-byte inputs
        private StrongBox<Scenes.MobileWallOrder.ScanCache> _wallCache;
        public ref Scenes.MobileWallOrder.ScanCache WallCache => ref (_wallCache ??= new StrongBox<Scenes.MobileWallOrder.ScanCache>()).Value;
        public bool HasWallCache => _wallCache != null;

        // selection
        public bool SelectValid;
        public SelectKey Key;
        public AnimationState Selected;
        public uint SelectGen;

        // emission
        public bool EmitValid;
        public uint EmitSelectGen;
        public byte Alpha;
        public ushort OverrideHue, BodyHue;
        public PackSet Pack;
        // clip-2: recorded with depth_model on (the instances carry the composite anchor, SpriteInstance.GeoMobile)
        public bool Geo;
        // mobile_strip_order: recorded with the near rows split (MobileStripOrder)
        public bool Strip;
        public bool ShadowSourceParity;
        public bool ExplicitTieOrder;
        public object EmitPoseOwner, LegacyPoseOwner;
        // the look picking reads (ActivatePosePick): Legacy's when set, else the Gpu one; only StorePosePick changes a look
        // and it activates it right after, so selecting the look reads what a copy taken at activation would hold
        private bool _posePickLegacy;
        private ref PosePickLook PresentedPick => ref (_posePickLegacy ? ref LegacyPosePick : ref EmitPosePick);
        // an invalid look (never stored, or Reset) shows no records, not the rented array it keeps for the next store
        public DynamicSprite[] PosePickRecords => PresentedPick.Valid ? PresentedPick.Records ?? Array.Empty<DynamicSprite>() : Array.Empty<DynamicSprite>();
        public object PosePickOwner => PresentedPick.Owner;
        public int PosePickCount => PresentedPick.Count;
        public bool PosePickValid => PresentedPick.Valid;
        public bool PosePickAuthored => PresentedPick.Authored;
        internal ref readonly PoseAnchorPoints PresentedAnchors => ref PresentedPick.Anchors;
        internal int ChairGraphic = -1;
        // HasFacts describes the recorded look with poses enabled; Authored describes what was actually drawn.
        public bool EmitPoseHasFacts, LegacyPoseHasFacts, EmitPoseAuthored, LegacyPoseAuthored;
        public PosePickLook EmitPosePick, LegacyPosePick;

        public struct PosePickLook
        {
            public DynamicSprite[] Records;
            public object Owner;
            public int Count;
            public bool Valid, Authored;
            internal PoseAnchorPoints Anchors;

            public void Reset()
            {
                Owner = null;
                Count = 0;
                Valid = Authored = false;
                Anchors = default;
            }

            public void Release()
            {
                if (Records != null) BufferPool.ReturnShared(Records);
                Records = null;
                Reset();
            }
        }

        // Picking follows the backend that actually drew, including replay of an older held look.
        public void ActivatePosePick(bool legacy)
        {
#if CUO_DEVTOOLS
            if (ClassicUO.Utility.ReplayClockSource.Active)
                ReplayPresentedLook = legacy ? ReplayLegacyLook : ReplayEmitLook;
#endif
            _posePickLegacy = legacy;
        }
        public Entry[] Entries = new Entry[8];
        public int Count;

        /// <summary>The look hold: Time.Ticks of the first frame that kept drawing the recorded look because the
        /// new one was not loaded (0: not holding; LookPrefetch.HoldMaxMs bounds it).</summary>
        public uint HoldSince;

        /// <summary>The look hold: the hold that started at <see cref="HoldSince"/> reached
        /// LookPrefetch.HoldMaxMs (the new look draws as far as it is loaded until it completes).</summary>
        public bool HoldCapped;

        /// <summary>asset_prefetch_on_packet: the mobile was drawn with its whole look loaded at least once (no first-sight
        /// wait after that).</summary>
        public bool EverComplete;

        /// <summary>asset_prefetch_on_packet: Time.Ticks of the first frame the mobile would have been drawn with layers
        /// missing and no complete look before (0: none); it is drawn as nothing until its look is loaded, at most
        /// LookPrefetch.FirstSightMaxMs, then as far as it is loaded (<see cref="FirstSightCapped"/>).</summary>
        public uint FirstSightSince;

        public bool FirstSightCapped;

        /// <summary>CUO_LOOK_PREFETCH_CHECK: the Gpu recording was made with animation pages missing (1: a complete look
        /// existed before; 2: first sight); 0 once they are all resident.</summary>
        public byte EmitIncomplete;
#if CUO_DEVTOOLS
        // the replay look identities, boxed on the first write while a replay runs (ReplayClockSource.Active): live play
        // leaves them default, so a cache does not carry their 96 bytes
        private sealed class ReplayLooks
        {
            public Replay.ReplayHash Emit, Legacy, Presented;
        }

        private ReplayLooks _replayLooks;

        private ReplayLooks ReplayLooksFor(in Replay.ReplayHash value) =>
            _replayLooks ?? (value == default ? null : _replayLooks = new ReplayLooks());

        internal Replay.ReplayHash ReplayEmitLook
        {
            get => _replayLooks?.Emit ?? default;
            set { var r = ReplayLooksFor(value); if (r != null) r.Emit = value; }
        }

        internal Replay.ReplayHash ReplayLegacyLook
        {
            get => _replayLooks?.Legacy ?? default;
            set { var r = ReplayLooksFor(value); if (r != null) r.Legacy = value; }
        }

        internal Replay.ReplayHash ReplayPresentedLook
        {
            get => _replayLooks?.Presented ?? default;
            set { var r = ReplayLooksFor(value); if (r != null) r.Presented = value; }
        }
#endif

#if CUO_DEVTOOLS
        /// <summary>CUO_LOOK_PREFETCH_CHECK: the frame (LookPrefetch.DrawSeq) of this mobile's last draw, and whether that
        /// draw drew its whole look (no layer missing, not held, not waiting for first sight): the checker's completeness
        /// test, so it agrees with the draw (p4/p5: recomputing the look counted covered layers and other groups).</summary>
        public uint CheckDrawSeq;
        public bool CheckDrawComplete;

        /// <summary>CUO_LOOK_PREFETCH_CHECK: that draw replayed the previous look (a look hold).</summary>
        public bool CheckDrawHeld;
#endif

        /// <summary>An instance relative to the draw origin; depth = Kind == 0 ? baseDepth : (baseDepth + 1f) + Add, as
        /// MobileSpriteExtract writes it.</summary>
        public struct Entry
        {
            public SpriteInstance Instance;
            public float Add;
            public byte Kind;
        }

        /// <summary>E5: the last replay of <see cref="Entries"/> in absolute (buffer) coordinates, valid for the tag below
        /// (see MobileSpriteExtract.Replay). Reset whenever the entries are re-recorded.</summary>
        public SpriteInstance[] Abs = Array.Empty<SpriteInstance>();
        public bool AbsValid;
        public int AbsDx, AbsDy, AbsObjX;
        public float AbsDepth;

        public Rectangle FrameInfo;
        // sized on the first recorded light (MobileSpriteExtract): most mobiles carry none
        public MobileSpriteExtract.LightRequest[] Lights = Array.Empty<MobileSpriteExtract.LightRequest>();
        public int LightCount;

        /// <summary>
        /// The Legacy sink (LegacySpriteSink): the Legacy batcher calls the last select resolved to, relative to the draw
        /// origin (position + walking offset), with the recipe of their depth, plus FrameInfo and the lights. Recorded only
        /// when the selection is cacheable, the mobile is not seated and every layer and record had its atlas texture (the
        /// atlas only gains textures, except that anim_atlas_lru frees pages and bumps Animations.AtlasEpoch, which this
        /// recording keeps in <see cref="LegacyAtlasEpoch"/>). Replayed while the selection
        /// (<see cref="SelectGen"/>), alpha, override hue, body hue and the sprite source are the same.
        /// </summary>
        public bool LegacyValid;
        public uint LegacySelectGen;
        // anim_atlas_lru: Animations.AtlasEpoch when recorded; a freed atlas page makes every recording stale
        public int LegacyAtlasEpoch;
        public byte LegacyAlpha;
        public ushort LegacyOverrideHue, LegacyBodyHue;
        public ILegacySpriteSource LegacySource;
        public LegacyEntry[] LegacyEntries = Array.Empty<LegacyEntry>();
        public int LegacyCount;
        public Rectangle LegacyFrameInfo;
        public MobileSpriteExtract.LightRequest[] LegacyLights = Array.Empty<MobileSpriteExtract.LightRequest>();
        public int LegacyLightCount;

        /// <summary>One Legacy batcher call (a shadow or strip draw: seated mobiles are not recorded), about 56 bytes; at
        /// replay its position is (origin + X, origin + Y) and its depth MobileSpriteExtract.DepthOf(baseDepth, Kind, Add).</summary>
        public struct LegacyEntry
        {
            public Texture2D Texture;
            public Rectangle Source;
            // Null preserves the frozen absent-profile rectangle; empty means a transparent authored slice.
            public Rectangle? PoseOrderBounds;
            public Vector3 Hue;
            public int X, Y;
            public float Add;
            public byte Kind;
            public bool Flip;
            public SpriteCaptureMode Mode;
        }

        // sized to the record count (rounded up to 4): one array per drawn mobile, grown only when its layers grow
        public void EnsureLegacyCapacity(int n)
        {
            if (LegacyEntries.Length < n)
            {
                Array.Resize(ref LegacyEntries, (n + 3) & ~3);
            }
        }

        public void EnsureCapacity(int n)
        {
            if (Entries.Length < n)
            {
                Array.Resize(ref Entries, Math.Max(n, Entries.Length * 2));
            }
        }

        // A mobile leaving range returns its cache (Mobile.Destroy) and the next mobile coming into range takes it, with the
        // arrays it grew to, instead of a new cache and its arrays per mobile (~0.3-0.5 MB per 15 s of walking through a crowd).
        // Up to 512 kept: 32 overflowed in busy scenes (prog1201 C10) and big shards show ~500 mobiles on screen, so the pool
        // covers a leave-500/enter-500 swing. Backing arrays keep their grown capacities.
        public const int PoolMax = 512;
        private static System.Collections.Generic.Stack<MobileFrameCache> _pool = new System.Collections.Generic.Stack<MobileFrameCache>();

        /// <summary>Stats line ([objpools]): caches pooled now, rents that allocated, returns left out (pool full).</summary>
        public static int PoolCount => _pool.Count;
        // Partial owned-memory estimate: array headers/aligned payloads, excluding cache objects, pool storage and other graphs.
        internal static long EstimatedRetainedArrayBytes
        {
            get
            {
                lock (_pool)
                {
                    long bytes = 0;
                    foreach (var cache in _pool)
                    {
                        bytes += ArrayBytes(cache.Entries) + ArrayBytes(cache.Lights) + ArrayBytes(cache.Abs) +
                            ArrayBytes(cache.LegacyEntries) + ArrayBytes(cache.LegacyLights) +
                            ArrayBytes(cache.EmitPosePick.Records) + ArrayBytes(cache.LegacyPosePick.Records);
                    }

                    return bytes;
                }
            }
        }

        private static long ArrayBytes<T>(T[] array) => array == null || array.Length == 0 ? 0 :
            (24L + (long)Unsafe.SizeOf<T>() * array.Length + 7) & ~7L;

        internal static void LogRetention() => Log.Trace($"[mobile-frame-cache] retained {PoolCount}/{PoolMax}, estimated retained backing arrays {EstimatedRetainedArrayBytes} bytes (excludes cache objects, pool storage and other graphs)");
        public static long PoolMisses, PoolDropped;

        internal static MobileFrameCache Rent()
        {
            MobileFrameCache c = null;

            lock (_pool)
            {
                if (_pool.Count != 0)
                {
                    c = _pool.Pop();
                }
            }

            if (c == null)
            {
                c = new MobileFrameCache();
                PoolMisses++;
            }
#if CUO_DEVTOOLS
            c.InPool = false;
#endif
            return c;
        }

#if CUO_DEVTOOLS
        // CUO_DEVTOOLS guards for the pool: a cache returned while already pooled, and a cache read for a mobile other than
        // the one that rented it. Both are counted in the [mobile-cache-check] summary.
        public bool InPool;
        public uint OwnerSerial;
        public static long DoubleReturns, OwnerMismatches;

        internal void CheckOwner(uint serial)
        {
            if (OwnerSerial == 0)
            {
                OwnerSerial = serial;
            }
            else if ((OwnerSerial & 0x7FFFFFFF) != (serial & 0x7FFFFFFF))
            {
                // The death packet re-keys a dying mobile to serial | 0x80000000 (WorldWriter.RekeyDeadMobile): same
                // Mobile, same cache, not a mismatch.
                OwnerMismatches++;
                ClassicUO.Utility.Logging.Log.Warn($"[mobile-cache-check] frame cache of 0x{OwnerSerial:X8} used by 0x{serial:X8}");
                OwnerSerial = serial;
            }
        }
#endif

        internal static bool Return(MobileFrameCache cache)
        {
#if CUO_DEVTOOLS
            if (cache.InPool)
            {
                DoubleReturns++;
                ClassicUO.Utility.Logging.Log.Warn("[mobile-cache-check] frame cache returned while already in the pool");
                return false;
            }
#endif

            cache.Reset();

            lock (_pool)
            {
                if (_pool.Count < PoolMax)
                {
#if CUO_DEVTOOLS
                    cache.InPool = true;
#endif
                    _pool.Push(cache);

                    return true;
                }
            }

            Drop(cache);
            return false;
        }

        private static void Drop(MobileFrameCache cache)
        {
            PoolDropped++;
            cache.EmitPosePick.Release();
            cache.LegacyPosePick.Release();
        }

        // What a rented cache must look like: nothing valid, nothing counted, no references to the previous mobile.
        internal void Reset()
        {
#if CUO_DEVTOOLS
            OwnerSerial = 0;
#endif
            Invalidate();
            Count = 0;
            LightCount = 0;
            LegacyCount = 0;
            LegacyLightCount = 0;
            HoldSince = 0;
            EmitIncomplete = 0;
#if CUO_DEVTOOLS
            CheckDrawSeq = 0;
            CheckDrawComplete = false;
            if (ClassicUO.Utility.ReplayClockSource.Active)
            {
                HoldCapped = EverComplete = FirstSightCapped = false;
                FirstSightSince = 0;
                CheckDrawHeld = false;
                ReplayEmitLook = ReplayLegacyLook = ReplayPresentedLook = default;
            }
#endif
            Pack = null;
            EmitPoseOwner = LegacyPoseOwner = null;
            _posePickLegacy = false;
            ChairGraphic = -1;
            EmitPoseHasFacts = LegacyPoseHasFacts = EmitPoseAuthored = LegacyPoseAuthored = false;
            EmitPosePick.Reset();
            LegacyPosePick.Reset();
            LegacySource = null;
            Key = default;
            Selected = default;
            WetChunk = null;
            Submerged = false;
            Scenes.MobileWallOrder.Forget(this);
            Array.Clear(LegacyEntries);
        }

        public void Invalidate()
        {
            SelectValid = false;
            WetValid = false;
            EmitValid = false;
            AbsValid = false;
            LegacyValid = false;
        }

        // hit counters for FrameStats / the check log
        public static long SelectHits, SelectMisses, EmitHits, EmitMisses, LegacyHits, LegacyMisses;
    }
}
