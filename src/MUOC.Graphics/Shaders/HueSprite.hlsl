// SPDX-License-Identifier: BSD-2-Clause
//
// The techniques of src/MUOC.Renderer/shaders/IsometricWorld.fx for the backends that do not draw through FNA: Hue and
// HueInstanced for OpenGL ES 3.0 (MUOC.Graphics.Gles), these and the two of the land clip for SDL_GPU
// (MUOC.Graphics.SdlGpu). That file defines what a vertex, an instance and a hue mode mean, and is what FNA draws with;
// a change there is made here too, and then its hash is written to IsometricWorld.fx.sha256.
//
// Both projects have what is made from this file in Shaders/compiled, committed. After a change regenerate both
// (docs/dev/runbook.md, Shader toolchain):
//   dotnet build src/MUOC.Graphics.Gles -p:CompileGlesShaders=true
//   dotnet build src/MUOC.Graphics.SdlGpu -p:CompileSdlGpuShaders=true
//
// Three compilers read it: DXC for SPIR-V (then SPIRV-Cross for GLSL and MSL), DXC for DXIL and fxc for DXBC. fxc knows no
// [[attributes]], so they stand in VK().
//
// Where the arithmetic is written out instead of calling length, % or fmod, it is what fxc makes of the .fx file, so that
// the two round the same way.
//
// What the device gives the programs:
// - OpenGL ES: uniform vec4 type_Uniforms[10], where registers 0 to 8 are the first 144 bytes of GfxUniforms and register 9
//   is made by the device: TargetSign, HalfPixel and InverseRadius below; samplers by the names Art, Hues and Lights.
// - SDL_GPU: GfxUniforms as it lies in memory, then HalfPixel and InverseRadius, in uniform slot 0 of either stage; samplers by
//   their slots.
// - Slots 0, 1 and 2 hold Art, Hues and Lights, slot 3 the land surface.
// - attributes by location: the fields of the 48-byte vertex in order; or the corner (stream 0), then the fields of the
//   44-byte instance in order, the last as four unsigned bytes that are not normalised.

#ifdef __spirv__
#define VK(attribute) [[attribute]]
#else
#define VK(attribute)
#endif

// All that differs between the two backends, but for the land programs at the end, which OpenGL ES does not have.
#ifdef SDL_GPU

// SDL_CreateGPUShader fixes the spaces: textures space2, uniforms space1 for a vertex shader and space3 for a pixel shader
// (the build passes UNIFORM_SPACE). DXC makes a space the descriptor set and a register the binding. SDL's Direct3D 12 driver
// calls every vertex input TEXCOORD, numbered by its location.
#define TEXTURE_SPACE space2
#define INPUT(location, semantic) TEXCOORD##location
#define BYTES uint4 // SDL's UBYTE4 is an integer format
#define BACKEND_UNIFORMS float GeoCam; float LandCameraQ;
// depth is 0..1 and row 0 the top one, as Direct3D's, in all three drivers (Vulkan's viewport is turned over by SDL)
#define DEVICE_POSITION(p) p

#else

#define UNIFORM_SPACE space0
#define TEXTURE_SPACE space1
#define INPUT(location, semantic) semantic
#define BYTES float4
// the sign of y, -1 into a texture target (GL's row 0 is the bottom one, ours the top one), 1 into the back buffer
#define BACKEND_UNIFORMS float TargetSign;
// GL's depth is -1..1
#define DEVICE_POSITION(p) float4(p.x, p.y * TargetSign, p.z * 2.0 - p.w, p.w)

#endif

#define HUED 1
#define PARTIAL_HUED 2
#define HUE_TEXT_NO_BLACK 3
#define HUE_TEXT 4
#define LAND 5
#define LAND_COLOR 6
#define SPECTRAL 7
#define SHADOW 8
#define LIGHTS 9
#define EFFECT_HUED 10
#define DITHER_MASK 11
#define GUMP 20

// SPIR-V's Invariant decoration (18): all vertex programs give the same depth for the same vertex
#define INVARIANT VK(vk::ext_decorate(18))

static const float3 LIGHT_DIRECTION = float3(0.0f, 1.0f, 1.0f);

// The hue table: 1024 rows of 16 hues with 32 colours each. FNA's shader has nine decimals of each constant, and from hue 16384
// on the exact ones would pick another row for some hues.
static const float FLOOR_ALPHA = 102.0f / 255.0f; // CotGradient.FloorAlpha
static const float HUES_PER_TEXTURE = 1024 * 16;
static const float PER_COLUMN = 0.062499999f; // 1 / 16
static const float HALF_TEXEL = 0.000976562f; // 1 / (16 * 32) / 2
static const float COLUMN_END = 0.061523437f; // 1 / 16 - HALF_TEXEL
static const float PER_HUE = 0.000061035f; // 1 / HUES_PER_TEXTURE
static const float PER_ROW_STEP = 0.000061038f; // 1 / (HUES_PER_TEXTURE - 1)

cbuffer Uniforms : register(b0, UNIFORM_SPACE)
{
	// row vectors and rows in registers, as XNA's Matrix lies in memory
	row_major float4x4 MatrixTransform;
	row_major float4x4 WorldMatrix;
	float2 ViewportSize;
	float Brightlight;
	float CircleOfTransparencyRadius;
	float2 CircleOfTransparencyCentre;
	BACKEND_UNIFORMS
	// The device's own, on both. 0.5 / ViewportSize and 1 / the size of CircleOfTransparencyRadius: FNA works these out on the CPU too (fxc
	// makes a preshader of them). A GPU's division is not exact unless the divisor is a power of two, and the last bit decides
	// which pixel a sprite's edge takes and which texel a pixel gets.
	float2 HalfPixel;
	float InverseRadius;
};

VK(vk::combinedImageSampler) Texture2D<float4> Art : register(t0, TEXTURE_SPACE);
VK(vk::combinedImageSampler) SamplerState ArtSampler : register(s0, TEXTURE_SPACE);
VK(vk::combinedImageSampler) Texture2D<float4> Hues : register(t1, TEXTURE_SPACE);
VK(vk::combinedImageSampler) SamplerState HuesSampler : register(s1, TEXTURE_SPACE);
VK(vk::combinedImageSampler) Texture2D<float4> Lights : register(t2, TEXTURE_SPACE);
VK(vk::combinedImageSampler) SamplerState LightsSampler : register(s2, TEXTURE_SPACE);

struct VS_INPUT
{
	float4 Position;
	float3 Normal;
	float3 TexCoord;
	float3 Hue;
};

struct PS_INPUT
{
	INVARIANT float4 Position : SV_Position;
	VK(vk::location(0)) float3 TexCoord : TEXCOORD0;
	VK(vk::location(1)) float3 Normal : TEXCOORD1;
	VK(vk::location(2)) float3 Hue : TEXCOORD2;
	VK(vk::location(3)) float3 PixelPos : TEXCOORD3;
};

// v * m as four dot products with the columns
float4 Transform4(float4 v, float4x4 m)
{
	precise float4 r = float4
	(
		dot(v, float4(m._11, m._21, m._31, m._41)),
		dot(v, float4(m._12, m._22, m._32, m._42)),
		dot(v, float4(m._13, m._23, m._33, m._43)),
		dot(v, float4(m._14, m._24, m._34, m._44))
	);

	return r;
}

// VertexShaderFunction
PS_INPUT Transform(VS_INPUT IN)
{
	PS_INPUT OUT;

	precise float4 p = Transform4(Transform4(IN.Position, WorldMatrix), MatrixTransform);

	// a quarter of a pixel left and up, as the .fx file does: pictures differ without it
	p.x = p.x - HalfPixel.x;
	p.y = p.y + HalfPixel.y;

	OUT.TexCoord = IN.TexCoord;
	OUT.Normal = IN.Normal;
	OUT.Hue = IN.Hue;
	// not turned over, y up as FNA's: the dither counts its rows from the bottom of the viewport, on every target
	OUT.PixelPos = p.xyz;
	OUT.Position = DEVICE_POSITION(p);

	return OUT;
}

PS_INPUT QuadVertex
(
	VK(vk::location(0)) float3 Position : INPUT(0, POSITION0),
	VK(vk::location(1)) float3 Normal : INPUT(1, NORMAL0),
	VK(vk::location(2)) float3 TexCoord : INPUT(2, TEXCOORD0),
	VK(vk::location(3)) float3 Hue : INPUT(3, TEXCOORD1)
)
{
	VS_INPUT v;
	v.Position = float4(Position, 1.0);
	v.Normal = Normal;
	v.TexCoord = TexCoord;
	v.Hue = Hue;

	return Transform(v);
}

// VertexShaderInstanced: LegacySpriteInstance.Expand line for line
PS_INPUT InstanceVertex
(
	VK(vk::location(0)) float2 Corner : INPUT(0, POSITION0),
	VK(vk::location(1)) float4 Source : INPUT(1, TEXCOORD2), // x, y, w, h
	VK(vk::location(2)) float4 Destination : INPUT(2, TEXCOORD3), // x, y, w, h (shadow: x, translated y, width, top-left x)
	VK(vk::location(3)) float2 DepthAlpha : INPUT(3, TEXCOORD4), // depth, hue alpha (shadow: top-right x)
	VK(vk::location(4)) BYTES Packed : INPUT(4, TEXCOORD5) // hue index low, high, hue mode, effects (unnormalised bytes)
)
{
	float hueIndex = Packed.x + (Packed.y * 256.0f);
	float effects = Packed.w;
	float shadow = floor(effects / 4.0f);
	effects -= shadow * 4.0f;

	float flipY = floor(effects / 2.0f);
	float flipX = effects - (flipY * 2.0f);

	VS_INPUT v;
	precise float x, y;

	// [branch]: a blend of the two forms (a + s * (b - a)) is not exact
	[branch]
	if (shadow != 0.0f)
	{
		[branch]
		if (Corner.y != 0.0f)
		{
			y = Destination.y + (hueIndex * 0.5f);

			[branch]
			if (Corner.x != 0.0f)
			{
				x = Destination.x + Destination.z;
			}
			else
			{
				x = Destination.x;
			}
		}
		else
		{
			y = Destination.y;

			[branch]
			if (Corner.x != 0.0f)
			{
				x = DepthAlpha.y;
			}
			else
			{
				x = Destination.w;
			}
		}

		v.Hue = float3(0.0f, SHADOW, 1.0f);
	}
	else
	{
		x = (Corner.x * Destination.z) + Destination.x;
		y = (Corner.y * Destination.w) + Destination.y;
		v.Hue = float3(hueIndex, Packed.z, DepthAlpha.y);
	}

	v.Position = float4(x, y, DepthAlpha.x, 1.0f);

	float offsetX = abs(Corner.x - flipX);
	float offsetY = abs(Corner.y - flipY);

	v.TexCoord = float3((offsetX * Source.z) + Source.x, (offsetY * Source.w) + Source.y, 0.0f);
	v.Normal = float3(0.0f, 0.0f, 1.0f);

	return Transform(v);
}

float3 get_rgb(float gray, float hue)
{
	float start = frac(hue * PER_COLUMN);
	float xPos = clamp(gray * PER_COLUMN + start, start + HALF_TEXEL, start + COLUMN_END);
	// (hue % HUES_PER_TEXTURE) / (HUES_PER_TEXTURE - 1) for a hue that is not negative
	float yPos = (frac(hue * PER_HUE) * HUES_PER_TEXTURE) * PER_ROW_STEP;

	return Hues.Sample(HuesSampler, float2(xPos, yPos)).rgb;
}

float get_light(float3 norm)
{
	float3 light = normalize(LIGHT_DIRECTION);
	float3 normal = normalize(norm);
	float base = (max(dot(normal, light), 0.0f) / 2.0f) + 0.5f;

	// At 45 degrees (the angle the flat tiles are lit at) it must come out
	// to (cos(45) / 2) + 0.5 or 0.85355339...
	return base + ((Brightlight * (base - 0.85355339f)) - (base - 0.85355339f));
}

float3 get_colored_light(float shader, float gray)
{
	return Lights.Sample(LightsSampler, float2(gray, (shader - 0.5) / 63)).rgb;
}

// PixelShader_Hue
float4 HuePixel(PS_INPUT IN) : SV_Target0
{
	float4 color = Art.Sample(ArtSampler, IN.TexCoord.xy);

	if (color.a == 0.0f)
		discard;

	// truncated, not rounded
	int mode = int(IN.Hue.y);
	float alpha = IN.Hue.z;

	bool useTrans = false;
	bool floorPiece = alpha > 2.0f; // stays faint inside the circle
	if (floorPiece)
		alpha -= 1.0f;

	if (alpha > 1.0f)
	{
		useTrans = true;
		alpha -= 1.0f;
	}

	if (alpha == 0.0f)
		discard;

	float hue = IN.Hue.x;

	if (mode >= GUMP)
	{
		mode -= GUMP;

		if (color.r < 0.02f)
		{
			hue = 0;
		}
	}

	if (mode == HUED || (mode == PARTIAL_HUED && color.r == color.g && color.r == color.b))
	{
		color.rgb = get_rgb(color.r, hue);
	}
	else if (mode == HUE_TEXT_NO_BLACK)
	{
		if (color.r > 0.04f || color.g > 0.04f || color.b > 0.04f)
		{
			color.rgb = get_rgb(1.0f, hue);
		}
	}
	else if (mode == HUE_TEXT)
	{
		// 31 is max red, so this is just selecting the color of the darkest pixel in the hue
		color.rgb = get_rgb(1.0f, hue);
	}
	else if (mode == LAND)
	{
		color.rgb *= get_light(IN.Normal);
	}
	else if (mode == LAND_COLOR)
	{
		color.rgb = get_rgb(color.r, hue) * get_light(IN.Normal);
	}
	else if (mode == SPECTRAL)
	{
		alpha = 1.0f - (color.r * 1.5f);
		color.rgb = 0;
	}
	else if (mode == SHADOW)
	{
		alpha = 0.4f;
		color.rgb = 0;
	}
	else if (mode == LIGHTS)
	{
		color.rgb = get_colored_light(IN.Hue.x - 1, color.r);
	}
	else if (mode == EFFECT_HUED)
	{
		color.rgb = get_rgb(color.g, hue);
	}

	if (useTrans && CircleOfTransparencyRadius > 0)
	{
		precise float2 pixelDist = IN.PixelPos.xy * ViewportSize * 0.5;
		precise float square = dot(pixelDist, pixelDist);

		// All of this as FNA's shader has it, step by step. The two choices keep the driver from making a square root of
		// 1 / rsqrt, which is more exact; the first is also for the exact centre, where GLSL leaves rsqrt undefined and FNA drops
		// the pixel. mad is written where FNA's shader has it; GLSL ES 3.00 has no fma, so the compiled text is a * b + c and the
		// driver decides how it rounds. A last bit that differs draws or drops a pixel at the limits, or fades it by 2/255 more.
		precise float inverse = square == 0.0f ? 1e38f : rsqrt(square);
		precise float dist = inverse == 0.0f ? 1e38f : 1.0f / inverse;
		precise float inner = mad(dist, InverseRadius, -0.850000023f);

		if (inner < 0.0f && !floorPiece)
			discard;

		if (mad(dist, InverseRadius, -1.0f) < 0.0f)
		{
			precise float t = inner * 6.666666506f; // / 0.15
			precise float t3 = t * (t * t);

			if (floorPiece)
				t3 = max(t3, FLOOR_ALPHA);

			if (mad(alpha, t3, -0.02f) < 0.0f)
				discard;

			alpha *= t3;
		}
	}
	else if (useTrans && CircleOfTransparencyRadius < 0)
	{
		// the Gradient circle, as GradientScalar in Uo.Render's sprite.hlsl: the cube of the distance, in steps of 1/255
		float2 gradientDist = IN.PixelPos.xy * ViewportSize * 0.5 - CircleOfTransparencyCentre;
		float r = min(length(gradientDist) * InverseRadius, 1.0f);
		float g = floor(r * r * r * 255.0f) / 255.0f;

		if (floorPiece)
			g = max(g, FLOOR_ALPHA);

		if (g == 0.0f)
			discard;

		alpha *= g;
	}

	if (mode == DITHER_MASK)
	{
		// screen pixel from the clip position (as the circle above): mask coverage = alpha in sixteenths, the same pixels every
		// frame. The remainders are frac of a product with a power of two: exact, where GLSL's division need not be.
		float2 pixel = floor((IN.PixelPos.xy * 0.5 + 0.5) * ViewportSize);
		float2 p = frac(pixel * 0.25) * 4.0;
		float2 lo = frac(p * 0.5) * 2.0;
		float2 hi = floor(p * 0.5);
		float rank = 4.0 * (2.0 * abs(lo.x - lo.y) + lo.y) + 2.0 * abs(hi.x - hi.y) + hi.y;

		if (alpha * 16.0 <= rank + 0.5)
			discard;
	}

	return color * alpha;
}

#ifdef SDL_GPU

// land_surface_clip: LandSurface draws the tile sum q of the nearest land, LandClip drops the marked pixels that are behind it.
// TexCoord.z = -(absolute physical q + 2); zero is an unmarked overlay.

VK(vk::combinedImageSampler) Texture2D<float4> Land : register(t3, TEXTURE_SPACE);
VK(vk::combinedImageSampler) SamplerState LandSampler : register(s3, TEXTURE_SPACE);

struct PS_LAND_INPUT
{
	PS_INPUT Sprite;
	VK(vk::location(4)) float Q : TEXCOORD4;
};

// VertexShaderLandClip
PS_LAND_INPUT LandClipVertex
(
	VK(vk::location(0)) float3 Position : INPUT(0, POSITION0),
	VK(vk::location(1)) float3 Normal : INPUT(1, NORMAL0),
	VK(vk::location(2)) float3 TexCoord : INPUT(2, TEXCOORD0),
	VK(vk::location(3)) float3 Hue : INPUT(3, TEXCOORD1)
)
{
	PS_LAND_INPUT OUT;
	OUT.Sprite = QuadVertex(Position, Normal, TexCoord, Hue);
	precise float q = -TexCoord.z - 2.0 - LandCameraQ;
	OUT.Q = q;

	return OUT;
}

// VertexShaderLandSurface
PS_LAND_INPUT LandSurfaceVertex
(
	VK(vk::location(0)) float3 Position : INPUT(0, POSITION0),
	VK(vk::location(1)) float3 Normal : INPUT(1, NORMAL0),
	VK(vk::location(2)) float3 TexCoord : INPUT(2, TEXCOORD0),
	VK(vk::location(3)) float3 Hue : INPUT(3, TEXCOORD1)
)
{
	PS_LAND_INPUT OUT = LandClipVertex(Position, Normal, TexCoord, Hue);
	precise float z = saturate(0.5 - OUT.Q / 2500.0) * OUT.Sprite.Position.w;
	OUT.Sprite.Position.z = z;

	return OUT;
}

// PixelShaderLandSurface
float4 LandSurfacePixel(PS_LAND_INPUT IN) : SV_Target0
{
	// Match normal land alpha holes and visibility, with geometric nearest-q selection.
	return float4(IN.Q, 0, 0, HuePixel(IN.Sprite).a);
}

// PixelShaderLandClip
float4 LandClipPixel(PS_LAND_INPUT IN) : SV_Target0
{
	// Before the discard below, not after it as in the .fx file: Vulkan ends a discarded pixel, and its neighbours would then
	// choose their mip level of Art from an undefined derivative. Which pixels stay is the same.
	float4 color = HuePixel(IN.Sprite);

	if (IN.Sprite.TexCoord.z < 0.0)
	{
		float2 uv = IN.Sprite.PixelPos.xy * float2(0.5, -0.5) + 0.5;
		// the surface has one level, and a derivative is not defined inside this branch
		float q = Land.SampleLevel(LandSampler, uv, 0).r;

		// LandSurface.Epsilon = 1/256 tile sum; equality and shared edges stay visible.
		if (q > IN.Q + 1.0 / 256.0)
			discard;
	}

	return color;
}

#endif
