// SPDX-License-Identifier: BSD-2-Clause
//
// HueTechnique and HueInstancedTechnique of src/ClassicUO.Renderer/shaders/IsometricWorld.fx, for OpenGL ES 3.0. That file
// defines what a vertex, an instance and a hue mode mean, and is what FNA draws with; a change there is made here too.
//
// DXC makes SPIR-V of this and SPIRV-Cross makes GLSL ES 3.00 of that: the files in compiled/, which are committed.
// Regenerate: dotnet build src/ClassicUO.Graphics.Gles -p:CompileGlesShaders=true (docs/dev/runbook.md, Shader toolchain).
//
// Where the arithmetic is written out instead of calling length, % or fmod, it is what fxc makes of the .fx file, so that
// the two round the same way.
//
// What the device gives the programs:
// - uniform vec4 type_Uniforms[10]: registers 0 to 8 are the first 144 bytes of GfxUniforms, register 9 is made by the device:
//   TargetSign, HalfPixel and InverseRadius below.
// - samplers Art, Hues and Lights: the texture slots 0, 1 and 2.
// - attributes by location: the fields of the 48-byte vertex in order; or the corner (stream 0), then the fields of the
//   44-byte instance in order, the last as four unsigned bytes that are not normalised.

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

// SPIR-V's Invariant decoration (18): both vertex programs give the same depth for the same vertex
#define INVARIANT [[vk::ext_decorate(18)]]

static const float3 LIGHT_DIRECTION = float3(0.0f, 1.0f, 1.0f);

// The hue table: 1024 rows of 16 hues with 32 colours each. FNA's shader has nine decimals of each constant, and from hue 16384
// on the exact ones would pick another row for some hues.
static const float HUES_PER_TEXTURE = 1024 * 16;
static const float PER_COLUMN = 0.062499999f; // 1 / 16
static const float HALF_TEXEL = 0.000976562f; // 1 / (16 * 32) / 2
static const float COLUMN_END = 0.061523437f; // 1 / 16 - HALF_TEXEL
static const float PER_HUE = 0.000061035f; // 1 / HUES_PER_TEXTURE
static const float PER_ROW_STEP = 0.000061038f; // 1 / (HUES_PER_TEXTURE - 1)

[[vk::binding(0, 0)]] cbuffer Uniforms
{
	// row vectors and rows in registers, as XNA's Matrix lies in memory
	row_major float4x4 MatrixTransform;
	row_major float4x4 WorldMatrix;
	float2 ViewportSize;
	float Brightlight;
	float CircleOfTransparencyRadius;
	// the backend's own from here on: the sign of y, -1 into a texture target (GL's row 0 is the bottom one, ours the top one), 1
	// into the back buffer
	float TargetSign;
	// 0.5 / ViewportSize and 1 / CircleOfTransparencyRadius: FNA works these out on the CPU too (fxc makes a preshader of them).
	// A GPU's division is not exact unless the divisor is a power of two, and the last bit decides which pixel a sprite's edge
	// takes and which texel a pixel gets.
	float2 HalfPixel;
	float InverseRadius;
};

// the bindings only keep DXC's texture and sampler together; the device sets the units by name
[[vk::combinedImageSampler]] [[vk::binding(1, 0)]] Texture2D<float4> Art;
[[vk::combinedImageSampler]] [[vk::binding(1, 0)]] SamplerState ArtSampler;
[[vk::combinedImageSampler]] [[vk::binding(2, 0)]] Texture2D<float4> Hues;
[[vk::combinedImageSampler]] [[vk::binding(2, 0)]] SamplerState HuesSampler;
[[vk::combinedImageSampler]] [[vk::binding(3, 0)]] Texture2D<float4> Lights;
[[vk::combinedImageSampler]] [[vk::binding(3, 0)]] SamplerState LightsSampler;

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
	[[vk::location(0)]] float3 TexCoord : TEXCOORD0;
	[[vk::location(1)]] float3 Normal : TEXCOORD1;
	[[vk::location(2)]] float3 Hue : TEXCOORD2;
	[[vk::location(3)]] float3 PixelPos : TEXCOORD3;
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
	// GL's depth is -1..1
	OUT.Position = float4(p.x, p.y * TargetSign, p.z * 2.0 - p.w, p.w);

	return OUT;
}

PS_INPUT QuadVertex
(
	[[vk::location(0)]] float3 Position : POSITION0,
	[[vk::location(1)]] float3 Normal : NORMAL0,
	[[vk::location(2)]] float3 TexCoord : TEXCOORD0,
	[[vk::location(3)]] float3 Hue : TEXCOORD1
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
	[[vk::location(0)]] float2 Corner : POSITION0,
	[[vk::location(1)]] float4 Source : TEXCOORD2, // x, y, w, h
	[[vk::location(2)]] float4 Destination : TEXCOORD3, // x, y, w, h (shadow: x, translated y, width, top-left x)
	[[vk::location(3)]] float2 DepthAlpha : TEXCOORD4, // depth, hue alpha (shadow: top-right x)
	[[vk::location(4)]] float4 Packed : TEXCOORD5 // hue index low, high, hue mode, effects (unnormalised bytes)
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

		if (inner < 0.0f)
			discard;

		if (mad(dist, InverseRadius, -1.0f) < 0.0f)
		{
			precise float t = inner * 6.666666506f; // / 0.15
			precise float t3 = t * (t * t);

			if (mad(alpha, t3, -0.02f) < 0.0f)
				discard;

			alpha *= t3;
		}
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
