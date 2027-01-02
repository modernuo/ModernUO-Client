// Uo.Render sprite shader: vertex pulling from a storage buffer of 32-byte instances.
//
// SDL_GPU (D3D12/DXIL) register conventions, see SDL_CreateGPUShader in SDL_gpu.h:
//   vertex:   t[n] space0 = sampled textures, then storage textures, then storage buffers
//             s[n] space0 = samplers, b[n] space1 = uniform buffers
//   fragment: t[n] space2 / s[n] space2, b[n] space3
// SPIR-V (Vulkan) uses the same numbers as descriptor set = space, binding = register; sampled textures are combined
// image samplers, so each texture and its sampler share a binding ([[vk::combinedImageSampler]], ignored for DXIL).
// Metal gets text that SPIRV-Cross makes from a SPIR-V of its own (METAL defined): [[buffer(n)]] = the uniform buffers, then the
// storage buffers, [[texture(n)]] and [[sampler(n)]] = the sampled textures. The numbers are in Uo.Render.csproj.
//
// Instance layout (must match SpriteInstance in GpuTypes.cs):
//   int  x, y      world pixel of the quad's top-left (for stretched land: tile anchor)
//   uint whf       w (12 bits) | h (12 bits) << 12 | flags (8 bits) << 24
//   uint uv        u | v << 16 (atlas pixels)
//   uint pageHue   logical page | hue row << 16
//   uint depth     integer depth key (bigger = nearer); camera-relative in the shader
//   uint light     FLAG_LIT: 4 x u8 per-corner light (stretched land), 170 = 1.0;
//                  otherwise byte 0 = 255 - alpha (0 = opaque), bits 8-9 hue mode (MODE_*), 10-11 blend (with
//                  LIGHT_ADDITIVE as bit 2: InstanceBlend), 12-15 LIGHT_* bits, 16-31 rotation (u16 turns) when
//                  LIGHT_ROTATED, or the trim offset (x, y bytes) when LIGHT_WOBBLE; FLAG_ZTEST statics: the tile's low
//                  bytes (x, y) for the out-of-range tint
//   uint corners   4 x s8 per-corner z (stretched land), corner order top,right,left,bottom; FLAG_INDEXED: palette id;
//                  FLAG_ZTEST statics: (u8)z | height << 8 | Z_* bits << 16; FLAG_ZTEST flat land: (u8)z | Z_LAND << 16;
//                  FLAG_DEFORM (dynamic): bits 16-23 s8 top-edge shear, 24-31 source rows (0 = h)
//
// Two draws share the instance buffer: pass 0 (opaque, depth write) walks the visible chunk table and skips translucent
// instances; pass 1 (premultiplied blend, depth test only) draws the frame table's back-to-front list of translucent
// instance indices. A per-frame override hash (instance index -> alpha / hidden / highlight hue) applies to both; its alpha
// replaces the instance's (translucent statics bake alpha 178) unless OV_KEEPALPHA.
//
// ClassicUO's max-Z / roof hiding and its circle of transparency (shader mode) are uniforms tested per FLAG_ZTEST
// instance, so the steady state needs no per-sprite overrides. Circle of transparency: an opaque instance it applies to
// is drawn by the opaque pass with the circle cut out, and again by the translucent pass (the host lists it) for the
// faded ring only; a translucent one gets the whole effect in the translucent pass (IsometricWorld.fx PixelShader_Hue).

#define FLAG_HUED     1u
#define FLAG_PARTIAL  2u
#define FLAG_STRETCH  4u
#define FLAG_LIT      8u
#define FLAG_MIRROR   16u     // flip the rect horizontally (mirrored anim directions)
#define FLAG_INDEXED  32u     // Indexed8 anim page: AnimIdx array + palette lookup, manual filtering
#define FLAG_ZTEST    64u     // baked land / static: max-Z, roof and circle-of-transparency uniforms apply
#define FLAG_DEFORM   128u    // seated-character section: sheared top edge, source rows != h (Batcher2D.DrawCharacterSitted)
#define FLAG_SHARP    0x100u  // set by the vertex shader from the Sharp uniform
#define FLAG_UNPREMUL 0x200u  // FormatFlags bit 0 << 9
#define FLAG_GRAYTOL  0x400u  // FormatFlags bit 1 << 9
#define FLAG_TILE     0x800u  // zoomed out, baked 44x44 tile (land or floor/water static diamond, or FLAG_STRETCH texmap): SampleTile
#define FLAG_ADDITIVE 0x1000000u // hueFlags.y: additive output (alpha 0 under the premultiplied blend)
#define FLAG_ALPHA_TIE 0x2000000u // GEO late alpha: exclude saturated depths from the inclusive tie exception
#define FLAG_SHADOW_SOURCE 0x4000000u // gpu_shadow_source_parity: inset point samples inside the packed atlas crop
// hueFlags.y bits 12-15: mode, 16-23: alpha
#define MODE_NORMAL   0u
#define MODE_SPECTRAL 1u
#define MODE_SHADOW   2u
#define MODE_EFFECT   3u
#define OV_HIDDEN     1u
#define OV_HIGHLIGHT  2u
#define OV_FORCESHOW  4u      // ignore the max-Z / roof test (an object still fading out)
#define OV_KEEPALPHA  8u      // keep the instance's alpha (highlight only)
#define LIGHT_COT     0x1000u
#define LIGHT_ROTATED 0x2000u
#define LIGHT_ADDITIVE 0x4000u
#define LIGHT_WOBBLE  0x8000u // animated-water copy: scaled by WaterScale about the untrimmed top-left
#define Z_LAND        1u
#define Z_ROOF        2u
#define Z_COTCAPABLE  4u      // Static._canBeTransparent
#define Z_NOCOT       8u      // trees and foliage stay opaque inside the circle
#define Z_GEOWALL     16u     // clip-2 depth model: tiledata Wall (vertical faces on the tile's back edges)
#define LIGHT_GEOMOB  0xA000u // ROTATED | WOBBLE together: a mobile layer with its composite's anchor (SpriteInstance.GeoMobile)
// clip-2 depth model classes (GeoDepth.cs mirrors the maths)
#define GEO_LINEAR    0u      // depth interpolated per vertex (land planes, and the key fallback)
#define GEO_BOX       1u      // static over its tile: max(back edges, min(top plane, tile centre plane))
#define GEO_WALL      2u      // vertical faces on the tile's back edges
#define GEO_MOBILE    3u      // mobile composite: billboard through the tile centre, ground plane below, own tile's front faces
#define GEO_FLAT      4u      // flat static (height 0, background or surface): its plane, lowered by FLAT_DROP like land,
                              // never behind its tile's back edges (render-order-1, GeoDepth.FlatFloored)
#define GEO_FLATWET   5u      // wet flat with wet_surface_depth on: its plane, lowered by WET_DROP (no floor)
#define GEO_LAND      6u      // flat land: GEO_LINEAR's plane, never behind its tile's back edges (GeoDepth.Land)
#define Z_GEOFLAT     32u
#define Z_GEOBURIED   64u     // a non-flat static whose top is at or under its tile's land: lowered by FLAT_DROP like the flats
#define Z_GEOTILE     128u    // a dynamic art instance (item, multi, captured static) in the statics' shape layout (SpriteInstance.GeoTile)
#define FLAT_DROP     1.5     // flats sit FLAT_DROP tile sums back: a mobile's lower rows beat the floors they hang over
#define Z_GEOWET      256u    // a wet flat (water; SpriteInstance.ZGeoWet, Corners bit 24)
#define DM_WET        2u      // FrameUniforms.DepthModelWet (switch wet_surface_depth): wet flats drop WET_DROP, not FLAT_DROP
#define WET_DROP      0.1     // GeoDepth.WetDrop: water above a mobile cuts it near the true waterline
#define GEO_ZBIAS     2e-3    // GeoDepth.ZBias: ties (one plane) go to the higher object
#define GEO_RANKBIAS  2.5e-4  // GeoDepth.RankBias: baked land / statics, then the key's rank (insertion order at equal tile and z)
#define Z_FLOOR       512u    // a floor (SpriteInstance.ZFloor, Corners bit 25): faint inside the circle, not gone
#define COT_GRADIENT 4u
#define COT_OVERRIDE 8u
#define COT_PREVIEW 16u
#define COT_FLOOR 32u
#define COT_FLOOR_ALPHA (102.0 / 255.0) // CotGradient.FloorAlpha
#define COT_FLOOR_ABOVE 10             // CotGradient.FloorAbove
#define COT_FLOOR_BELOW 10             // CotGradient.FloorBelow
#define LIGHT_COT_FLOOR 0x20000000u
#define LIGHT_COT_PREVIEW 0x40000000u
#define LIGHT_COT_OVERRIDE 0x80000000u
#define COT_NONE      0u
#define COT_HOLE      1u      // opaque pass: cut the circle out
#define COT_RING      2u      // translucent pass, opaque instance: only the faded ring
#define COT_FULL      3u      // translucent instance: hole + ring
// BC7 perturbs exact grays by a few levels; ClassicUO's partial-hue test is r == g == b on 5-bit source colours,
// so BC7 packs use a small tolerance (GrayTolerance uniform, set by the renderer).

// Metal only, so that the other formats keep their bytes. SDL compiles the text with Metal's defaults, which allow a * b + c in one
// rounding, in one program and not in the next. The land surface, the land's colour and the objects are separate programs that must
// cover the same pixels, so the position is computed as written (precise) and marked invariant (SPIR-V decoration 18).
// The depth key needs neither: every step of it is exact in a float.
#ifdef METAL
#define INVARIANT [[vk::ext_decorate(18)]]
#define PRECISE precise
#else
#define INVARIANT
#define PRECISE
#endif

// The atlas page is interpolated: sampling rounds it, a cut to an integer does not, and a chip may give 4.9999998 for 5. Added
// for Metal only, where no chip has been tried.
#ifdef METAL
#define PAGE(z) ((int)((z) + 0.5))
#else
#define PAGE(z) ((int)(z))
#endif

struct Instance
{
    int  x;
    int  y;
    uint whf;
    uint uv;
    uint pageHue;
    uint depth;
    uint light;
    uint corners;
};

StructuredBuffer<Instance> Instances  : register(t0, space0);
// Frame table: [0, ChunkCount) chunk entries (x = first instance in Instances, y = running instance count before this
// chunk); [TransBase, ...) translucent pass (x = instance index); [OverrideBase, + OverrideMask + 1) override hash
// (x = instance index + 1, 0 = empty; y = alpha | flags << 8 | hue row << 16), linear probing.
StructuredBuffer<uint2>    FrameTable : register(t1, space0);
StructuredBuffer<uint>     PageTable  : register(t2, space0); // logical page -> physical layer (0xFFFFFFFF = not resident)

#ifdef TIE_ORDER
struct TieEntry { uint instance; int primary; uint order; uint owner; };
StructuredBuffer<TieEntry> TieEntries : register(t3, space0);
cbuffer TieFrame : register(b1, space1) { uint TieBase; int TieCamera; uint TiePad0; uint TiePad1; };
#endif

#ifdef LAND_CLIP
StructuredBuffer<float> LandAnchors : register(t3, space0);
cbuffer LandFrame : register(b1, space1)
{
    uint LandDynamicFirst;
    uint LandPass; // 0 objects, 1 original land color, 2 geometric surface
    float LandCameraQ;
    uint LandDynamicCount;
};
#endif

cbuffer Frame : register(b0, space1)
{
    int2   CamPx;
    float2 CamFrac;
    float2 Scale;
    float2 InvViewport;
    uint   CamDepth;
    uint   ChunkCount;
    float  InvAtlas;
    float  DepthScale;
    uint   Sharp;      // 1 = scale >= 1: sharp-bilinear (stable at fractional scales); 0 = trilinear (zoomed out)
    float  AtlasSize;
    uint   FormatFlags; // 1 = un-premultiply filtered edges (RGBA8/16-bit), 2 = partial-hue gray tolerance (BC7)
    float  GrayTolerance; // partial-hue gray test tolerance when FLAG_GRAYTOL (BC7)
    float  AnimAtlasSize;  // Indexed8 anim page side
    float  InvAnimAtlas;
    uint   OverrideMask;   // hash slots - 1; 0 = no overrides
    uint   OverrideBase;
    uint   TransBase;
    uint   Pass;
    int    MaxZ;           // statics with z >= MaxZ are hidden (ZFlags & 1)
    int    MaxGroundZ;     // land with z > MaxGroundZ is hidden
    uint   ZFlags;         // 1 = max-Z test on, 2 = hide roofs
    int    CotZ;           // circle of transparency: player z + 5 (Static.TransparentTest)
    float  CotCenterX;     // target pixels
    float  CotCenterY;
    float  CotRadius;      // target pixels, 0 = off
    uint   TintRow;        // hue row + 1 applied whole-sprite to FLAG_ZTEST instances (death screen), 0 = none
    float  WaterScaleX;    // LIGHT_WOBBLE scale (ClassicUO's animated water), 1 = off
    float  WaterScaleY;
    uint   RangeTintRow;   // out-of-range hue row + 1 for FLAG_ZTEST instances beyond RangeDist of (RangeX, RangeY), 0 = off
    int    RangeX;         // player tile (ClassicUO World.RangeSize)
    int    RangeY;
    int    RangeDist;      // ClientViewRange
    uint   DepthModel;     // clip-2: 1 = geometric per-pixel depth (PSMainGeo pipelines), 0 = the depth key
    float  GeoOff;         // CamPx.y / 22 - the tile sum CamDepth was made from
    float  GeoScale;       // tile-sum units -> target depth
    uint   WorldModes; // bit 0: option A; bit 1: full-disk CoT Gradient; bit 2: the floor the player stands on fades too
};

#define LateOpaqueFirst (WorldModes & 1u)
#define CotGradient ((WorldModes >> 1) & 1u)
#define CotStandingFloor ((WorldModes >> 2) & 1u)

[[vk::combinedImageSampler]] Texture2DArray<float4> Atlas    : register(t0, space2);
[[vk::combinedImageSampler]] SamplerState           AtlasSmp : register(s0, space2);
[[vk::combinedImageSampler]] Texture2D<float4>      HueLut   : register(t1, space2);
[[vk::combinedImageSampler]] SamplerState           HueSmp   : register(s1, space2);
// Indexed8 anim pages (R8_UINT palette indices; Load only, the sampler is unused) and the palettes.bin table
// (u16 B5G5R5A1 entries, palette p entry i at byte (p*256 + i)*2). Storage buffers follow the sampled textures.
[[vk::combinedImageSampler]] Texture2DArray<uint>   AnimIdx  : register(t2, space2);
[[vk::combinedImageSampler]] SamplerState           AnimSmp  : register(s2, space2);
#if defined(TIE_ORDER) && !defined(TIE_OPAQUE)
[[vk::combinedImageSampler]] Texture2D<uint> OpaqueWinner : register(t3, space2);
[[vk::combinedImageSampler]] SamplerState WinnerSampler : register(s3, space2);
ByteAddressBuffer Palettes : register(t4, space2);
StructuredBuffer<TieEntry> WinnerEntries : register(t5, space2);
#elif defined(LAND_CLIP) && !defined(LAND_SURFACE)
[[vk::combinedImageSampler]] Texture2D<float> LandSurface : register(t3, space2);
[[vk::combinedImageSampler]] SamplerState LandSampler : register(s3, space2);
ByteAddressBuffer Palettes : register(t4, space2);
#else
ByteAddressBuffer Palettes : register(t3, space2);
#endif

struct VSOut
{
    INVARIANT float4 pos : SV_Position;
#ifdef TIE_ORDER
    nointerpolation uint4 tie : TEXCOORD12; // order, owner, signed primary bits, late/shadow policy
#endif
    float3 uvw : TEXCOORD0;
    nointerpolation uint2 hueFlags : TEXCOORD1; // x = hue row | palette id << 16, y = flags | mode << 12 | alpha << 16
    float  light : TEXCOORD2;
    nointerpolation float atlasSize : TEXCOORD3; // the fragment stage can't read the vertex cbuffer (space1)
    nointerpolation float grayTol : TEXCOORD4;
    nointerpolation float4 cot : TEXCOORD5; // centre (target px), radius, COT_* mode
    nointerpolation float4 rect : TEXCOORD6; // FLAG_TILE: the sprite's atlas rect in texels (x0, y0, x1, y1)
#ifdef GEO
    // clip-2 depth model (GEO variant only): camera-relative world pixel, the per-vertex depth of GEO_LINEAR, and the class
    // parameters (x = class, y/z/w as GeoDepth: north vertex column / top-diamond north row / tile sum, or anchor column /
    // centre row / billboard sum), bias and scale
    float2 geoW : TEXCOORD7;
    float  geoLin : TEXCOORD8;
    nointerpolation float4 geoP : TEXCOORD9;
    nointerpolation float2 geoB : TEXCOORD10; // x = bias, y = GeoScale
#endif
#ifdef LAND_CLIP
    float landQ : TEXCOORD11;
#endif
};

// Must match the linear sampler's max_lod (Renderer.cs _samplerLinear).
#define LINEAR_MAX_LOD 1.5

static const uint Corner[6] = { 0, 1, 2, 2, 1, 3 };
static const float2 Diamond[4] = { float2(22, 0), float2(44, 22), float2(0, 22), float2(22, 44) };

// Must match OverrideEntry.Hash in GpuTypes.cs.
// Compatibility fields, mirrored by TieDepth; the explicit shader never decodes them.
#define LEGACY_DEPTH_RANK_MASK 7u
#define LEGACY_DEPTH_SECONDARY_MASK 127u

uint OverrideHash(uint i)
{
    i ^= i >> 16;
    i *= 0x7FEB352Du;
    i ^= i >> 15;
    return i;
}

VSOut Collapsed()
{
    VSOut o;
    o.pos = float4(-2, -2, 0, 1);
#ifdef TIE_ORDER
    o.tie = 0;
#endif
#ifdef LAND_CLIP
    o.landQ = -32768;
#endif
    o.uvw = 0; o.hueFlags = 0; o.light = 0; o.atlasSize = 1; o.grayTol = 0; o.cot = 0; o.rect = 0;
#ifdef GEO
    o.geoW = 0; o.geoLin = 0; o.geoP = 0; o.geoB = 0;
#endif
    return o;
}

bool CotEligible(Instance inst)
{
    uint flags = inst.whf >> 24;
    if (CotRadius <= 0 || (flags & FLAG_LIT) != 0) return false;
    if ((flags & FLAG_ZTEST) == 0) return (inst.light & LIGHT_COT) != 0;
    uint zb = (inst.corners >> 16) & 0xFFu;
    if ((flags & FLAG_STRETCH) != 0 || (zb & Z_LAND) != 0) return false;
    int z = (int)(inst.corners << 24) >> 24;
    int height = (int)((inst.corners >> 8) & 0xFFu);
    // Trees/foliage retain today's CPU Gradient selection; Z_NOCOT belongs to the other circle only.
    return (CotGradient != 0 ? z < MaxZ && !((ZFlags & 2u) != 0 && (zb & Z_ROOF) != 0) : (zb & Z_NOCOT) == 0)
        && (z > CotZ - height && (z <= CotZ || (zb & Z_COTCAPABLE) != 0)
            || CotStandingFloor != 0 && ((inst.corners >> 16) & Z_FLOOR) != 0 && z > CotZ - COT_FLOOR_BELOW && z <= CotZ);
}

// Of an eligible instance: a floor up to the player's head keeps COT_FLOOR_ALPHA inside the circle; one above it goes, as it
// would cover the player.
bool CotFloor(Instance inst)
{
    if (((inst.whf >> 24) & FLAG_ZTEST) == 0) return (inst.light & LIGHT_COT_FLOOR) != 0;
    return ((inst.corners >> 16) & Z_FLOOR) != 0 && ((int)(inst.corners << 24) >> 24) <= CotZ + COT_FLOOR_ABOVE;
}

float GradientScalar(float2 samplePoint, float2 centre, float radius)
{
    if (radius <= 0) return 1.0;
    float2 d = samplePoint - centre;
    precise float r = sqrt(saturate(dot(d, d) / (radius * radius)));
    precise float g = r * r * r * 255.0;
    return floor(g) / 255.0;
}

bool CotPassMatches(bool translucent, uint cotMode, uint pass)
{
    return translucent == (pass != 0) || (cotMode & 3u) == COT_RING;
}

uint CotModeOf(Instance inst, inout uint alpha, uint mode, uint blendLo, uint pass, out bool translucent)
{
    uint flags = inst.whf >> 24;
    bool zTest = (flags & FLAG_ZTEST) != 0;
    bool cot = CotEligible(inst);
    bool preview = CotGradient != 0 && cot && !zTest && (inst.light & LIGHT_COT_PREVIEW) != 0;
    bool opacityOverride = mode == MODE_SPECTRAL || mode == MODE_SHADOW || (!zTest && (inst.light & LIGHT_COT_OVERRIDE) != 0);
    if (CotGradient != 0 && cot && alpha != 0u && (zTest || preview && !opacityOverride)) alpha = 255u;
    translucent = alpha < 255u || mode == MODE_SPECTRAL || mode == MODE_SHADOW || ((flags & FLAG_LIT) == 0 && (inst.light & LIGHT_ADDITIVE) != 0) || blendLo != 0u || preview;
    if (!cot) return COT_NONE;
    uint result = translucent ? COT_FULL : (pass != 0 ? COT_RING : COT_HOLE);
    if (CotFloor(inst)) result |= COT_FLOOR;
    if (CotGradient != 0) result |= COT_GRADIENT | (opacityOverride ? COT_OVERRIDE : 0u) | (preview ? COT_PREVIEW : 0u);
    return result;
}

VSOut VSMain(uint vid : SV_VertexID, uint iid : SV_InstanceID)
{
    uint gi;
#ifdef TIE_ORDER
    TieEntry tieEntry = TieEntries[TieBase + iid];
    if (tieEntry.order == 0u) return Collapsed();
    gi = tieEntry.instance;
#else
    if (Pass != 0)
    {
        gi = FrameTable[TransBase + iid].x;
    }
    else
    {
        // Which visible chunk does this instance belong to? Binary search the running counts.
        uint lo = 0, hi = ChunkCount;
        while (hi - lo > 1)
        {
            uint mid = (lo + hi) >> 1;
            if (FrameTable[mid].y <= iid) lo = mid; else hi = mid;
        }
        uint2 ce = FrameTable[lo];
        gi = ce.x + (iid - ce.y);
    }
#endif
    Instance inst = Instances[gi];

    uint flags = inst.whf >> 24;
    uint hueRow = inst.pageHue >> 16;
    bool lit = (flags & FLAG_LIT) != 0;
    uint alpha = lit ? 255u : 255u - (inst.light & 0xFFu);
    uint mode = lit ? MODE_NORMAL : (inst.light >> 8) & 0x3u;
    // effect blends other than normal draw in the translucent pass; Screen (LIGHT_ADDITIVE alone) outputs alpha 0 under the
    // premultiplied blend, the others get their own pipeline (the host splits the sorted list into runs)
    uint blendLo = lit ? 0u : (inst.light >> 10) & 0x3u;
    uint lbits = lit ? 0u : inst.light & 0xF000u;
#ifdef GEO
    // clip-2: a mobile layer's anchor rides in the ROTATED | WOBBLE combination; it is neither. The host stamps it only
    // with depth_model on, when this variant draws.
    bool geoMob = (lbits & LIGHT_GEOMOB) == LIGHT_GEOMOB;
    if (geoMob)
        lbits &= ~LIGHT_GEOMOB;
#endif
    bool forceShow = false;
    bool highlighted = false;
    if (OverrideMask != 0)
    {
        uint h = OverrideHash(gi);
        [loop] for (uint p = 0; p < 8; p++)
        {
            uint2 e = FrameTable[OverrideBase + ((h + p) & OverrideMask)];
            if (e.x == 0) break;
            if (e.x == gi + 1)
            {
                uint ovFlags = (e.y >> 8) & 0xFFu;
                alpha = (ovFlags & OV_HIDDEN) != 0 ? 0u : (ovFlags & OV_KEEPALPHA) != 0 ? alpha : (e.y & 0xFFu);
                forceShow = (ovFlags & OV_FORCESHOW) != 0;
                if (ovFlags & OV_HIGHLIGHT)
                {
                    highlighted = true;
                    hueRow = e.y >> 16;
                    flags = (flags | FLAG_HUED) & ~FLAG_PARTIAL;
                }
                break;
            }
        }
    }
    // ClassicUO's roof / max-Z hiding (FillGameObjectList: land above _maxGroundZ, statics at or above _maxZ, roofs
    // when _noDrawRoofs) and Static.TransparentTest for the circle of transparency.
    uint cotMode = COT_NONE;
    bool zTest = (flags & FLAG_ZTEST) != 0;
    bool zLand = (flags & FLAG_STRETCH) != 0 || ((inst.corners >> 16) & Z_LAND) != 0;
    int z = (int)(inst.corners << 24) >> 24;
#ifdef LAND_CLIP
    bool land = zTest && zLand;
    if ((LandPass != 0) != land) return Collapsed();
#endif
    // ApplyMeshHue: out of range (NoColorObjectsOutOfRange), else the death screen's gray; a highlight wins over both
    uint tint = TintRow;
    if (zTest && RangeTintRow != 0 && !highlighted)
    {
        // must match SpriteInstance.Tile (GpuTypes.cs)
        int a, b;
        if (zLand)
        {
            // baked land sits exactly on its tile: X = (x - y)·22 - 22, Y = (x + y)·22 - 22 - z·4 (stretched: no z term)
            int zt = (flags & FLAG_STRETCH) != 0 ? 0 : z;
            a = inst.x + 33;
            b = inst.y + 33 + zt * 4;
        }
        else
        {
            // statics: the untrimmed art is centred on x = (tx - ty)·22 and ends at y = (tx + ty)·22 - z·4 + 22; the
            // estimate is corrected to the tile's low bytes below
            a = inst.x + (int)((inst.whf & 0xFFFu) >> 1) + 11;
            b = inst.y + (int)((inst.whf >> 12) & 0xFFFu) + z * 4 - 11;
        }
        int d = (a >= 0 ? a : a - 21) / 22, s = (b >= 0 ? b : b - 21) / 22;
        int tx = (s + d) >> 1, ty = (s - d) >> 1;
        if (!zLand)
        {
            tx += (int)((((inst.light >> 16) - (uint)tx + 128u) & 0xFFu)) - 128;
            ty += (int)((((inst.light >> 24) - (uint)ty + 128u) & 0xFFu)) - 128;
        }
        int dx = tx - RangeX, dy = ty - RangeY;
        if (max(abs(dx), abs(dy)) > RangeDist)
            tint = RangeTintRow;
    }
    if (zTest && tint != 0 && !highlighted)
    {
        hueRow = tint - 1;
        flags = (flags | FLAG_HUED) & ~FLAG_PARTIAL;
    }
    if (zTest && (ZFlags & 1u) != 0 && !forceShow)
    {
        if (zLand ? z > MaxGroundZ : z >= MaxZ || ((ZFlags & 2u) != 0 && ((inst.corners >> 16) & Z_ROOF) != 0))
            alpha = 0u;
    }
    bool translucent;
    cotMode = CotModeOf(inst, alpha, mode, blendLo, Pass, translucent);
    uint layer = PageTable[inst.pageHue & 0xFFFF];
    // Not resident, hidden, or the other pass's (an opaque instance's circle-of-transparency ring is the translucent
    // pass's too): collapse to a degenerate triangle.
#ifdef LAND_SURFACE
    if (layer == 0xFFFFFFFFu || alpha == 0u)
#else
    if (layer == 0xFFFFFFFFu || alpha == 0u || !CotPassMatches(translucent, cotMode, Pass))
#endif
        return Collapsed();

    VSOut o;
    uint c = Corner[vid];
    float2 cxy = float2(c & 1, c >> 1);
    float w = inst.whf & 0xFFF;
    float h = (inst.whf >> 12) & 0xFFF;

    float2 local;
    float light = 1.0;
    if (flags & FLAG_STRETCH)
    {
        int z = (int)(inst.corners << (24 - 8 * c)) >> 24; // sign-extend byte c
        local = Diamond[c] - float2(0, z * 4);
    }
    else if (mode == MODE_SHADOW)
    {
        // Batcher2D.DrawShadow: half height, top edge sheared right by the half height, raised 10 px.
        float hh = h * 0.5;
        local = float2(cxy.x * w + (1.0 - cxy.y) * hh, hh - 10.0 + cxy.y * hh);
    }
    else
    {
        local = cxy * float2(w, h);
    }
    float srcH = h;
    if (flags & FLAG_DEFORM)
    {
        // Batcher2D.DrawCharacterSitted section: the top edge is shifted by the shear, the bottom edge stays; the quad
        // samples srcH texture rows over its h screen rows
        local.x += (float)((int)(inst.corners << 8) >> 24) * (1.0 - cxy.y);
        uint rows = inst.corners >> 24;
        srcH = rows != 0u ? (float)rows : h;
    }
    if (lbits & LIGHT_WOBBLE)
    {
        // View.DrawStatic's water copy: Batcher2D scales about the untrimmed top-left, which is trim pixels up-left of
        // the instance's (trimmed) corner
        float2 trim = float2((inst.light >> 16) & 0xFFu, inst.light >> 24);
        float2 ws = float2(WaterScaleX, WaterScaleY);
        local = trim * (ws - 1.0) + local * ws;
    }
    if (lbits & LIGHT_ROTATED)
    {
        // Batcher2D.SetVertex with origin 0: x' = cos x - sin y, y' = sin x + cos y about the quad's top-left
        float sn, cs;
        sincos((inst.light >> 16) * (6.28318530718 / 65536.0), sn, cs);
        local = float2(cs * local.x - sn * local.y, sn * local.x + cs * local.y);
    }
    if (lit)
        light = ((inst.light >> (8 * c)) & 0xFF) / 170.0;
    bool indexed = (flags & FLAG_INDEXED) != 0;

    PRECISE float2 world = float2(int2(inst.x, inst.y) - CamPx) - CamFrac + local;
#ifdef GEO
    {
        // clip-2 geometric depth: X + Y of the visible 3D surface point (bigger = nearer); see GeoDepth.cs
        float2 wc = float2(int2(inst.x, inst.y) - CamPx) + local;
        o.geoW = wc;
        o.geoP = 0;
        o.geoB = float2(0, GeoScale);
        o.geoLin = (float)(int)(inst.depth - CamDepth) / 12800.0 + 0.5; // key fallback: about x + y + 0.5 + z / 100
        if (flags & FLAG_STRETCH)
        {
            // each corner is a world point: its tile sum is exact, and the triangles are planar
            static const float CornerSum[4] = { 0, 1, 1, 2 };
            o.geoLin = (float)(inst.y - CamPx.y + 22) / 22.0 + CornerSum[c] + GeoOff - FLAT_DROP;
            o.geoB.x = (z - 2) * GEO_ZBIAS + (inst.depth & LEGACY_DEPTH_RANK_MASK) * GEO_RANKBIAS;
        }
        else if (zTest && zLand)
        {
            o.geoLin = (wc.y + 22.0 + 4.0 * z) / 22.0 + GeoOff - FLAT_DROP;
            o.geoB.x = (z - 2) * GEO_ZBIAS + (inst.depth & LEGACY_DEPTH_RANK_MASK) * GEO_RANKBIAS;
            // render-order-1: the floor's reference, the tile's north vertex (must match SpriteInstance.Tile: flat land's
            // tile is exact from its trimmed X/Y and z)
            int d = (inst.x + 33 >= 0 ? inst.x + 33 : inst.x + 33 - 21) / 22;
            int s = (inst.y + 33 + z * 4 >= 0 ? inst.y + 33 + z * 4 : inst.y + 33 + z * 4 - 21) / 22;
            int tx = (s + d) >> 1, ty = (s - d) >> 1;
            float ny = (float)((tx + ty) * 22 - 22 - 4 * z - CamPx.y);
            o.geoP = float4(GEO_LAND, (float)((tx - ty) * 22 - CamPx.x), ny, (ny + 22.0 + 4.0 * z) / 22.0 + GeoOff);
        }
        else if (zTest || (mode != MODE_SHADOW && !lit && !indexed && (flags & FLAG_DEFORM) == 0 && !geoMob && ((inst.corners >> 16) & Z_GEOTILE) != 0))
        {
            // baked statics, and dynamic art the host gave the same layout (Z_GEOTILE; it never sets FLAG_ZTEST, so the
            // max-Z, roof and circle-of-transparency tests above stay off for it)
            // must match SpriteInstance.Tile (GpuTypes.cs): the static's tile from its rectangle and low bytes
            int a = inst.x + (int)((inst.whf & 0xFFFu) >> 1) + 11;
            int b = inst.y + (int)((inst.whf >> 12) & 0xFFFu) + z * 4 - 11;
            int d = (a >= 0 ? a : a - 21) / 22, s = (b >= 0 ? b : b - 21) / 22;
            int tx = (s + d) >> 1, ty = (s - d) >> 1;
            tx += (int)((((inst.light >> 16) - (uint)tx + 128u) & 0xFFu)) - 128;
            ty += (int)((((inst.light >> 24) - (uint)ty + 128u) & 0xFFu)) - 128;
            int height = (int)((inst.corners >> 8) & 0xFFu);
            bool wall = ((inst.corners >> 16) & Z_GEOWALL) != 0;
            bool flat = ((inst.corners >> 16) & Z_GEOFLAT) != 0;
            float nx = (float)((tx - ty) * 22 - CamPx.x);
            float ny = (float)((tx + ty) * 22 - 22 - 4 * z - CamPx.y);
            float sum = (ny + 22.0 + 4.0 * z) / 22.0 + GeoOff;
            // wet_surface_depth: a wet flat drops WET_DROP instead of FLAT_DROP, with no floor
            bool wetFlat = flat && (DepthModel & DM_WET) != 0 && ((inst.corners >> 16) & Z_GEOWET) != 0;
            o.geoP = float4(wall ? GEO_WALL : wetFlat ? GEO_FLATWET : flat ? GEO_FLAT : GEO_BOX, nx, ny - 4.0 * height, sum);
            o.geoB.x = (wall ? 0.02 : 0.0) + z * GEO_ZBIAS + (inst.depth & LEGACY_DEPTH_RANK_MASK) * GEO_RANKBIAS;
            if (((inst.corners >> 16) & Z_GEOBURIED) != 0)
                o.geoB.x -= FLAT_DROP;
        }
        else if (geoMob)
        {
            int adx = (int)(inst.light << 4) >> 20;
            int ady = (int)(inst.corners << 4) >> 20;
            int mz = (int)((((inst.light >> 28) | ((inst.corners >> 28) << 4)) & 0xFFu) << 24) >> 24;
            float ax = (float)(inst.x + adx - CamPx.x);
            float cy = (float)(inst.y + ady - CamPx.y) + 3.0; // MobileView's anchor is posY + 19: 3 rows above the centre
            o.geoP = float4(GEO_MOBILE, ax, cy, (cy + 22.0 + 4.0 * mz) / 22.0 + GeoOff);
            o.geoB.x = 0.01 + mz * GEO_ZBIAS;
        }
    }
#endif
    PRECISE float2 ndc = world * Scale * 2.0 * InvViewport;
    // Late effects/translucent bodies accept any opaque X/rank lane at equal primary D.
    // This affects testing only: the host still sorts by the original packed key.
    // Shadows and ordinary baked alpha keep their strict key comparison.
    // Explicit mobile-order clamps retain their endpoint +/- one key, even within a primary lane.
    bool orderedEffect = !zTest && !lit && !indexed && (inst.light & LIGHT_GEOMOB) != LIGHT_GEOMOB && (flags & (FLAG_DEFORM | FLAG_STRETCH)) == 0
        && inst.corners == 0x80000000u;
#ifdef TIE_ORDER
    // Integer subtraction precedes float conversion, with strict interior admission and no endpoint saturation.
    int relative = tieEntry.primary - TieCamera;
    bool overflow = ((tieEntry.primary ^ TieCamera) < 0) && ((tieEntry.primary ^ relative) < 0);
    if (overflow || relative <= -1048576 || relative >= 1048576) return Collapsed();
    float depth = 0.5 - (float)relative * (1.0 / 2097152.0);
    bool late = !orderedEffect && mode != MODE_SHADOW && (blendLo != 0 || (lbits & LIGHT_ADDITIVE) != 0 || (LateOpaqueFirst != 0 && !zTest));
    o.tie = uint4(tieEntry.order, tieEntry.owner, asuint(tieEntry.primary), (late ? 1u : 0u) | (mode == MODE_SHADOW ? 2u : 0u));
#else
    uint testDepth = inst.depth;
    if (Pass != 0 && !orderedEffect && mode != MODE_SHADOW && (blendLo != 0 || (lbits & LIGHT_ADDITIVE) != 0 || (LateOpaqueFirst != 0 && (flags & FLAG_ZTEST) == 0)))
        testDepth |= LEGACY_DEPTH_SECONDARY_MASK;
    float depth = 0.5 - (float)(int)(testDepth - CamDepth) * DepthScale;
#endif

#ifdef LAND_CLIP
    if (land)
    {
        if ((flags & FLAG_STRETCH) != 0)
        {
            static const float CornerQ[4] = { 0, 1, 1, 2 };
            o.landQ = (float)(inst.y - CamPx.y + 22) / 22.0 + CornerQ[c];
        }
        else
            o.landQ = ((float)(inst.y - CamPx.y) + local.y + 22.0 + 4.0 * z) / 22.0;
    }
    else if (gi - LandDynamicFirst < LandDynamicCount)
        o.landQ = LandAnchors[gi - LandDynamicFirst] - LandCameraQ;
    else
    {
        // Physical tile, independently of PriorityZ, rank and test-key promotion.
        int a = inst.x + (int)((inst.whf & 0xFFFu) >> 1) + 11;
        int b = inst.y + (int)((inst.whf >> 12) & 0xFFFu) + z * 4 - 11;
        int d = (a >= 0 ? a : a - 21) / 22, ss = (b >= 0 ? b : b - 21) / 22;
        int tx = (ss + d) >> 1, ty = (ss - d) >> 1;
        tx += (int)((((inst.light >> 16) - (uint)tx + 128u) & 0xFFu)) - 128;
        ty += (int)((((inst.light >> 24) - (uint)ty + 128u) & 0xFFu)) - 128;
        o.landQ = (float)(tx + ty + 1) - LandCameraQ;
    }
#ifdef LAND_SURFACE
    depth = 0.5 - o.landQ / 2500.0;
#endif
#endif
    o.pos = float4(ndc.x, -ndc.y, saturate(depth), 1);
    float2 tc = cxy;
    if (flags & FLAG_MIRROR) tc.x = 1.0 - tc.x;
    float2 uv = float2(inst.uv & 0xFFFF, inst.uv >> 16) + tc * float2(w, srcH);
    o.uvw = float3(uv * (indexed ? InvAnimAtlas : InvAtlas), layer);
    uint pal = indexed ? (inst.corners & 0xFFFF) : 0u;
    // Baked tiles that sit edge to edge (land, and statics whose trimmed art fills 44x44: floors, static water) are
    // sampled without seams: zoomed out by SampleTile, zoomed in by the sharp path's tile coverage (PSMain). Flat land
    // art is always an untrimmed 44x44 diamond in the pack.
    bool tile = zTest && !indexed && ((flags & FLAG_STRETCH) != 0 || (w == 44.0 && h == 44.0));
    float2 uv0 = float2(inst.uv & 0xFFFF, inst.uv >> 16);
    o.rect = tile ? float4(uv0, uv0 + float2(w, h)) : 0;
    if (mode == MODE_SHADOW && (inst.pageHue >> 16) != 0u)
    {
        uint cropW = (inst.pageHue >> 16) & 0xFFFu;
        uint cropH = (inst.pageHue >> 28) | (((inst.corners >> 16) & 0xFFu) << 4);
        uint cropX = (inst.corners >> 24) | (((inst.light >> 16) & 0xFu) << 8);
        uint cropY = inst.light >> 20;
        // Legacy BuildShadowQuad maps the complete source from first to last texel centre.
        // Keep its geometry and reject the transparent border before touching neighboring atlas sprites.
        uv = uv0 + 0.5 + tc * (float2(w, h) - 1.0) - float2(cropX, cropY);
        o.uvw = float3(uv * (indexed ? InvAnimAtlas : InvAtlas), layer);
        o.rect = float4(uv0, uv0 + float2(cropW, cropH));
        flags |= FLAG_SHADOW_SOURCE;
    }
    o.hueFlags = uint2(hueRow | (pal << 16),
        flags | (tile ? FLAG_TILE : 0u) | (Sharp != 0 ? FLAG_SHARP : 0u) | ((FormatFlags & 3u) << 9) | (mode << 12) | (alpha << 16)
        | ((lbits & LIGHT_ADDITIVE) != 0 && blendLo == 0u ? FLAG_ADDITIVE : 0u));
#ifdef GEO
    if (Pass != 0 && LateOpaqueFirst != 0 && !zTest && mode != MODE_SHADOW && blendLo == 0u && (lbits & LIGHT_ADDITIVE) == 0)
        o.hueFlags.y |= FLAG_ALPHA_TIE;
#endif
    o.light = light;
    o.atlasSize = indexed ? AnimAtlasSize : AtlasSize;
    o.grayTol = GrayTolerance;
    o.cot = float4(CotCenterX, CotCenterY, CotRadius, (float)cotMode);
    return o;
}

// Indexed8 tap: palette colour as 5-bit integers, hued per tap (exact r5 == g5 == b5 gray test, shade = r5, or g5 for
// effect hues). Spectral and shadow ignore the hue.
float3 IndexedTap(uint idx, uint pal, uint hueRow, uint flags, uint mode)
{
    uint addr = (pal * 256u + idx) * 2u;
    uint c = (Palettes.Load(addr & ~3u) >> ((addr & 2u) * 8u)) & 0xFFFFu;
    uint r5 = (c >> 10) & 31u, g5 = (c >> 5) & 31u, b5 = c & 31u;
    if ((flags & FLAG_HUED) != 0)
    {
        if (mode == MODE_EFFECT && (flags & FLAG_PARTIAL) == 0)
            return HueLut.Load(int3(g5, hueRow, 0)).rgb;
        if (mode == MODE_NORMAL && ((flags & FLAG_PARTIAL) == 0 || (r5 == g5 && r5 == b5)))
            return HueLut.Load(int3(r5, hueRow, 0)).rgb;
    }
    // canonical 5->8 expansion: bit replication c<<3|c>>2 (matches native B5G5R5A1 sampling), as k/255 so an
    // 8-bit target stores k exactly
    uint3 c5 = uint3(r5, g5, b5);
    return float3((c5 << 3) | (c5 >> 2)) / 255.0;
}

// IsometricWorld.fx circle of transparency: discard inside 0.85 r, fade alpha by t^3 out to r. Returns the alpha factor.
float CotAlpha(float4 pos, float4 cot)
{
    uint bits = (uint)cot.w;
    uint m = bits & 3u;
    if (m == COT_NONE)
        return 1.0;
    float ratio = length(pos.xy - cot.xy) / cot.z;
    if (m == COT_HOLE)
    {
        if (ratio < 1.0) discard;
        return 1.0;
    }
    if ((bits & COT_GRADIENT) != 0)
    {
        if (m == COT_RING && ratio >= 1.0) discard;
        if ((bits & COT_OVERRIDE) != 0) return 1.0;
        float g = GradientScalar(pos.xy, cot.xy, cot.z);
        if ((bits & COT_FLOOR) != 0) g = max(g, COT_FLOOR_ALPHA);
        if (g == 0.0) discard;
        // Negative marks Gradient so Finish preserves its low end (including texture coverage).
        return (bits & COT_PREVIEW) != 0 ? -g * 0.5 : -g;
    }
    bool floorPiece = (bits & COT_FLOOR) != 0;
    if (ratio < 0.85 && !floorPiece || m == COT_RING && ratio >= 1.0)
        discard;
    float t = saturate((ratio - 0.85) / 0.15);
    return ratio < 1.0 ? (floorPiece ? max(t * t * t, COT_FLOOR_ALPHA) : t * t * t) : 1.0;
}

// Spectral / shadow / alpha, premultiplied (the opaque pass always has alpha 1). Additive: alpha 0, so the
// premultiplied blend adds the colour (ClassicUO's Screen effect blend: One, One).
float4 Finish(float3 rgb, uint packed, float cotAlpha)
{
    uint mode = (packed >> 12) & 0xFu;
    float a = ((packed >> 16) & 0xFFu) / 255.0;
    if (mode == MODE_SPECTRAL) { a = saturate(1.0 - rgb.r * 1.5); rgb = 0; }
    else if (mode == MODE_SHADOW) { a = 0.4; rgb = 0; }
    bool gradient = cotAlpha < 0.0;
    cotAlpha = abs(cotAlpha);
    a *= cotAlpha;
    if (gradient ? a == 0.0 : cotAlpha < 1.0 && a < 0.02)
        discard;
    return float4(rgb * a, (packed & FLAG_ADDITIVE) != 0 ? 0.0 : a);
}

float4 PSIndexed(VSOut i, uint flags, float cotAlpha)
{
    // Manual bilinear over palette-resolved taps, all at mip0 (the 2-px gutter keeps the footprint in the frame's cell,
    // so the instance's palette is right for every tap). Sharp mode remaps the fraction as the hardware path does:
    // at integer scales the fragment sits on texel centres and only one tap has weight.
    float2 t = i.uvw.xy * i.atlasSize;
    float2 q;
    if (flags & FLAG_SHARP)
    {
        float2 fw = max(fwidth(t), 1e-4);
        float2 d = frac(t) - 0.5;
        float2 off = sign(d) * 0.5 * saturate((abs(d) - 0.5) / (fw * 0.5) + 1.0);
        q = floor(t) + off;
    }
    else q = t - 0.5;
    int2 p0 = (int2)floor(q);
    float2 f = q - floor(q);
    int layer = PAGE(i.uvw.z);
    uint hueRow = i.hueFlags.x & 0xFFFFu, pal = i.hueFlags.x >> 16;
    uint mode = (flags >> 12) & 0xFu;
    // One tap holds (nearly) all the weight, as in sharp mode away from texel edges (zoom 1 and other integer scales):
    // one index and one palette load. The interpolated position is rarely exact, so snap within 1/256 of a texel; the
    // dropped weights stay under 0.4%, below one 8-bit step of the blended colour.
    float2 fr = round(f);
    if (all(abs(f - fr) < 1.0 / 256))
    {
        uint i0 = AnimIdx.Load(int4(p0 + (int2)fr, layer, 0));
        if (i0 == 0u)
            discard;
        return Finish(IndexedTap(i0, pal, hueRow, flags, mode) * i.light, flags, cotAlpha);
    }
    float4 wq = float4((1 - f.x) * (1 - f.y), f.x * (1 - f.y), (1 - f.x) * f.y, f.x * f.y);
    uint4 idx = uint4(AnimIdx.Load(int4(p0, layer, 0)), AnimIdx.Load(int4(p0 + int2(1, 0), layer, 0)),
                      AnimIdx.Load(int4(p0 + int2(0, 1), layer, 0)), AnimIdx.Load(int4(p0 + int2(1, 1), layer, 0)));
    float3 rgb = 0;
    float a = 0;
    [unroll] for (int k = 0; k < 4; k++)
    {
        if (idx[k] == 0u || wq[k] <= 0) continue; // index 0 = transparent
        rgb += wq[k] * IndexedTap(idx[k], pal, hueRow, flags, mode);
        a += wq[k];
    }
    if (a < 0.5)
        discard;
    return Finish(rgb / a * i.light, flags, cotAlpha);
}

// Zoomed-out (trilinear) baked tiles without seams. Plain trilinear sampling drew a dark grid along tile edges:
//  - flat land and 44x44 floor / water statics: the 0.5 alpha test ran on filtered alpha, so where the footprint
//    straddled a diamond edge both neighbours could discard (a gap), and the colour blended in the transparent black
//    texels outside the diamond;
//  - stretched land: at mip 1+ the footprint reached past the 2-texel gutter into neighbouring atlas sprites.
// Flat tiles take their coverage from the mip0 texel under the fragment, exactly ClassicUO's point-sampled diamond, which
// tiles with its neighbours. Colour stays trilinear with the original gradients (same mip levels as before, so no new
// shimmer or blur):
//  - the sample position is clamped into the sprite's rect, inset so that a tap's mip texel (it spans up to 1.5 s
//    texels from the sample point, s = the coarsest level's texel size) stays inside the 2-texel gutter;
//  - flat tiles are un-premultiplied: B5G5R5A1 texels are either opaque or 0 (the converter stores mip texels under 0.5
//    alpha as 0), so the filtered colour is premultiplied by the filtered alpha and colour / alpha is the average of
//    the diamond's own taps. Where no tap is opaque, the mip0 texel's colour is used.
float4 SampleTile(VSOut i, uint flags)
{
    float2 t = i.uvw.xy * i.atlasSize;
    float2 gx = ddx(i.uvw.xy), gy = ddy(i.uvw.xy);
    float rho = max(length(gx), length(gy)) * i.atlasSize;
    float s = exp2(ceil(clamp(log2(max(rho, 1e-6)), 0.0, LINEAR_MAX_LOD)));
    float m = max(0.0, 1.5 * s - 2.0);
    float2 q = clamp(t, i.rect.xy + m, i.rect.zw - m);
    float4 c = Atlas.SampleGrad(AtlasSmp, float3(q / i.atlasSize, i.uvw.z), gx, gy);
    if ((flags & FLAG_STRETCH) == 0)
    {
        // At scales such as exactly 0.5 the pixel centres land on texel edges, where the interpolated UV's rounding
        // error decided per tile which side won: both neighbours could reject the pixel (a gap). Every tile shares the
        // pixel's true fraction (tile origins are whole texels), so a bias far above that error picks the same side
        // for all of them.
        float4 p = Atlas.Load(int4((int2)floor(t + 1.0 / 64), PAGE(i.uvw.z), 0));
        const float k = 1.0 / 256;
        c = float4((c.rgb + p.rgb * k) / (c.a + k), p.a);
    }
    return c;
}

#ifdef GEO
// clip-2 depth model: the tile-sum depth of the visible surface at world pixel w (GeoDepth.cs is the same maths).
float GeoDepth(VSOut i)
{
    uint cls = (uint)i.geoP.x;
    float2 w = i.geoW;
    if (cls == GEO_BOX)
    {
        float s = (w.x - i.geoP.y) / 22.0;
        float back = i.geoP.w + abs(s);
        float top = i.geoP.w + (w.y - i.geoP.z) / 22.0;
        // clip-3: capped at the tile centre's plane (not the front faces), so a mobile on or in the box on its own tile wins
        return max(back, min(top, i.geoP.w + 1.0));
    }
    if (cls == GEO_WALL)
        return i.geoP.w + abs((w.x - i.geoP.y) / 22.0);
    // render-order-1: flats never sit behind their tile's back edges (GeoDepth.FlatFloored): art of the tile behind that
    // hangs over them (a wall's foot) stays under them, as in the key's order
    if (cls == GEO_FLAT)
        return max(i.geoP.w + (w.y - i.geoP.z) / 22.0 - FLAT_DROP, i.geoP.w + abs((w.x - i.geoP.y) / 22.0));
    if (cls == GEO_FLATWET)
        return i.geoP.w + (w.y - i.geoP.z) / 22.0 - WET_DROP;
    if (cls == GEO_LAND)
        return max(i.geoLin, i.geoP.w + abs((w.x - i.geoP.y) / 22.0));
    if (cls == GEO_MOBILE)
    {
        float B = i.geoP.w;
        float ground = B + (w.y - i.geoP.z) / 22.0;
        // the front faces of the tile row under the column (own tile, then its side neighbours: GeoDepth.FrontFaces)
        float front = B + abs(1.0 - fmod(abs((w.x - i.geoP.y) / 22.0), 2.0));
        return max(B, min(ground, front));
    }
    return i.geoLin;
}
#endif

float4 PSMain(VSOut i) : SV_Target
{
#if defined(LAND_CLIP) && !defined(LAND_SURFACE)
    // Interim shadow receiver is its caster anchor, supplied in LandAnchors like its body.
    // bg/shadow-order phase 2b swaps that anchor; projection and object test/bias stay above.
    float surface = LandSurface.Load(int3((int2)i.pos.xy, 0));
    if (surface > i.landQ + 1.0 / 256.0) discard;
#endif
    float cotAlpha = CotAlpha(i.pos, i.cot);
    if (i.hueFlags.y & FLAG_SHADOW_SOURCE)
    {
        int2 texel = (int2)floor(i.uvw.xy * i.atlasSize);
        if (any(texel < (int2)i.rect.xy) || any(texel >= (int2)i.rect.zw)) discard;
        if (i.hueFlags.y & FLAG_INDEXED)
        {
            if (AnimIdx.Load(int4(texel, PAGE(i.uvw.z), 0)) == 0u) discard;
        }
        else if (Atlas.Load(int4(texel, PAGE(i.uvw.z), 0)).a == 0.0) discard;
        return Finish(0.0, i.hueFlags.y, cotAlpha);
    }
    if (i.hueFlags.y & FLAG_INDEXED)
        return PSIndexed(i, i.hueFlags.y, cotAlpha);
    float4 c;
    if (i.hueFlags.y & FLAG_SHARP)
    {
        // Sharp bilinear: hold the texel centre, blend only across the half screen pixel on each side of a
        // texel edge. Identical to point sampling at integer scales; at fractional scales (wheel zoom, HiDPI
        // density 1.25/1.5) it avoids the texel-pattern crawl that point sampling shows while panning.
        float2 t = i.uvw.xy * i.atlasSize;
        float2 fw = max(fwidth(t), 1e-4);
        float2 d = frac(t) - 0.5;
        float2 off = sign(d) * 0.5 * saturate((abs(d) - 0.5) / (fw * 0.5) + 1.0);
        float2 uv = (floor(t) + 0.5 + off) / i.atlasSize;
        c = Atlas.SampleLevel(AtlasSmp, float3(uv, i.uvw.z), 0);
        if ((i.hueFlags.y & (FLAG_TILE | FLAG_STRETCH)) == FLAG_TILE)
        {
            // Zoomed in at a fractional scale, a flat tile's diamond-edge pixels blended the edge texel with the
            // transparent black outside the diamond: the 0.5 alpha test then rejected the pixel in both neighbours (a
            // gap) or kept it darkened, a grid on water and floors. As SampleTile does zoomed out: coverage from the
            // texel under the fragment (the point-sampled diamond, which tiles exactly; the 1/64 bias makes a pixel
            // centre on a texel edge pick the same side in every tile) and the blended colour un-premultiplied.
            float4 p = Atlas.Load(int4((int2)floor(t + 1.0 / 64), PAGE(i.uvw.z), 0));
            const float k = 1.0 / 256;
            c = float4((c.rgb + p.rgb * k) / (c.a + k), p.a);
        }
    }
    else if (i.hueFlags.y & FLAG_TILE)
    {
        c = SampleTile(i, i.hueFlags.y);
    }
    else
    {
        c = Atlas.Sample(AtlasSmp, i.uvw);
    }
    // UO art is 1-bit alpha: alpha test. Transparent texels are black, so a filtered edge texel is
    // effectively premultiplied; un-premultiply to avoid dark fringes when zoomed out.
    if (c.a < 0.5)
        discard;
    uint flags = i.hueFlags.y;
    if (flags & FLAG_UNPREMUL)
        c.rgb /= c.a;

    uint mode = (flags >> 12) & 0xFu;
    if ((flags & FLAG_HUED) != 0)
    {
        bool gray;
        if (flags & FLAG_GRAYTOL)
            gray = max(abs(c.r - c.g), max(abs(c.r - c.b), abs(c.g - c.b))) <= i.grayTol;
        else
            gray = c.r == c.g && c.r == c.b;
        // ClassicUO get_rgb: the gray level (red channel; green for EFFECT_HUED) selects one of 32 shades of the hue row.
        if (mode == MODE_EFFECT && (flags & FLAG_PARTIAL) == 0)
            c.rgb = HueLut.Load(int3(min(31, (int)(c.g * 32.0)), i.hueFlags.x & 0xFFFFu, 0)).rgb;
        else if (mode == MODE_NORMAL && ((flags & FLAG_PARTIAL) == 0 || gray))
            c.rgb = HueLut.Load(int3(min(31, (int)(c.r * 32.0)), i.hueFlags.x & 0xFFFFu, 0)).rgb;
    }
    c.rgb *= i.light;
    return Finish(c.rgb, flags, cotAlpha);
}

#ifdef LAND_SURFACE
float4 PSLandSurface(VSOut i) : SV_Target
{
    float4 coverage = PSMain(i);
    return float4(i.landQ, 0, 0, coverage.a);
}
#endif

#ifdef GEO
// clip-2 depth model (switch depth_model): the same fragment with the geometric depth, compiled with GEO (sprite_vsgeo /
// sprite_psgeo) and drawn by its own pipelines, so the default path keeps early depth testing and its interpolants.
float4 PSMainGeo(VSOut i, out float depthOut : SV_Depth) : SV_Target
{
    float depth = 0.5 - (GeoDepth(i) + i.geoB.x) * i.geoB.y;
    depthOut = saturate(depth);
    if ((i.hueFlags.y & FLAG_ALPHA_TIE) != 0)
    {
        // At the far endpoint a strict comparison cannot win, even against clear depth 1.
        if (depth >= 1.0) discard;
        // The inclusive pipeline must reject a saturated tie at 0 but still pass against any farther
        // surface (including clear). The smallest normal float is below any positive depth produced
        // by the window-depth arithmetic, and avoids denormal flushing on the GPU. Alpha never writes depth.
        if (depth <= 0.0) depthOut = asfloat(0x00800000u);
    }
    return PSMain(i);
}
#endif

// Unit-coverage probe: uses actual submitted instance bits and the production eligibility and curve.
// Separate entry points strip all atlas resources; the host reads a delayed 8192x4 RGBA8 target.
struct CotProbeInput { Instance inst; float2 anchor; float2 pad; };
StructuredBuffer<CotProbeInput> CotProbes : register(t0, space0);
struct CotProbeOut
{
    float4 pos : SV_Position;
    nointerpolation float4 cot : TEXCOORD0;
    nointerpolation float2 anchor : TEXCOORD1;
    nointerpolation float mask : TEXCOORD2;
    nointerpolation uint packed : TEXCOORD3;
    nointerpolation uint fragmentControl : TEXCOORD4;
};
CotProbeOut VSCotProbe(uint vid : SV_VertexID, uint iid : SV_InstanceID)
{
    CotProbeInput p = CotProbes[iid];
    uint c = Corner[vid];
    CotProbeOut o;
    o.pos = float4((((iid & 8191u) + (c & 1)) / 8192.0) * 2.0 - 1.0, 1.0 - ((iid >> 13) + (c >> 1)) * 0.5, 0, 1);
    o.anchor = p.anchor;
    uint flags = p.inst.whf >> 24;
    int z = (int)(p.inst.corners << 24) >> 24;
    uint zb = (p.inst.corners >> 16) & 0xFFu;
    bool hidden = (flags & FLAG_ZTEST) != 0 && p.pad.x == 0.0 && (ZFlags & 1u) != 0
        && (((flags & FLAG_STRETCH) != 0 || (zb & Z_LAND) != 0) ? z > MaxGroundZ : (z >= MaxZ || ((ZFlags & 2u) != 0 && (zb & Z_ROOF) != 0)));
    bool emitted = p.pad.y != 0.0 && ((flags & FLAG_LIT) != 0 || (p.inst.light & 0xFFu) != 255u) && !hidden;
    uint a0 = (flags & FLAG_LIT) != 0 ? 255u : 255u - (p.inst.light & 0xFFu), a1 = a0;
    uint mode = (flags & FLAG_LIT) != 0 ? 0u : (p.inst.light >> 8) & 3u;
    uint blend = (flags & FLAG_LIT) != 0 ? 0u : (p.inst.light >> 10) & 3u;
    bool t0, t1;
    uint m0 = CotModeOf(p.inst, a0, mode, blend, 0u, t0);
    uint m1 = CotModeOf(p.inst, a1, mode, blend, 1u, t1);
    o.mask = emitted ? ((CotPassMatches(t0, m0, 0u) ? 1u : 0u) | (CotPassMatches(t1, m1, 1u) ? 2u : 0u)) / 255.0 : 0.0;
    o.cot = float4(CotCenterX, CotCenterY, CotRadius, CotGradient != 0 && emitted && CotEligible(p.inst) ? 1.0 : 0.0);
    o.fragmentControl = p.pad.y >= 2.0 ? 1u : 0u;
    o.packed = 0;
    if (o.fragmentControl != 0)
    {
        uint pass = (uint)p.pad.y - 2u;
        o.cot.w = pass == 0u ? m0 : m1;
        o.mask = emitted && (pass == 0u ? CotPassMatches(t0, m0, 0u) : CotPassMatches(t1, m1, 1u)) ? 1.0 : 0.0;
        o.packed = (mode << 12) | ((pass == 0u ? a0 : a1) << 16);
    }
    return o;
}
float4 PSCotProbe(CotProbeOut i) : SV_Target0
{
    if (i.fragmentControl != 0)
    {
        if (i.mask == 0.0) discard;
        return Finish(float3(1, 1, 1), i.packed, CotAlpha(float4(i.anchor, 0, 1), i.cot));
    }
    return float4(GradientScalar(i.anchor, i.cot.xy, i.cot.z), i.cot.w, i.mask, 1);
}

#ifdef TIE_ORDER
struct TieOpaqueOutput { float4 color : SV_Target0; uint winner : SV_Target1; };
TieOpaqueOutput PSTieOpaque(VSOut i)
{
    TieOpaqueOutput o;
    o.color = PSMain(i); // Identical discard/coverage and material path as the compatibility shader.
    o.winner = i.tie.x;
    return o;
}
#ifndef TIE_OPAQUE
float4 PSTieAlpha(VSOut i) : SV_Target0
{
    uint id = OpaqueWinner.Load(int3(int2(i.pos.xy), 0));
    if (id != 0u)
    {
        TieEntry winner = WinnerEntries[id - 1u];
        int primary = asint(i.tie.z);
        if (primary < winner.primary) discard;
        if (primary == winner.primary)
        {
            bool shadow = (i.tie.w & 2u) != 0u;
            if (shadow && i.tie.y == winner.owner) discard;
            if ((i.tie.w & 1u) == 0u && i.tie.x <= id) discard;
        }
    }
    return PSMain(i);
}
#endif
#endif
