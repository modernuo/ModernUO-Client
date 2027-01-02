using System;
using System.IO;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Graphics;
using MUOC.Graphics.Fna;
using MUOC.Renderer;
using MUOC.Utility.Logging;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Uo.Buffers;
using Uo.Render;
using GpuTextureFormat = SDL3.SDL.SDL_GPUTextureFormat;

namespace MUOC.Game.Scenes
{
    /// <summary>
    /// The world pass of Uo.Render (src/Uo.Render) on FNA3D's SDL_GPU device, rendering into the world render target.
    /// Land and statics are baked from the pack's map regions; GameScene's list fill stays the authority for visibility,
    /// alpha and picking and reports the differences as per-sprite overrides. Mobiles and items are dynamic sprites from the
    /// ECS extracts (W3: <see cref="MobileAnimationSystem"/> then <see cref="MobileSpriteExtract"/>, and
    /// <see cref="ItemSpriteExtract"/>), which also reproduce what the views do besides drawing (FrameInfo, the mirror bit,
    /// lights, the aura, picking records). Effects come from <see cref="EffectSpriteExtract"/>. What is left is captured
    /// from its view's draw calls (<see cref="ISpriteCapture"/>): statics, multi components and shadow-only draws. T9 S8a
    /// deleted the mobile, item and effect views: a mobile without a mirror record is not drawn, a pack without animation
    /// tables draws no mobile and no corpse (not supported for play), lightning goes to the batcher, and an effect without a
    /// state or with art the pack lacks draws nothing.
    /// </summary>
    internal sealed partial class GpuWorldRenderer : ISpriteCapture, ISubmitReceiver, IDisposable
    {
        private const int RANK_ITEM = 6;

        private GfxHost _host;
        private readonly PackSet _basePack;
        private PackSet _pack;
        private WorldRenderer _world;
        private bool _makesAgain; // in MakeAgain
        private readonly bool _tellsLoss; // the host's device: FNA's never does
        private bool _receives; // the fences of the host's frames, for _world

        private SpriteInstance[] _dynamic = new SpriteInstance[4096];
        private int _dynamicCount;
        private float[] _landAnchors;
        internal GfxTarget LandSurfaceTarget;
        internal string LandClipHostReason;
        private GameObject _object;
        // clip-2: depth_model at BeginFrame; captured multis and statics carry the shape bits only then
        private bool _geo;
        private bool _shadowOnly;
        internal bool LateOpaqueFirst { get; set; }
        private bool _wobble;
        private int _offsetX, _offsetY;
        private int _failedFacet = -1;
        private readonly bool GrowOnDemand = Environment.GetEnvironmentVariable("MUOC_GPU_GROW") != "0";
        private readonly bool _pageSteps;
        private SeasonArt _landSeason = new((Season)0xFF);
        private object _landMetadataIdentity;
        private bool _landMetadataEnabled;
        private GameScene _scene;

        private GpuWorldRenderer(GfxHost host, PackSet pack)
        {
            _host = host;
            _tellsLoss = host is { SharesFrame: true };
            _basePack = pack;
            _pageSteps = Settings.GlobalSettings.GpuPageSteps;
#if MUOC_DEVTOOLS
            _pageSteps = Environment.GetEnvironmentVariable("MUOC_GPU_PAGE_STEPS") switch
            {
                "1" => true, "0" => false, _ => _pageSteps
            };
#endif
        }

        public WorldRenderer World => _world;
        internal static long ArtSteadyBytes => GraphicsTiers.Detect(Settings.GlobalSettings) switch
        {
            QualityTier.Low => ArtAllowance.LowSteadyBytes,
            QualityTier.High => ArtAllowance.HighSteadyBytes,
            _ => ArtAllowance.MediumSteadyBytes
        };

        private DynamicResidency _residency;

        // asset_prefetch_on_packet: a mobile instance's page in the current world (indexed animation pages have their own
        // residency; the others share the art pages)
        private sealed class DynamicResidency : IDynamicPageResidency
        {
            private readonly GpuWorldRenderer _owner;

            public DynamicResidency(GpuWorldRenderer owner) => _owner = owner;

            public bool Resident(in SpriteInstance instance)
            {
                WorldRenderer w = _owner._world;

                return (instance.Flags & SpriteInstance.FlagIndexed) != 0
                    ? w.AnimPages == null || w.AnimPages.IsResident(instance.Page - _owner._pack.AnimPageBase)
                    : w.Pages.IsResident(instance.Page);
            }

            public void Request(in SpriteInstance instance)
            {
                WorldRenderer w = _owner._world;

                if ((instance.Flags & SpriteInstance.FlagIndexed) != 0)
                {
                    w.AnimPages?.Prefetch(instance.Page - _owner._pack.AnimPageBase, w.Frame);
                }
                else
                {
                    w.Pages.Prefetch(instance.Page, w.Frame);
                }
            }
        }
        public int CaptureFallbacks { get; private set; }

        /// <summary>E12 (MUOC_GPU_ITEM_CHECK): the probe pass runs the capture before the batcher begins (and suppressed:
        /// UltimaBatcher2D.BeginSuppress) and discards what it can't map (the batcher would draw it); <see cref="ProbeFallbacks"/>
        /// counts those. Each object it captures has its view state (FrameInfo, the mirror bit: picking reads them) journaled in
        /// <see cref="ProbeViews"/> first, so the probe can put it back.</summary>
        internal bool Probe;
        internal int ProbeFallbacks;
        internal System.Collections.Generic.List<(GameObject Obj, Rectangle FrameInfo, bool Flipped)> ProbeViews;

        /// <summary>E12: a sprite the capture couldn't map (FNA draws it, or the probe drops it), as the view asked for it:
        /// the whole request, including which draw asked (<see cref="FallbackKind"/>).</summary>
        internal readonly record struct FallbackDraw(GameObject Obj, GfxTexture Texture, Vector2 Position, Rectangle Source, Vector3 Hue, bool Flip,
                                                     float Depth, SpriteCaptureMode Mode, FallbackKind Kind);

        /// <summary>E12: the draw call behind a <see cref="FallbackDraw"/>. (The seated and rotated draws were the mobile and
        /// effect views'; T9 S8a deleted them, and statics and multis draw neither.)</summary>
        internal enum FallbackKind : byte
        {
            Normal,
            Scaled
        }

        // E12: set around Emit by the scaled draw, so a fallback records which draw asked
        private FallbackKind _emitKind;

        /// <summary>E12: while set (both passes of a check frame), unmapped sprites are recorded in <see cref="Fallbacks"/>.</summary>
        internal bool RecordFallbacks;
        internal System.Collections.Generic.List<FallbackDraw> Fallbacks;

        /// <summary>E12: the dynamic instances captured so far this frame.</summary>
        internal ReadOnlySpan<SpriteInstance> DynamicInstances => new ReadOnlySpan<SpriteInstance>(_dynamic, 0, _dynamicCount);

        /// <summary>E12: forgets the dynamic instances captured so far (the probe pass's).</summary>
        internal void ResetDynamic()
        {
            if (_tieObjects != null) Array.Clear(_tieObjects, 0, _dynamicCount);
            _dynamicCount = 0;
#if MUOC_DEVTOOLS
            if (CotCheck) CotCheckDraws.Clear();
#endif
            _object = null;
        }

        /// <summary>Dynamic instances not drawn because a frame had more than WorldOptions.MaxDynamic (cumulative).</summary>
        public long DynamicDropped { get; private set; }
        private long _droppedAtBegin;
        internal bool TieFrameRejected => _world?.ExplicitTieOrder == true &&
            (_world.TieFrameOutOfDomain != 0 || _world.TieFrameMissingReference != 0);

        public bool FrameDropped => DynamicDropped != _droppedAtBegin || (_world?.OverridesDropped ?? 0) != 0 || (_world?.Chunks.OutOfGpuSpace ?? false)
            || TieFrameRejected;

        /// <summary>Null when the host does not draw with SDL_GPU or the pack can't be opened (<paramref name="error"/> says
        /// why). There is no Legacy fallback: the caller reports the error and exits (GpuDeviceLost.FailWorldSetup).</summary>
        public static GpuWorldRenderer TryCreate(GfxHost host, UOFileManager fileManager, out string error)
        {
            error = null;

            if (host?.GpuRendererRefusal is { } refusal)
            {
                error = refusal;

                return null;
            }

            if (host == null || host.SdlGpuDevice == IntPtr.Zero)
            {
                error = $"the GPU world renderer needs SDL_GPU, and there is no SDL_GPUDevice with {host?.DriverName ?? "no graphics"}";
                Log.Error(error);

                return null;
            }

            try
            {
                fileManager.Arts.LeaveBrokenLayout();
                var tables = new PackTables
                {
                    RenderMetadata = fileManager.Pack.RenderMetadata,
                    Sprites = fileManager.Arts.PackSpriteEntries,
                    ArtDir = fileManager.Pack.ArtDir,
                    Texmaps = fileManager.Texmaps.PackSpriteEntries,
                    HueCount = fileManager.Hues.PackHueCount,
                    Hues = fileManager.Hues.PackHues,
                    AnimBodies = fileManager.Animations.PackBodies,
                    AnimDirs = fileManager.Animations.PackDirs,
                    AnimFrames = fileManager.Animations.PackFrames,
                    FramePalette = fileManager.Animations.PackFramePalette,
                    StaticNoCot = BuildNoCotTable(fileManager.TileData.StaticData.Length)
                };

                var pack = new PackSet(fileManager.Pack.Root, 0, null, tables);
                Log.Trace($"GPU world renderer: pack {pack.Root}, {PageFormats.Name(pack.Format)} {pack.PageSize}px pages, anims {(pack.AnimIndexed ? "Indexed8" : "16-bit")}");

                return new GpuWorldRenderer(host, pack);
            }
            catch (Exception ex)
            {
                error = $"the asset pack could not be opened for the GPU world renderer: {ex.Message}";
                Log.Error($"GPU world renderer unavailable: {ex}");

                return null;
            }
        }

        // StaticView: trees (and foliage, flagged in tiledata) stay opaque inside the circle of transparency
        private static bool[] BuildNoCotTable(int count)
        {
            var table = new bool[Math.Max(count, 0x10000)];

            for (int g = 0; g < table.Length && g <= 0xFFFF; g++)
            {
                table[g] = StaticFilters.IsTree((ushort)g, out _);
            }

            return table;
        }

        /// <summary>Streams the given map; a facet change recreates the world pass (its chunk store belongs to one facet).
        /// False only when the world pass can't be created; GpuDeviceLost.FailWorldSetup has then been called (the process
        /// exits at the end of the frame), and the caller draws no world.</summary>
        public bool EnsureFacet(int facet)
        {
            if (TryEnsureFacet(facet, out string error))
            {
                return true;
            }

            if (error != null)
            {
                GpuDeviceLost.FailWorldSetup(error);
            }

            return false;
        }

        // The world calls SDL_GPU itself, which must not happen on a lost device.
        private bool DeviceLost => _tellsLoss && _host.Gfx is { IsLost: true };

        /// <summary>EnsureFacet without the exit: false with <paramref name="error"/> (null if this facet failed before).
        /// RendererStartup's world probe uses it at startup, where a failure means Legacy (auto), not an exit.</summary>
        public bool TryEnsureFacet(int facet, out string error)
        {
            error = null;

            if (DeviceLost)
            {
                return false; // no failure of the world: the session goes on without drawing
            }

            if (_world != null && _pack.Facet == facet)
            {
                return true;
            }

            if (facet == _failedFacet)
            {
                return false;
            }

            if (facet == 1 && !File.Exists(Path.Combine(_basePack.Root, "map", "1", "facet.json")))
            {
                facet = 0;

                if (_world != null && _pack.Facet == 0)
                {
                    return true;
                }
            }

            if (_world != null)
            {
                // Facet change (and the login after the startup probe built map 0): keep the device resources, the
                // resident pages and every CPU array, and re-stream the chunks of the new facet. Building a second world
                // left about 34 MiB of dead large objects and re-allocated the GPU arrays.
                try
                {
                    _pack = _basePack.WithFacet(facet);
                    _pack.LandRemap = null;
                    _landSeason = new((Season)0xFF);
                    _world.ChangeFacet(_pack);
                    Log.Trace($"GPU world renderer: facet {facet} (switched, world pass kept)");
                    ArmLoadLog($"facet {facet}");

                    return true;
                }
                catch (Exception ex)
                {
                    Log.Error($"GPU world renderer: switching to facet {facet} failed, rebuilding: {ex}");
                }
            }

            try
            {
                DisposeWorld();

                if (DeviceLost)
                {
                    return false; // by the end of the old world, or by the switch before
                }

                _pack = _basePack.WithFacet(facet);

                var options = new WorldOptions
                {
                    OverrideSlots = 16384,
                    MaxTranslucent = 8192,
                    // the large-scale scene (2,000 mobiles, 20,000 items) needs about 33k dynamic instances and 82 anim
                    // pages zoomed out; at 32768 / 64 the last sprites were dropped and the anim pages thrashed
                    // (4 MiB of instances, 1 MiB per Indexed8 anim layer)
                    MaxDynamic = 131072,
                    PageSteps = _pageSteps && GrowOnDemand,
                    // Grow on demand (memory per client, several clients at once): the anim pages and instance buffer
                    // start at 32 layers (32 MiB) and 256k instances (8 MiB) and double at 75% occupancy up to 256 anim
                    // layers (256 MiB; 128 until gpu-popin round 6, which a crowd after the all-bodies tour overran) and 2M
                    // instances (64 MiB), which the large scene still reaches. Art starts at 24 or the admitted byte floor;
                    // gpu_art_starvation uses per-client tier allowances. MUOC_GPU_GROW=0 starts at admitted ceilings.
                    // gpu_page_steps uses 16/+4 art without art safety and 32/+32 animations, within these ceilings.
                    Layers = _pageSteps && GrowOnDemand && !Settings.GlobalSettings.GpuArtStarvation ? GrowthPolicy.ArtStepsStart : Settings.GlobalSettings.GpuArtStarvation && !GrowOnDemand ? ArtAllowance.ValidatedLayerLimit : GrowthPolicy.ArtLayersStart,
                    LayersMax = Settings.GlobalSettings.GpuArtStarvation ? ArtAllowance.ValidatedLayerLimit : GrowthPolicy.ArtLayersMax,
                    ArtSteadyBytes = ArtSteadyBytes,
                    ArtSafetyEnabled = Settings.GlobalSettings.GpuArtStarvation,
                    ArtReserveBytes = ArtAllowance.TransientReserveBytes,
                    AnimLayers = GrowOnDemand ? GrowthPolicy.AnimLayersStart : GrowthPolicy.AnimLayersMax,
                    AnimLayersMax = GrowthPolicy.AnimLayersMax,
                    InstanceCapacity = GrowOnDemand ? GrowthPolicy.InstancesStart : GrowthPolicy.InstancesMax,
                    InstanceCapacityMax = GrowthPolicy.InstancesMax
                };
#if MUOC_DEVTOOLS
                Diagnostics.ArtStarvationControls.Configure(options);
#endif

                _pack.LandRemap = null;
                _landSeason = new((Season)0xFF);
                _world = WorldRenderer.CreateExternal(_host.SdlGpuDevice, GpuTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, _pack, options,
                    _tellsLoss ? _host.Gfx.NoteLoss : null, _tellsLoss ? _host.Gfx.LostByFailure : null);
                _world.Chunks.LoadError = static message => Log.Error(message);
                _world.ClearColor = new SDL3.SDL.SDL_FColor { r = 0, g = 0, b = 0, a = 1 };

                if (_host.SharesFrame)
                {
                    if (!_world.Renderer.HasIntegerTexture)
                    {
                        throw new InvalidOperationException("SDL_GPU gives no integer texture, which the animations need");
                    }

                    _world.Renderer.SharesFrame = true;
                    _host.SubmitReceiver = this;
                    _receives = true;
                }

                Log.Trace($"GPU world renderer: facet {facet}, shaders {_world.Renderer.ShaderFormat}");
                ArmLoadLog($"facet {facet}, new world");

                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"GPU world renderer: facet {facet} failed: {ex}");

                if (_tellsLoss && _host.Gfx.LostByFailure())
                {
                    DisposeWorld();

                    return false; // as above
                }

                DisposeWorld();

                if (_makesAgain && ex is OutOfMemoryException)
                {
                    throw; // refuses this device (GfxHost.Recreate), so that the other driver has its turn
                }

                _failedFacet = facet;
                error = $"the GPU world pass for map {facet} could not be created: {ex.Message}";

                return false;
            }
        }

        internal bool LandFrameConfigured { get; private set; }

        internal void SetLandFrame(bool requested, GfxTarget landSurface, string hostReason)
        {
            if (LandFrameConfigured != requested) LandFrameConfigured = requested;
            if (landSurface != null)
            {
                LandSurfaceTarget = landSurface;
                LandClipHostReason = null;
            }
            else
            {
                ResetLandFrame(requested ? hostReason : null);
                ResetWorldLandFrame(requested);
            }
        }

        public void BeginFrame<TSubmission>() where TSubmission : struct
        {
            LateOpaqueFirst = false;
            if (!GpuDepthKey.Collect) { _tieDynamic = null; _tieObjects = null; }
            else if (_tieObjects != null) Array.Clear(_tieObjects, 0, _dynamicCount);
            _tieOwner = 0;
            TieStage = LegacyTieStage.Statics;
            if (GpuDepthKey.ModelRefused && !_tieAdmissionLogged)
            {
                Log.Warn("[tiekey] explicit order refused: depth_model/land_surface_clip require a separate per-pixel winner-history contract; compatibility order remains active");
                _tieAdmissionLogged = true;
            }
            _droppedAtBegin = DynamicDropped;
            _dynamicCount = 0;
            _object = null;
#if MUOC_DEVTOOLS
            // CoT ranges index this frame's dynamic span, including after teleports and art retries.
            CotCheckDraws.Clear();
#endif
            _geo = DepthModel.On;
            CaptureFallbacks = 0;
            UpdateWaterWobble();
#if MUOC_DEVTOOLS
            GoldenCapture.BeginGpu();
            DeviceFixture.BeginTrace("gpu", (_world?.Frame ?? 0) + 1);
#endif
            ItemSpriteInput.BeginFrame();
            SpritePickTable.BeginDraw();
            _scene = Client.Game.GetScene<GameScene>();
        }

        /// <summary>GameScene's draw offset: world pixel = screen position + offset.</summary>
        public void SetOffset(int offsetX, int offsetY)
        {
            _offsetX = offsetX;
            _offsetY = offsetY;
        }

        public void LandOverride(int x, int y, byte alpha, bool hidden, ushort highlightHue, bool forceShow = false)
        {
            _world.SetLandOverride(x, y, alpha, hidden, highlightHue, forceShow);
        }

        public void StaticOverride(Static st, byte alpha, bool hidden, ushort highlightHue, bool forceShow = false)
        {
            _world.SetStaticOverride(st.X, st.Y, st.Z, st.OriginalGraphic, alpha, hidden, highlightHue, forceShow, StaticMatchOrdinal(st));
        }

        /// <summary>Season land graphics (SeasonManager): the baked land uses the season's tiles. Rebakes on change.</summary>
        public void SetLandSeason(SeasonArt season)
        {
            var resolver = RenderFactResolver.Current;
            if (_world == null || season == _landSeason && ReferenceEquals(_landMetadataIdentity, resolver.Identity) && _landMetadataEnabled == resolver.Enabled)
            {
                return;
            }

            _landSeason = season;
            _landMetadataIdentity = resolver.Identity;
            _landMetadataEnabled = resolver.Enabled;
            _pack.SeasonTiles = SeasonBakeTiles.For(season, _pack.Facet, Client.Game.UO.FileManager.TileData.StaticData);
            ushort[] remap = null;

            for (int g = 0; g < 0x4000; g++)
            {
                ushort to = SeasonManager.GetLandSeasonGraphic(season, (ushort)g);

                if (to != g)
                {
                    remap ??= CreateIdentityRemap();
                    remap[g] = (ushort)(to & 0x3FFF);
                }
            }

            if (remap != null || _pack.LandRemap != null)
            {
                Log.Trace($"GPU world renderer: {season.Season} land tiles, rebaking");
                _pack.LandRemap = remap;
            }
        }

        private static ushort[] CreateIdentityRemap()
        {
            var remap = new ushort[0x4000];

            for (int i = 0; i < remap.Length; i++)
            {
                remap[i] = (ushort)i;
            }

            return remap;
        }

        /// <summary>Times the world pass dropped every chunk to rebake them (WorldSettleGate's Rebake discontinuity).</summary>
        public long Rebakes => _world?.Chunks.EvictAllCount ?? 0;

        /// <summary>The inputs whose change rebakes every chunk (land season, clip-2 depth_model, animated water), applied before
        /// the frame's hold decision so the rebake's unbuilt view is held instead of presented.</summary>
        public void ApplyBakeInputs(SeasonArt season)
        {
            SetLandSeason(season);
            _world.GeometricDepth = DepthModel.On;
            _world.WetSurfaceDepth = WetSurfaceDepth.On;
            UpdateWaterWobble();
        }

        /// <summary>GameScene's _maxZ / _maxGroundZ / _noDrawRoofs, applied to baked land and statics in the shader.</summary>
        public void SetZHiding(int maxZ, int maxGroundZ, bool hideRoofs)
        {
            _world.SetZHiding(maxZ, maxGroundZ, hideRoofs);
        }

        /// <summary>Whole-sprite hue for all baked land and statics this frame (the death screen's gray), 0 = none.</summary>
        public void SetTint(ushort hue)
        {
            _world.SetTint(hue);
        }

        /// <summary>Out-of-range hue (NoColorObjectsOutOfRange) for baked land and statics farther than range tiles from the
        /// player's tile this frame; 0 = none.</summary>
        public void SetRangeTint(ushort hue, int tileX, int tileY, int range)
        {
            _world.SetRangeTint(hue, tileX, tileY, range);
        }

        /// <summary>Shader-mode circle of transparency: centre and radius in target pixels, z = player z + 5.</summary>
        public void SetCircleOfTransparency(float centerX, float centerY, float radius, int z, bool gradient = false, bool standingFloor = false)
        {
            _world.SetCircleOfTransparency(centerX, centerY, radius, z, gradient, standingFloor);
        }

        /// <summary>
        /// ClassicUO's animated water (profile AnimatedWaterEffect, off by default): wet flat land gets a baked scaled copy
        /// (a change rebakes), and every <see cref="SpriteInstance.LightWobble"/> instance is scaled in the shader by
        /// View.DrawStatic's time-based factor, the same Time.Ticks the views read this frame.
        /// </summary>
        private void UpdateWaterWobble()
        {
            _wobble = ProfileManager.CurrentProfile?.AnimatedWaterEffect == true;

            if (_world == null)
            {
                return;
            }

            float t = Time.Ticks / 1000f;
            _world.SetWaterWobble(_wobble, 1.1f + MathF.Sin(t) * 0.1f, 1.1f + MathF.Cos(t) * 0.5f * 0.1f);
        }

        /// <summary>GameEffectView.Draw's blend state as the instance blend. Every effect blend is reproduced by the world pass
        /// (Normal; Screen as additive; Multiply, ScreenLess, NormalHalfTransparent and ShadowBlue with their own translucent
        /// pipelines; ScreenRed draws normally, as in GameEffectView), so effects are depth-tested against the world.</summary>
        internal static InstanceBlend BlendOf(GraphicEffectBlendMode blend) => blend switch
        {
            GraphicEffectBlendMode.Multiply => InstanceBlend.Multiply,
            GraphicEffectBlendMode.Screen or GraphicEffectBlendMode.ScreenMore => InstanceBlend.Screen,
            GraphicEffectBlendMode.ScreenLess => InstanceBlend.ScreenLess,
            GraphicEffectBlendMode.NormalHalfTransparent => InstanceBlend.NormalHalf,
            GraphicEffectBlendMode.ShadowBlue => InstanceBlend.ShadowBlue,
            // normal effects too go to the translucent pass (opaque output), so equal-depth effects keep painter order
            _ => InstanceBlend.NormalOrdered
        };

        /// <summary>
        /// T7b part 3: one effect (the effect list, or the transparent list for a translucent one), emitted from its state
        /// (<see cref="EffectSpriteExtract"/>, <see cref="GpuEffectResolve"/>) with the deleted view's light. Lightning is
        /// drawn by the batcher (<see cref="EffectSpriteSink.DrawLightning"/>; not in the probe pass, whose batcher is
        /// suppressed); an effect without a state or with art the pack lacks draws nothing (T9 S8a).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal bool SubmitObject<TSubmission>(UltimaBatcher2D batcher, GameObject obj, float depth, bool shadowOnly = false)
            where TSubmission : struct
            => typeof(TSubmission) == typeof(Uo.Render.LandSubmission)
                ? DrawLandObject(batcher, obj, depth, shadowOnly) : DrawObject(batcher, obj, depth, shadowOnly);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal bool SubmitEffect<TSubmission>(UltimaBatcher2D batcher, GameEffect effect, float depth)
            where TSubmission : struct
            => typeof(TSubmission) == typeof(Uo.Render.LandSubmission)
                ? DrawLandEffect(batcher, effect, depth) : DrawEffect(batcher, effect, depth);

        internal bool DrawLandEffect(UltimaBatcher2D batcher, GameEffect effect, float depth)
        {
            int start = _dynamicCount;
            batcher.BeginLandAnchor(LandSurfaceClip.Anchor(effect));
            try { return DrawEffect(batcher, effect, depth); }
            finally
            {
                batcher.EndLandAnchor();
                StampLandAnchors(start, _dynamicCount - start, LandSurfaceClip.Anchor(effect));
            }
        }

        public bool DrawEffect(UltimaBatcher2D batcher, GameEffect effect, float depth)
        {
            int start = _dynamicCount;
            try { return DrawEffectCore(batcher, effect, depth); }
            finally { StampTieObject(effect, start, _dynamicCount - start); }
        }

        private bool DrawEffectCore(UltimaBatcher2D batcher, GameEffect effect, float depth)
        {
#if MUOC_DEVTOOLS
            if (GoldenCapture.Recording && !Probe)
            {
                GoldenCapture.Mark(effect, _dynamicCount);
            }
#endif
            if (!RenderEmitterInput.Gather(effect, out EffectSpriteInput input))
            {
                return false;
            }

            EffectSpriteExtract extract = EffectSpriteSink.Extract;
            extract.OrderFrame = EffectMobileFrame.Current;
            bool drawn = extract.Select(in input, effect.RealScreenPosition.X, effect.RealScreenPosition.Y, depth);

            if (extract.MissingArt)
            {
                EffectSpriteSink.NoteMissingArt(input.AnimGraphic);

                return false;
            }

            if (extract.HasLightning)
            {
#if MUOC_DEVTOOLS
                if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.GpuUnsupported(Probe);
#endif
                if (!Probe)
                {
                    try
                    {
                        batcher.SetStencil(GfxDepth.Read);
                        EffectSpriteSink.DrawLightning(batcher, in extract.Lightning);
                    }
                    finally
                    {
                        batcher.SetStencil(GfxDepth.ReadWrite);
                    }
                }

                return drawn;
            }

            if (extract.HasSprite)
            {
                var tables = new GpuSpriteTables(_pack);
#if MUOC_DEVTOOLS
                int orderStart = _dynamicCount;
#endif
                GpuEffectResolve.Resolve(in tables, in extract.Sprite, _offsetX, _offsetY, ref _dynamic, ref _dynamicCount);
#if MUOC_DEVTOOLS
                if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.GpuEffect(effect, _dynamic.AsSpan(orderStart, _dynamicCount - orderStart), orderStart, Probe);
#endif
            }

            if (extract.Light)
            {
                _scene?.AddEffectLight(effect, input.Source, extract.LightX, extract.LightY, extract.AuthoredLightPoint);
            }

            return drawn;
        }

        /// <summary>One render-list object into the dynamic sprites: mobiles, items and effects from the extracts, statics and
        /// multi components from their views' capture (sprites the capture can't map stay with the batcher).</summary>
#if MUOC_DEVTOOLS
        internal static readonly bool CotCheck = Environment.GetEnvironmentVariable("MUOC_COT_GRADIENT_SHADER_CHECK") == "1";
        internal readonly System.Collections.Generic.Dictionary<GameObject, (int Start, int End)> CotCheckDraws = new();
#endif

        internal bool DrawLandObject(UltimaBatcher2D batcher, GameObject obj, float depth, bool shadowOnly = false)
        {
            if (obj is GameEffect effect) return DrawLandEffect(batcher, effect, depth);
            int start = _dynamicCount;
            float anchor = shadowOnly ? LandSurfaceClip.ShadowCasterAnchor(obj) : LandSurfaceClip.Anchor(obj);
            batcher.BeginLandAnchor(anchor);
            try { return DrawObject(batcher, obj, depth, shadowOnly); }
            finally
            {
                batcher.EndLandAnchor();
                StampLandAnchors(start, _dynamicCount - start, anchor);
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal bool DrawObjectForTraversal<TSubmission, TTraversal>(UltimaBatcher2D batcher, GameObject obj, float depth, bool shadowOnly = false) where TSubmission : struct where TTraversal : struct
        {
#if MUOC_DEVTOOLS
            if (typeof(TTraversal) == typeof(DiagnosticTraversal)) return DrawObjectDiagnostic<TSubmission>(batcher, obj, depth, shadowOnly);
#endif
            return SubmitObject<TSubmission>(batcher, obj, depth, shadowOnly);
        }

#if MUOC_DEVTOOLS
        private bool DrawObjectDiagnostic<TSubmission>(UltimaBatcher2D batcher, GameObject obj, float depth, bool shadowOnly) where TSubmission : struct
        {
            int start = _dynamicCount;
            try { return SubmitObject<TSubmission>(batcher, obj, depth, shadowOnly); }
            finally
            {
                if (!Probe) DeviceFixture.RecordGpuObject(obj, _dynamic.AsSpan(start, _dynamicCount - start), start);
            }
        }
#endif

        public bool DrawObject(UltimaBatcher2D batcher, GameObject obj, float depth, bool shadowOnly = false)
        {
            if (!GpuDepthKey.Collect || obj is GameEffect) return DrawObjectCore(batcher, obj, depth, shadowOnly);
            int start = _dynamicCount;
            try { return DrawObjectCore(batcher, obj, depth, shadowOnly); }
            finally { StampTieObject(obj, start, _dynamicCount - start); }
        }

        private bool DrawObjectCore(UltimaBatcher2D batcher, GameObject obj, float depth, bool shadowOnly)
        {
            if (Probe)
            {
                ProbeViews.Add((obj, obj.FrameInfo, obj.ViewFlipped));
            }
#if MUOC_DEVTOOLS
            else if (GoldenCapture.Recording)
            {
                GoldenCapture.Mark(obj, _dynamicCount);
            }
#endif

            // shadow-only draws are statics' (GameSceneGpuWorld's static shadows)
            if (obj is Item it)
            {
                return DrawItemEcs(batcher, it, depth);
            }

            if (obj is Mobile m)
            {
                return DrawMobileEcs(batcher, m, depth);
            }

            // a translucent effect fades into the transparent list (GameScene's ProcessAlpha)
            if (obj is GameEffect effect)
            {
                return DrawEffect(batcher, effect, depth);
            }

#if MUOC_DEVTOOLS
            int cotCheckStart = _dynamicCount;
#endif
            _object = obj;
            _shadowOnly = shadowOnly;
            batcher.Capture = this;

            try
            {
                return obj.Draw(batcher, obj.RealScreenPosition.X, obj.RealScreenPosition.Y, depth);
            }
            finally
            {
#if MUOC_DEVTOOLS
                if (CotCheck && !shadowOnly) CotCheckDraws[obj] = (cotCheckStart, _dynamicCount);
                if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.GpuObject(obj, _dynamic.AsSpan(cotCheckStart, _dynamicCount - cotCheckStart), _offsetX, _offsetY, Probe, cotCheckStart, depth);
#endif
                batcher.Capture = null;
                _object = null;
            }
        }

        private readonly ItemSpriteExtract _itemExtract = new ItemSpriteExtract();

        /// <summary>
        /// W3: an item's dynamic sprites from <see cref="ItemSpriteExtract"/> instead of ItemView.Draw, plus its light and
        /// picking record.
        /// </summary>
        private bool DrawItemEcs(UltimaBatcher2D batcher, Item item, float depth)
        {
            int posX = item.RealScreenPosition.X, posY = item.RealScreenPosition.Y;
            bool drawn = EmitItem(item, _offsetX, _offsetY, posX, posY, depth);

            if (_itemExtract.Light)
            {
                _scene?.AddLight(item, item, _itemExtract.LightX, _itemExtract.LightY);
            }

            if (!Probe)
            {
                SpritePickTable.RecordItem(item, _itemExtract);
            }

            ReadOnlySpan<SpriteInstance> got = _itemExtract.Instances;

            if (GameScene.GpuItemCheckActive)
            {
                _scene?.GpuItemCheckDrawn(item, got, _itemExtract.Light, _itemExtract.LightX, _itemExtract.LightY);
            }

            AppendDynamic(got);
#if MUOC_DEVTOOLS
            if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.GpuObject(item, got, _offsetX, _offsetY, Probe, _dynamicCount - got.Length, depth);
#endif

            return drawn;
        }

        /// <summary>W4 (GameSceneGpuItemCache): <see cref="ItemSpriteExtract.Emit"/> for a chunk's item cache, with the
        /// scene's draw offset (the frame's <see cref="SetOffset"/> comes after the walk). The result is in <see cref="ItemExtract"/>.</summary>
        public bool ExtractItem(Item item, int offsetX, int offsetY, int posX, int posY, float depth) => EmitItem(item, offsetX, offsetY, posX, posY, depth);

        // T7b: the extract reads the item's input (its mirror record, plus what is still only on the GameObject); a
        // corpse's mirror bit goes back to the GameObject, as the view's DrawCorpse stores it
        private bool EmitItem(Item item, int offsetX, int offsetY, int posX, int posY, float depth)
        {
            RenderEmitterInput.Gather(item, out ItemSpriteInput input);
            bool drawn = _itemExtract.Emit(in input, _pack, offsetX, offsetY, posX, posY, depth);

            if (_itemExtract.SetsFlipped)
            {
                item.ViewFlipped = _itemExtract.Flipped;
            }

            return drawn;
        }

        public ItemSpriteExtract ItemExtract => _itemExtract;

        /// <summary>Appends ready dynamic instances (the item cache's), in capture order.</summary>
        internal void StampLandAnchors(int start, int count, float q)
        {
            if (count == 0) return;
            if (_landAnchors == null || _landAnchors.Length < _dynamic.Length)
            {
                var replacement = BufferPool.Rent<float>(_dynamic.Length);
                if (_landAnchors != null)
                {
                    // Capture can grow after earlier objects have already received their anchors.
                    _landAnchors.AsSpan(0, start).CopyTo(replacement);
                    BufferPool.Return(_landAnchors);
                }
                _landAnchors = replacement;
            }
            _landAnchors.AsSpan(start, count).Fill(q);
        }

        public void AppendDynamic(ReadOnlySpan<SpriteInstance> got)
        {
            if (_dynamicCount + got.Length > _dynamic.Length)
            {
                Array.Resize(ref _dynamic, Math.Max(_dynamic.Length * 2, _dynamicCount + got.Length));
            }

            got.CopyTo(new Span<SpriteInstance>(_dynamic, _dynamicCount, got.Length));
            _dynamicCount += got.Length;
        }

        internal void CollectMobileOrder(Mobile mobile, Record entity, in EcsRow data,
            float depth, EffectMobileFrame frame)
        {
            var extract = mobile.World.Ecs.MobileExtract;
            extract.Begin(_pack, _offsetX, _offsetY);
            extract.PageResidency = _world != null ? _residency ??= new DynamicResidency(this) : null;
            extract.Emit(entity, in data, in data.Get<MUOC.Ecs.AnimationState>(), in data.Get<MUOC.Ecs.MobileRenderState>(),
                mobile.RealScreenPosition.X, mobile.RealScreenPosition.Y, depth, mobile.FrameCache);
            MobileSpriteExtract.GeoAnchor(in data.Get<MUOC.Ecs.AnimationState>(), in data.Get<MUOC.Ecs.MobileRenderState>(),
                mobile.RealScreenPosition.X, mobile.RealScreenPosition.Y, out int ax, out int ay);
            frame.CollectGpu(extract.Instances, _offsetX, _offsetY, unchecked((int)mobile.Serial), mobile.X, depth + 1f,
                new Point(ax, ay), mobile.X + mobile.Y);
        }

        private bool DrawMobileEcs(UltimaBatcher2D batcher, Mobile mobile, float depth)
        {
            if (mobile.IsDestroyed || !mobile.AllowedToDraw)
            {
                return false;
            }

            World world = mobile.World;
            WorldEcs ecs = world.Ecs;

            // E5 (MobileEntityLookup, shared with the Legacy sink): no record, not drawn (T9 S8a)
            if (!MobileEntityLookup.TryGet(mobile, out Record e))
            {
                LegacySpriteSink.NoteMobileWithoutRecord(mobile);

                return false;
            }

            MobileSpriteExtract extract = ecs.MobileExtract;
            int posX = mobile.RealScreenPosition.X, posY = mobile.RealScreenPosition.Y;

            // Reuse the effect prepass's sampled animation for this exact mobile in the active
            // draw; uncached random actions must not be selected again after collecting strips.
            EcsRow data = EffectMobileFrame.ReadAnimation(mobile, e);
            ref MUOC.Ecs.AnimationState state = ref data.Get<MUOC.Ecs.AnimationState>();
            ref MUOC.Ecs.MobileRenderState render = ref data.Get<MUOC.Ecs.MobileRenderState>();

            mobile.DrawAura(batcher, posX, posY, depth);
            extract.Begin(_pack, _offsetX, _offsetY);
            extract.PageResidency = _world != null ? _residency ??= new DynamicResidency(this) : null;
            extract.Emit(e, data, in state, in render, posX, posY, depth, mobile.FrameCache);

            // the view's side effects: picking (unless recorded below), text and health bars read FrameInfo and IsFlipped
            bool mirror = (state.Flags & MUOC.Ecs.AnimStateFlags.Mirror) != 0;
            mobile.FrameInfo = extract.FrameInfo;
            mobile.ViewFlipped = mirror;

            if (!Probe)
            {
                // T7b part 2b: picking reads the same state from the records (the side effects above stay: other
                // readers, the mirror history)
                SpritePickTable.RecordMobile(mobile, extract.FrameInfo, mirror);
            }

            if (_scene != null)
            {
                foreach (ref readonly MobileSpriteExtract.LightRequest light in extract.Lights)
                {
                    Item item = world.FindItem(light.Item);

                    if (item != null)
                    {
                        _scene.AddLight(mobile, item, light.X, light.Y, light.Authored);
                    }
                }
            }

            AppendDynamic(extract.Instances);
#if MUOC_DEVTOOLS
            if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.GpuObject(mobile, extract.Instances, _offsetX, _offsetY, Probe, _dynamicCount - extract.Instances.Length, depth);
#endif

            return true;
        }

        public bool Draw(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, bool scaled, float depth, SpriteCaptureMode mode)
        {
            if (_object == null)
            {
                return false;
            }

            if (_shadowOnly && mode != SpriteCaptureMode.Shadow)
            {
                return true;
            }

            if (scaled)
            {
                // The only scaled world draw is View.DrawStatic's animated-water copy (wet statics the view draws, e.g.
                // animated ones; baked land gets its copy in the bake): scaled in the shader by the frame's water scale.
                // Anything else scaled isn't supported by the world pass and is dropped.
                if (!_wobble || _object is not (Static or Land))
                {
                    return true;
                }

                int before = _dynamicCount;
                _emitKind = FallbackKind.Scaled;
                bool emitted = Emit(texture, position, source, hue, flip, depth, mode);
                _emitKind = FallbackKind.Normal;

                if (!emitted)
                {
                    return false;
                }

                if (_dynamicCount > before)
                {
                    ref SpriteInstance inst = ref _dynamic[_dynamicCount - 1];
                    int px = (int)MathF.Round(position.X) + _offsetX, py = (int)MathF.Round(position.Y) + _offsetY;
                    inst.Light |= SpriteInstance.WobbleBits(inst.X - px, inst.Y - py);
                }

                return true;
            }

            return Emit(texture, position, source, hue, flip, depth, mode);
        }

        // The seated (MobileView) and rotated (GameEffectView) draws were the deleted dynamic views'; the captured statics and
        // multis make neither. False: the batcher draws it.
        public bool DrawSitted(GfxTexture texture, Vector2 position, Rectangle source, Vector3 mod, Vector3 hue, bool flip, float depth) => false;

        public bool DrawRotated(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, float rotation, float depth) => false;

        // A sprite the world pass can't draw: false = the batcher draws it (the probe pass drops it instead).
        private bool Fallback(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, float depth, SpriteCaptureMode mode)
        {
#if MUOC_DEVTOOLS
            if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.GpuUnsupported(Probe);
#endif
            CaptureFallbacks++;

            if (RecordFallbacks)
            {
                Fallbacks.Add(new FallbackDraw(_object, texture, position, source, hue, flip, depth, mode, _emitKind));
            }

            if (Probe)
            {
                ProbeFallbacks++;

                return true;
            }

            return false;
        }

        private bool Emit(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, float depth, SpriteCaptureMode mode)
        {
            // anim_atlas_lru / atlas_lru: the Gpu world draws from the pack pages, but the client atlas page this sprite was
            // looked up in stays in use while the object is drawn (its sizes and the pick masks come from it)
            MUOC.Renderer.Animations.AtlasPageClock.Touch(texture);

            if (!PackSpriteMap.TryFind(texture, source, out uint packRef, out Point origin))
            {
                return Fallback(texture, position, source, hue, flip, depth, mode);
            }

            // Eligibility is independent of the view's alpha encoding: preview multiplication can erase the +1 flag.
            bool cot = hue.Z > 1f;
            bool floor = hue.Z > 2f;
            float alpha = floor ? hue.Z - 2f : cot ? hue.Z - 1f : hue.Z;
            bool gradient = _scene.ShaderGradientActive;
            bool gradientOverride = false;
            if (gradient)
            {
                cot = _scene.ShaderGradientEligible(_object);
                floor = cot && _scene.FaintFloor(_object);
                if (cot)
                {
                    var multi = _object as Multi;
                    gradientOverride = multi != null && (multi.State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT) != 0;
                    alpha = Uo.Render.CotGradient.DynamicAlpha(255, true, gradientOverride, false) / 255f;
                    if (multi != null && multi.IsHousePreview) alpha *= 0.5f;
                }
            }

            if (alpha <= 0f)
            {
                return true;
            }

            uint flags = 0;
            uint hueRow = 0;
            var hueMode = HueMode.Normal;
            int type = (int)hue.Y;
            int row = (int)hue.X;

            switch (type)
            {
                case ShaderHueTranslator.SHADER_NONE:
                    break;

                case ShaderHueTranslator.SHADER_HUED:
                case ShaderHueTranslator.SHADER_PARTIAL_HUED:
                case ShaderHueTranslator.SHADER_EFFECT_HUED:
                    if (row >= 0 && row < _pack.HueCount)
                    {
                        hueRow = (uint)row;
                        flags = SpriteInstance.FlagHued | (type == ShaderHueTranslator.SHADER_PARTIAL_HUED ? SpriteInstance.FlagPartial : 0);
                    }

                    if (type == ShaderHueTranslator.SHADER_EFFECT_HUED)
                    {
                        hueMode = HueMode.EffectHued;
                    }

                    break;

                case ShaderHueTranslator.SHADER_SPECTRAL:
                    hueMode = HueMode.Spectral;

                    break;

                case ShaderHueTranslator.SHADER_SHADOW:
                    hueMode = HueMode.Shadow;

                    break;

                default:
                    return Fallback(texture, position, source, hue, flip, depth, mode);
            }

            SpriteEntry sp;
            int page;
            uint palette = 0;

            if ((packRef & PackSpriteMap.AnimFrame) != 0)
            {
                uint index = packRef & ~PackSpriteMap.AnimFrame;
                sp = _pack.AnimFrames[index].Sprite;
                page = _pack.AnimPageBase + sp.Page;

                if (_pack.AnimIndexed)
                {
                    flags |= SpriteInstance.FlagIndexed;
                    palette = _pack.FramePalette[index];
                }
            }
            else
            {
                bool texmap = (packRef & PackSpriteMap.Texmap) != 0;
                sp = texmap ? _pack.Texmaps[packRef & ~PackSpriteMap.Texmap] : _pack.Sprites[packRef];
                page = (texmap ? _pack.TexPageBase : 0) + sp.Page;
            }

            if (!sp.Present)
            {
                return true;
            }

            // the drawn rectangle in untrimmed sprite pixels, clipped to the pack's trimmed rectangle
            int rx0 = source.X - origin.X, ry0 = source.Y - origin.Y;
            int rx1 = rx0 + source.Width, ry1 = ry0 + source.Height;
            int ix0 = Math.Max(rx0, sp.TrimX), iy0 = Math.Max(ry0, sp.TrimY);
            int ix1 = Math.Min(rx1, sp.TrimX + sp.W), iy1 = Math.Min(ry1, sp.TrimY + sp.H);

            if (ix1 <= ix0 || iy1 <= iy0)
            {
                return true;
            }

            int w = ix1 - ix0, h = iy1 - iy0;
            int px = (int)MathF.Round(position.X) + _offsetX;
            int py = (int)MathF.Round(position.Y) + _offsetY;
            int dx = flip ? rx1 - ix1 : ix0 - rx0;
            int dy = iy0 - ry0;
            int x, y;

            if (hueMode == HueMode.Shadow)
            {
                // Batcher2D.DrawShadow shears the whole source rect; the same affine map on the trimmed sub-rect
                int fullH = ry1 - ry0;
                x = px + dx + (fullH - dy - h) / 2;
                y = py + (fullH + dy - h) / 2;
            }
            else
            {
                x = px + dx;
                y = py + dy;
            }

            if (_dynamicCount >= _dynamic.Length)
            {
                Array.Resize(ref _dynamic, _dynamic.Length * 2);
            }

            ref var inst = ref _dynamic[_dynamicCount++];
            inst.X = x;
            inst.Y = y;
            inst.Whf = SpriteInstance.PackWhf(w, h, flags | (flip ? SpriteInstance.FlagMirror : 0));
            inst.Uv = (uint)(sp.X + (ix0 - sp.TrimX)) | ((uint)(sp.Y + (iy0 - sp.TrimY)) << 16);
            inst.PageHue = (uint)page | (hueRow << 16);
            inst.Depth = MUOC.Game.Scenes.GpuDepthKey.FromD((int)MathF.Round(depth * 100f) - 50, _object.X, CaptureRank());
            if (hueMode == HueMode.Shadow)
            {
                inst.Depth = MUOC.Game.Scenes.GpuDepthKey.Shadow(inst.Depth);
            }
            inst.Light = 0;
            inst.Corners = palette;
            inst.Mode = hueMode;

            if (hueMode == HueMode.Shadow)
                GpuShadowSource.Apply(ref inst, px, py, rx1 - rx0, ry1 - ry0, ix0 - rx0, iy0 - ry0);

            if (cot)
            {
                inst.SetLightBits(SpriteInstance.LightCot);
                if (floor) inst.Light |= SpriteInstance.LightCotFloor;
                if (gradientOverride) inst.Light |= SpriteInstance.LightCotOverride;
                if (gradient && _object is Multi { IsHousePreview: true }) inst.Light |= SpriteInstance.LightCotPreview;
            }

            if (alpha < 1f)
            {
                inst.Alpha = (byte)Math.Clamp((int)(alpha * 255f + 0.5f), 1, 254);
            }

            // clip-2 depth model: captured multis and statics get the baked statics' shape (not shadows, not the water copy,
            // whose Light bits Draw sets after this)
            if (_geo && _emitKind == FallbackKind.Normal && hueMode != HueMode.Shadow)
            {
                if (_object is Multi multi)
                {
                    GeoTile(ref inst, multi, ref multi.ItemData);
                }
                else if (_object is Static stat)
                {
                    GeoTile(ref inst, stat, ref stat.ItemData);
                }
            }

            return true;
        }

        private int CaptureRank()
        {
            if (_object is not Static st || _world == null)
            {
                return RANK_ITEM;
            }

            // Replacing a baked static must keep its lane, including with effects OFF.
            Span<int> locals = stackalloc int[1];
            var chunks = _world.Chunks;
            int count = chunks.FindObject(st.X, st.Y, true, st.Z, st.OriginalGraphic, out int slot, locals, StaticMatchOrdinal(st));
            return count > 0 ? GpuDepthKey.On ? chunks.TieDataAt((uint)(chunks.FirstInstance(slot) + locals[0])).Ordinal
                : (int)(chunks.CpuInstances(slot)[locals[0]].Depth & 7) : RANK_ITEM;
        }

        internal static int StaticMatchOrdinal(Static st)
        {
            // Duplicate statics retain tile-list order in the bake. A per-object override must use
            // the same identity as its replacement's rank, rather than hiding its siblings too.
            int match = 0;
            for (var prior = st.TPrevious; prior != null; prior = prior.TPrevious)
            {
                if (prior is Static s && s.OriginalGraphic == st.OriginalGraphic && s.Z == st.Z)
                {
                    match++;
                }
            }

            return match;
        }

        private static void GeoTile(ref SpriteInstance inst, GameObject obj, ref StaticTiles td) =>
            inst.GeoTile(obj.X, obj.Y, obj.Z, td.Height, SpriteInstance.GeoShapeBits(td.IsWall, td.IsBackground, td.IsSurface, td.IsWet, td.Height));

        /// <summary>The last Render drew everything its view needs (WorldRenderer.VisibleReady).</summary>
        public bool VisibleReady => _world != null && _world.VisibleReady;

        /// <summary>
        /// Streams around the camera and renders into <paramref name="target"/> (cleared first). On FNA's device the world is
        /// submitted here, so what FNA draws into the target in this frame comes after it on the GPU. On ours it goes into the
        /// frame's command buffer (<see cref="GfxHost.SharesFrame"/>), so what lies over the world must be drawn after this call.
        /// <paramref name="streamOnly"/>: stream and upload only, leaving the target (the held frame) untouched.
        /// </summary>
        public bool Render<TSubmission>(GfxTarget target, in WorldCamera camera, bool requested, bool streamOnly = false) where TSubmission : struct
        {
            bool hasTexture = target is { IsDisposed: false } && _host.SdlGpuTextureOf(target) != IntPtr.Zero;

            if (_world == null || !hasTexture && !streamOnly || DeviceLost)
            {
                return false;
            }

            try
            {
#if MUOC_DEVTOOLS
                KeepBakedPageFixture();
#endif
                _world.RingPrefetch = Map.Map.RingPrefetch;
                _world.ExplicitTieOrder = GpuDepthKey.On;
                _world.TieOrderRequested = GpuDepthKey.Configured;
                _world.LegacyTieSource = this;
                _world.Prepare(in camera);
                if (GpuDepthKey.Collect) _scene?.ApplyBakedTieReference(_world);
    #if MUOC_DEVTOOLS
                GoldenCapture.EndGpu(DynamicInstances);
    #endif

                // Ties at equal depth go to the first instance drawn; ClassicUO's painter order gives them to the last one.
                int n = Math.Min(_dynamicCount, _world.DynamicBuffer.Length);
                var dst = _world.DynamicBuffer;

                if (n < _dynamicCount)
                {
                    if (DynamicDropped == 0)
                    {
                        Log.Warn($"GPU world: {_dynamicCount} dynamic instances, capacity {n}; the rest are not drawn");
                    }

                    DynamicDropped += _dynamicCount - n;
                }

                GameObject tieObject = null;
                uint tieBody = 0;
                Span<int> tieOne = GpuDepthKey.Collect ? stackalloc int[1] : default;
                for (int i = 0; i < n; i++)
                {
                    dst[i] = _dynamic[_dynamicCount - 1 - i];
                    if (GpuDepthKey.Collect)
                    {
                        int index = _dynamicCount - 1 - i;
                        var metadata = _tieDynamic[index];
                        var owner = _tieObjects[index];
                        if (!ReferenceEquals(owner, tieObject))
                        {
                            tieObject = owner;
                            tieBody = metadata.Owner;
                            if (owner is Static st && _world.Chunks.FindObject(st.X, st.Y, true, st.Z, st.OriginalGraphic,
                                out int slot, tieOne, StaticMatchOrdinal(st)) > 0)
                                tieBody = checked((uint)(_world.Chunks.FirstInstance(slot) + tieOne[0]) + 1);
                        }
                        _world.DynamicTieBuffer[i] = metadata with { Owner = tieBody };
                    }
                }

                if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission))
                {
                    _world.LandClip = true;
                    _world.LandClipHostReason = null;
                    _world.LandClipSamples = target?.SampleCount ?? 0;
                    var anchors = _world.DynamicLandAnchors;
                    for (int i = 0; i < n; i++) anchors[i] = _landAnchors[_dynamicCount - 1 - i];
                }
                _world.DynamicCount = n;
#if MUOC_DEVTOOLS
                DeviceFixture.GpuTraceLimits(_dynamicCount, n);
#endif
                _world.LateOpaqueFirst = LateOpaqueFirst;

                if (!TakeFrameCommands())
                {
                    return false;
                }

                // after FrameCommands, which ends the pass and may do a clear on the target
                IntPtr texture = hasTexture ? _host.SdlGpuTextureOf(target) : IntPtr.Zero;

                if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission))
                {
                    _world.LandSurfaceTarget = _host.SdlGpuTextureOf(LandSurfaceTarget);
                }

                bool ok = streamOnly
                    ? _world.Stream<TSubmission>()
                    : _world.Render<TSubmission>(texture, (uint)target.Width, (uint)target.Height, GpuTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM, false);
#if MUOC_DEVTOOLS
                RecordBakedPageFixture(ok && !streamOnly);
#endif

                if (_world.Renderer.SubmitFailures > 0)
                {
                    // e.g. VK_ERROR_DEVICE_LOST; GameController exits at the end of the frame
                    GpuDeviceLost.Report("GPU world submit", _world.Renderer.LastSubmitError);
                }

                if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission)) LandSurfaceClip.Report(true, _world.Renderer.LandClipInactiveReason, requested);
#if MUOC_DEVTOOLS
                if (typeof(TSubmission) != typeof(Uo.Render.OrdinarySubmission)) LandClipCheck.Frame(true, _world.Renderer.LandClipActive, requested);
#endif
                LogLoad();

                if (_world.Renderer.TranslucentGrowths != _loggedGrowths)
                {
                    _loggedGrowths = _world.Renderer.TranslucentGrowths;
                    if (Log.IsEnabled(LogTypes.Info))
                    {
                        Log.Info($"GPU world: translucent list grown to {_world.Renderer.MaxTranslucent} entries");
                    }
                }

                if (_world.GrowthEvents != _loggedArrayGrowths)
                {
                    // grow on demand (MUOC_GPU_GROW): one line per step, with the step's main-thread time
                    _loggedArrayGrowths = _world.GrowthEvents;
                    if (Log.IsEnabled(LogTypes.Info))
                    {
                        Log.Info($"GPU world: grown at frame {_world.Frame}: {_world.GrowthSummary()}");
                    }
                }

                if (BakeJob.TileMismatches != _loggedTileMismatches)
                {
                    // the out-of-range tint's tile reconstruction disagreed with the bake (never expected)
                    _loggedTileMismatches = BakeJob.TileMismatches;
                    Log.Warn($"GPU world: {_loggedTileMismatches} baked instances with a wrong reconstructed tile");
                }

                if (_world.OverridesDropped > 0 && Time.Ticks >= _nextDropLog)
                {
                    // the override hash or pending list, or the translucent list at its limit, was full: sprites may be missing
                    _nextDropLog = Time.Ticks + 10000;
                    Log.Warn($"GPU world: {_world.OverridesDropped} overrides or translucent entries dropped this frame");
                }

                if (DevBench.Enabled && Time.Ticks >= _nextStatsLog)
                {
                    _nextStatsLog = Time.Ticks + 5000;
                    var w = _world;
                    if (Log.IsEnabled(LogTypes.Trace))
                    {
                        Log.Trace(
                            $"GPU world: {w.ChunkCount} chunks, {w.Instances} baked + {w.DynamicDrawn} dynamic instances, {w.Renderer.DrawCalls} draws; overrides {w.OverridesApplied} applied, " +
                            $"{w.OverridesMissed} missed, {w.OverridesDropped} dropped; dynamic dropped {DynamicDropped}; translucent {w.TranslucentCount} (baked {w.BakedTranslucentCount}, cot ring {w.CotRingCount}); capture fallbacks {CaptureFallbacks}; " +
                            $"pages {w.Pages.ResidentCount}/{w.Pages.Layers} resident, {w.Pages.MissingVisible} missing, {w.Pages.TotalUploads} uploads, {w.Pages.Evictions} evictions" +
                            (w.AnimPages != null ? $"; anim pages {w.AnimPages.ResidentCount}/{w.AnimPages.Layers}, {w.AnimPages.MissingVisible} missing, {w.AnimPages.TotalUploads} uploads, {w.AnimPages.Evictions} evictions" : "") +
                            $"; chunks ready {w.Chunks.ReadyChunks} pending {w.Chunks.PendingChunks} missing near view {w.Chunks.MissingNear}; settled {w.Settled}, visible ready {w.VisibleReady}" +
                            $"; instances used {w.Chunks.Alloc.Used}/{w.Chunks.Alloc.Capacity}" + StagingDetail(w));
                    }
                }

                return ok;
            }
            catch (GpuFenceException) when (DeviceLost)
            {
                return false; // the client hears of it after the present
            }
            catch (GpuFenceException ex)
            {
                GpuDeviceLost.Report("GPU world copy retirement", ex.Message);
                return false;
            }
        }

        // For the world, which is prepared. False: asking for them showed that the device is lost, so the world must not go on.
        // The client hears of it after the present.
        private bool TakeFrameCommands()
        {
            if (_host.SharesFrame)
            {
                _world.FrameCommands = _host.FrameCommands();
            }

            return !DeviceLost;
        }

        private void ResetLandFrame(string hostReason)
        {
            if (LandSurfaceTarget == null && LandClipHostReason == hostReason) return;
            LandSurfaceTarget = null;
            LandClipHostReason = hostReason;
            ReleaseLandAnchors();
        }

        private void ResetWorldLandFrame(bool requested)
        {
            if (!requested && !_world.LandClip) return;
            string reason = requested ? LandClipHostReason : null;
            if (_world.LandClip == requested && _world.LandSurfaceTarget == IntPtr.Zero && _world.LandClipHostReason == reason) return;
            // Ordinary submission can be a resource refusal while the user's request stays enabled.
            _world.LandClip = requested;
            _world.LandSurfaceTarget = IntPtr.Zero;
            _world.LandClipHostReason = reason;
            _world.ReleaseLandAnchors();
        }

        // Scene load time (memory round 3): from the first world frame after a world is built or its facet changes (the
        // login is a facet change) until the world first settles (no chunk pending, no page queued, loading or missing).
        private string _loadWhat;
        private long _loadStartTicks, _loadLastUploadTicks;
        private int _loadFrames, _loadUploads;

        private void ArmLoadLog(string what)
        {
            _loadWhat = what;
            _loadStartTicks = 0;
            _loadFrames = 0;
        }

        private void LogLoad()
        {
            if (_loadWhat == null)
            {
                return;
            }

            var w = _world;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            int uploads = w.Pages.TotalUploads + (w.AnimPages?.TotalUploads ?? 0);

            if (_loadFrames++ == 0)
            {
                _loadStartTicks = now;
                _loadLastUploadTicks = now;
                _loadUploads = uploads;

                return;
            }

            if (uploads != _loadUploads)
            {
                _loadUploads = uploads;
                _loadLastUploadTicks = now;
            }

            if (!w.Settled)
            {
                return;
            }

            double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Log.Info(
                $"[load] GPU world settled ({_loadWhat}) after {(now - _loadStartTicks) * f:F0} ms, {_loadFrames} frames; last page upload at {(_loadLastUploadTicks - _loadStartTicks) * f:F0} ms; " +
                $"art {w.Pages.ResidentCount}/{w.Pages.Layers} resident, {w.Pages.TotalUploads} uploads" +
                (w.AnimPages != null ? $"; anim {w.AnimPages.ResidentCount}/{w.AnimPages.Layers} resident, {w.AnimPages.TotalUploads} uploads" : "") +
                LoadDetail());
            _loadWhat = null;
        }

        // Staging slot waits (memory round 3: a slot is reused only after its last copy retired): cumulative per world.
        private string LoadDetail() => StagingDetail(_world);

        private static string StagingDetail(Uo.Render.WorldRenderer w) =>
            $"; staging art {w.Pages.Slots.Summary()}" + (w.AnimPages != null ? $", anim {w.AnimPages.Slots.Summary()}" : "") +
            $"; copy fences {w.Renderer.Copies.FencesTaken} taken, {w.Renderer.Copies.PendingFences} pending";

        private uint _nextStatsLog, _nextDropLog;
        private int _loggedGrowths, _loggedTileMismatches, _loggedArrayGrowths;

        private void ReleaseLandAnchors()
        {
            if (_landAnchors == null) return;
            BufferPool.Return(_landAnchors);
            _landAnchors = null;
        }

        bool ISubmitReceiver.WantsFence => _world != null && _world.Renderer.WantsFence;

        void ISubmitReceiver.Submitted(IntPtr fence)
        {
            try
            {
                _world?.Renderer.FrameSubmitted(fence);
            }
            catch (GpuFenceException) when (DeviceLost)
            {
                // the host is in the middle of its submit; the client hears of it after the present
            }
        }

        public void Dispose()
        {
            ReleaseLandAnchors();
            DisposeWorld();
            _failedFacet = -1; // the next world may be on another device
        }

        /// <summary>After <see cref="Dispose"/>: the world of the facet that was drawn last, on the device of <paramref name="next"/>, which the
        /// host takes over after that (<see cref="GfxHost.Recreate"/>).</summary>
        /// <returns>Null, or why there is none.</returns>
        internal string MakeAgain(GfxHost next)
        {
            GfxHost host = _host;
            _host = next;
            _makesAgain = true;

            try
            {
                return TryEnsureFacet(_pack?.Facet ?? 0, out string error) ? null : error ?? $"the device was lost while the GPU world was made: {next.Gfx.LostReason}";
            }
            finally
            {
                _host = host;
                _makesAgain = false;
            }
        }

        /// <summary>Detaches the world before disposing it: if its teardown throws (a failed drain after device loss), the
        /// caller's catch must not reach the same world again. WorldRenderer.Dispose is one-shot as well.</summary>
        private void DisposeWorld()
        {
#if MUOC_DEVTOOLS
            ClearBakedPageFixture();
            ClearParityMapFixture();
#endif
            var world = _world;
            _world = null;

            try
            {
                if (DeviceLost)
                {
                    world?.Renderer.HostLostDevice();
                }

                world?.Dispose(); // waits for the GPU and releases the fences
            }
            catch (GpuFenceException) when (DeviceLost)
            {
                // the client hears of it after the present
            }
            finally
            {
                if (_receives)
                {
                    _host.SubmitReceiver = null;
                    _receives = false;
                }
            }
        }
    }
}
