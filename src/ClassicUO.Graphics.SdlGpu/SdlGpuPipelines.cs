// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Text;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>
    /// The pipelines: a program with a blend mode, a depth mode and the formats of a target, found by those packed into one
    /// integer. The ones that a normal frame uses are built at the start, any other at its first draw.
    /// </summary>
    internal sealed unsafe class SdlGpuPipelines : IDisposable
    {
        // the key: 3 bits of program, 4 of blend, 3 of depth, then those of the target: 2 of its depth buffer, 2 of its colour
        private const int BlendShift = 3, DepthShift = 7, BufferShift = 10, ColourShift = 12, Keys = 1 << 14;
        private const int Float = 1, Window = 2; // the colour, besides Rgba8: R32F, and the window's format
        internal const int ProgramMask = 7;

        private static readonly IntPtr Failed = -1;

        // The vertex buffers' slots are the same in every pipeline, each with one layout. SDL's Direct3D 12 driver sends the
        // strides when a buffer is bound, not when the pipeline changes, so they may not depend on the pipeline.
        internal const int QuadSlot = 0, InstanceSlot = 1, CornerSlot = 2;

        /// <summary>0,0 1,0 0,1 1,1: a strip of these has the triangles 0 1 2 and 1 3 2, those of the interface.</summary>
        internal static ReadOnlySpan<float> Corners => [0, 0, 1, 0, 0, 1, 1, 1];

        // in the order of GfxBlend
        private static readonly SDL_GPUColorTargetBlendState[] _blends =
        {
            Make(One, NotSourceAlpha, One, NotSourceAlpha), // AlphaBlend
            Make(SourceAlpha, One, SourceAlpha, One), // Additive
            default, // Opaque: off is (one, zero), and cheaper
            Make(Zero, SourceColour, One, Zero), // Multiply
            Make(One, One, One, Zero), // Screen
            Make(TargetColour, NotSourceAlpha, One, Zero), // ScreenLess
            Make(TargetColour, SourceColour, One, Zero), // HalfTransparent
            Make(SourceColour, NotSourceColour, One, Zero, SDL_GPUBlendOp.SDL_GPU_BLENDOP_REVERSE_SUBTRACT), // ShadowBlue
            Make(SourceAlpha, NotSourceAlpha, SourceAlpha, NotSourceAlpha), // NonPremultiplied
            Make(TargetColour, One, One, Zero), // AltLights
            Make(SourceAlpha, One, One, One), // LightBake
            Make(One, One, One, One), // BakedLight
            new() { enable_color_write_mask = true } // NoColour
        };

        private const SDL_GPUBlendFactor
            Zero = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO, One = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE,
            SourceColour = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, NotSourceColour = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_COLOR,
            SourceAlpha = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_ALPHA, NotSourceAlpha = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA,
            TargetColour = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR;

        private readonly SdlGpuCalls _api;
        private readonly IntPtr _device;
        private readonly SDL_GPUTextureFormat _depthFormat, _depthStencilFormat, _windowFormat;
        private readonly SdlGpuShaderFormat _format;
        private readonly IntPtr[] _pipelines = new IntPtr[Keys]; // zero: not asked for yet
        private readonly IntPtr[] _shaders = new IntPtr[2 * (ProgramMask + 1)];

        /// <param name="windowFormat">Of the window's texture, if it is drawn into.</param>
        /// <exception cref="InvalidOperationException">SDL cannot make one of the known pipelines. Nothing is left behind.</exception>
        public SdlGpuPipelines(SdlGpuCalls api, IntPtr device, SDL_GPUTextureFormat depthFormat, SDL_GPUTextureFormat depthStencilFormat, SDL_GPUTextureFormat windowFormat = default)
        {
            // Those of SDR. A picture in another one (linear, HDR) needs more than a pipeline: SDL's copy converts it.
            _windowFormat = windowFormat is Ordinary or SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM ? windowFormat : default;
            (_api, _device, _depthFormat, _depthStencilFormat) = (api, device, depthFormat, depthStencilFormat);
            var has = (SdlGpuShaderFormat)api.ShaderFormats(device);

            // Direct3D 12 may take both of its formats; DXBC is for the chips without shader model 6
            _format = (has & SdlGpuShaderFormat.Dxil) != 0 ? SdlGpuShaderFormat.Dxil
                : (has & SdlGpuShaderFormat.Dxbc) != 0 ? SdlGpuShaderFormat.Dxbc
                : (has & SdlGpuShaderFormat.Msl) != 0 ? SdlGpuShaderFormat.Msl : SdlGpuShaderFormat.Spirv;

            try
            {
                BuildKnown();
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        /// <summary>Gets each pipeline that could not be made during play, once, with SDL's reason. What it would draw is left out;
        /// the frame is not lost.</summary>
        public Action<string> FailedToBuild;

#if CUO_DEVTOOLS
        /// <summary>Gets each pipeline that was not known at the start, once.</summary>
        public Action<string> Log;
#endif

        private static SDL_GPUColorTargetBlendState Make(SDL_GPUBlendFactor source, SDL_GPUBlendFactor target, SDL_GPUBlendFactor alphaSource, SDL_GPUBlendFactor alphaTarget,
            SDL_GPUBlendOp operation = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD) => new()
        {
            enable_blend = true, src_color_blendfactor = source, dst_color_blendfactor = target, color_blend_op = operation,
            src_alpha_blendfactor = alphaSource, dst_alpha_blendfactor = alphaTarget, alpha_blend_op = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD
        };

        internal static SDL_GPUColorTargetBlendState Blend(GfxBlend blend) => _blends[(int)blend];

        /// <summary>A test on a part that the target does not have passes, as with FNA.</summary>
        internal static SDL_GPUDepthStencilState Depth(GfxDepth depth, GfxDepthBuffer buffer)
        {
            var state = new SDL_GPUDepthStencilState();

            if (UsesStencil(depth))
            {
                if (buffer == GfxDepthBuffer.DepthStencil)
                {
                    bool write = depth == GfxDepth.StencilWrite;
                    state.enable_stencil_test = true;
                    state.compare_mask = 255;
                    state.write_mask = (byte)(write ? 255 : 0);
                    state.front_stencil_state = state.back_stencil_state = new SDL_GPUStencilOpState
                    {
                        compare_op = write ? SDL_GPUCompareOp.SDL_GPU_COMPAREOP_ALWAYS : SDL_GPUCompareOp.SDL_GPU_COMPAREOP_NOT_EQUAL,
                        pass_op = write ? SDL_GPUStencilOp.SDL_GPU_STENCILOP_REPLACE : SDL_GPUStencilOp.SDL_GPU_STENCILOP_KEEP,
                        fail_op = SDL_GPUStencilOp.SDL_GPU_STENCILOP_KEEP, depth_fail_op = SDL_GPUStencilOp.SDL_GPU_STENCILOP_KEEP
                    };
                }
            }
            else if (depth != GfxDepth.Off && buffer != GfxDepthBuffer.None)
            {
                state.enable_depth_test = true;
                state.enable_depth_write = depth == GfxDepth.ReadWrite;
                state.compare_op = SDL_GPUCompareOp.SDL_GPU_COMPAREOP_LESS_OR_EQUAL;
            }

            return state;
        }

        internal static bool UsesStencil(GfxDepth depth) => depth >= GfxDepth.StencilWrite;

        /// <summary>How many of the texture slots, from 0 on, the program reads and SDL therefore wants bound.</summary>
        internal static int Samplers(GfxProgram program) => program == GfxProgram.LandClip ? 4 : program == GfxProgram.LandSurface ? 1 : 3;

        // ---- the key ----

        public static int State(GfxProgram program, GfxBlend blend, GfxDepth depth) => (int)program | (int)blend << BlendShift | (int)depth << DepthShift;

        public static int Target(GfxFormat format, GfxDepthBuffer depth) => (int)depth << BufferShift | (format == GfxFormat.R32F ? Float << ColourShift : 0);

        private const SDL_GPUTextureFormat Ordinary = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM;

        /// <summary>There are pipelines to draw into a window's texture of this format.</summary>
        public bool HasWindowFormat(SDL_GPUTextureFormat format) => format != default && format == _windowFormat;

        /// <summary>That of a pass on the window's texture, with our depth and stencil.</summary>
        public int WindowTarget => Target(GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil) | (_windowFormat == Ordinary ? 0 : Window << ColourShift);

        /// <returns>Zero if it cannot be made; that is told once.</returns>
        public IntPtr Get(int key)
        {
            IntPtr pipeline = _pipelines[key];

            if (pipeline == IntPtr.Zero)
            {
                pipeline = BuildInPlay(key);
            }

            return pipeline == Failed ? IntPtr.Zero : pipeline;
        }

        private IntPtr BuildInPlay(int key)
        {
#if CUO_DEVTOOLS
            Log?.Invoke($"SDL_GPU: built during play, a pipeline that is not among the known ones: {Name(key)}");
#endif

            try
            {
                return _pipelines[key] = Build(key);
            }
            catch (InvalidOperationException e)
            {
                if (!_api.IsLost)
                {
                    FailedToBuild?.Invoke(e.Message);
                }

                return _pipelines[key] = Failed;
            }
        }

        private static string Name(int key) =>
            $"{(GfxProgram)(key & ProgramMask)}, {(GfxBlend)(key >> BlendShift & 15)}, {(GfxDepth)(key >> DepthShift & 7)}, target with {(GfxDepthBuffer)(key >> BufferShift & 3)}{(key >> ColourShift) switch { Float => ", R32F", Window => ", the window", _ => "" }}";

        // ---- building ----

        // What the client draws in a frame, on a target like the back buffer: the world and its effects with and without the
        // depth, the lights and their stencils, the UI. The land clip is behind a switch: BuildLandClip.
        private void BuildKnown()
        {
            for (GfxProgram program = GfxProgram.Hue; program <= GfxProgram.HueInstanced; program += GfxProgram.HueInstanced - GfxProgram.Hue)
            {
                BuildKnown(program);

                foreach (GfxBlend blend in new[] { GfxBlend.AlphaBlend, GfxBlend.Opaque, GfxBlend.Additive })
                {
                    int key = State(program, blend, GfxDepth.Off) | Target(GfxFormat.Rgba8, GfxDepthBuffer.None);
                    _pipelines[key] = Build(key);
                }

                // the composite (RenderTargets.Draw), which is all that the client draws on the back buffer
                foreach (GfxBlend blend in _composite)
                {
                    int key = State(program, blend, GfxDepth.Off) | WindowTarget;

                    if (_windowFormat != default && _pipelines[key] == IntPtr.Zero)
                    {
                        _pipelines[key] = Build(key);
                    }
                }
            }
        }

        // the pictures and the fade, the border, the darkness, the alternative lights
        private static readonly GfxBlend[] _composite = { GfxBlend.AlphaBlend, GfxBlend.Opaque, GfxBlend.Multiply, GfxBlend.AltLights };

        private void BuildKnown(GfxProgram program)
        {
            for (var blend = GfxBlend.AlphaBlend; blend <= GfxBlend.BakedLight; blend++)
            {
                Known(blend, GfxDepth.Off);

                if (blend <= GfxBlend.NonPremultiplied)
                {
                    Known(blend, GfxDepth.ReadWrite);
                    Known(blend, GfxDepth.Read);
                }
            }

            Known(GfxBlend.NoColour, GfxDepth.StencilWrite);
            Known(GfxBlend.Additive, GfxDepth.StencilNotEqual);
            Known(GfxBlend.LightBake, GfxDepth.StencilNotEqual);

            void Known(GfxBlend blend, GfxDepth depth)
            {
                ref IntPtr pipeline = ref _pipelines[State(program, blend, depth) | Target(GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil)];

                if (pipeline == IntPtr.Zero || pipeline == Failed)
                {
                    pipeline = Build(State(program, blend, depth) | Target(GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil));
                }
            }
        }

        private string _landClip; // the answer below; "": ready

        /// <summary>See <see cref="GfxDevice.PrepareLandClip"/>. The surface is drawn opaque.</summary>
        public string BuildLandClip()
        {
            if (_landClip == null)
            {
                try
                {
                    int surface = State(GfxProgram.LandSurface, GfxBlend.Opaque, GfxDepth.ReadWrite) | Target(GfxFormat.R32F, GfxDepthBuffer.Depth);

                    if (_pipelines[surface] == IntPtr.Zero || _pipelines[surface] == Failed) // a draw may have built it
                    {
                        _pipelines[surface] = Build(surface);
                    }

                    BuildKnown(GfxProgram.LandClip);
                    _landClip = "";
                }
                catch (InvalidOperationException e)
                {
                    _landClip = e.Message;
                }
            }

            return _landClip.Length == 0 ? null : _landClip;
        }

        private IntPtr Shader(GfxProgram program, SdlGpuShaderStage stage)
        {
            ref IntPtr shader = ref _shaders[(int)program * 2 + (int)stage];

            if (shader == IntPtr.Zero)
            {
                SdlGpuShader source = SdlGpuShaders.Get(program, stage, _format);

                fixed (byte* code = source.Code)
                fixed (byte* entry = Encoding.UTF8.GetBytes(source.EntryPoint + "\0"))
                {
                    var info = new SDL_GPUShaderCreateInfo
                    {
                        code = code, code_size = (nuint)source.Code.Length, entrypoint = entry, format = (SDL_GPUShaderFormat)_format, stage = (SDL_GPUShaderStage)stage,
                        num_samplers = source.Samplers, num_uniform_buffers = 1
                    };
                    shader = _api.CreateShader(_device, info);
                }

                if (shader == IntPtr.Zero)
                {
                    throw new InvalidOperationException($"No shader {source.EntryPoint} ({_format}): {_api.Error}");
                }
            }

            return shader;
        }

        /// <exception cref="InvalidOperationException">SDL cannot make it.</exception>
        private IntPtr Build(int key)
        {
            var program = (GfxProgram)(key & ProgramMask);
            var buffer = (GfxDepthBuffer)(key >> BufferShift & 3);
            bool instances = program == GfxProgram.HueInstanced;

            var buffers = stackalloc SDL_GPUVertexBufferDescription[]
            {
                new() { slot = QuadSlot, pitch = 48 },
                new() { slot = InstanceSlot, pitch = 44, input_rate = SDL_GPUVertexInputRate.SDL_GPU_VERTEXINPUTRATE_INSTANCE },
                new() { slot = CornerSlot, pitch = 8 }
            };
            const SDL_GPUVertexElementFormat
                Two = SDL_GPUVertexElementFormat.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT2, Three = SDL_GPUVertexElementFormat.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT3,
                Four = SDL_GPUVertexElementFormat.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT4, Bytes = SDL_GPUVertexElementFormat.SDL_GPU_VERTEXELEMENTFORMAT_UBYTE4;
            var quad = stackalloc SDL_GPUVertexAttribute[]
            {
                new() { location = 0, buffer_slot = QuadSlot, format = Three }, new() { location = 1, buffer_slot = QuadSlot, format = Three, offset = 12 },
                new() { location = 2, buffer_slot = QuadSlot, format = Three, offset = 24 }, new() { location = 3, buffer_slot = QuadSlot, format = Three, offset = 36 }
            };
            var instance = stackalloc SDL_GPUVertexAttribute[]
            {
                new() { location = 0, buffer_slot = CornerSlot, format = Two }, new() { location = 1, buffer_slot = InstanceSlot, format = Four },
                new() { location = 2, buffer_slot = InstanceSlot, format = Four, offset = 16 }, new() { location = 3, buffer_slot = InstanceSlot, format = Two, offset = 32 },
                new() { location = 4, buffer_slot = InstanceSlot, format = Bytes, offset = 40 }
            };
            var colour = new SDL_GPUColorTargetDescription
            {
                format = (key >> ColourShift) switch { Float => SdlGpuGfxDevice.Format(GfxFormat.R32F), Window => _windowFormat, _ => Ordinary }, blend_state = Blend((GfxBlend)(key >> BlendShift & 15))
            };
            var info = new SDL_GPUGraphicsPipelineCreateInfo
            {
                vertex_shader = Shader(program, SdlGpuShaderStage.Vertex),
                fragment_shader = Shader(program, SdlGpuShaderStage.Fragment),
                vertex_input_state = new SDL_GPUVertexInputState
                {
                    vertex_buffer_descriptions = buffers, num_vertex_buffers = 3, vertex_attributes = instances ? instance : quad, num_vertex_attributes = instances ? 5u : 4u
                },
                primitive_type = instances ? SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLESTRIP : SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLELIST,
                rasterizer_state = new SDL_GPURasterizerState
                {
                    cull_mode = SDL_GPUCullMode.SDL_GPU_CULLMODE_BACK, front_face = SDL_GPUFrontFace.SDL_GPU_FRONTFACE_CLOCKWISE, enable_depth_clip = true
                },
                depth_stencil_state = Depth((GfxDepth)(key >> DepthShift & 7), buffer),
                target_info = new SDL_GPUGraphicsPipelineTargetInfo
                {
                    color_target_descriptions = &colour, num_color_targets = 1, has_depth_stencil_target = buffer != GfxDepthBuffer.None,
                    depth_stencil_format = buffer == GfxDepthBuffer.None ? default : buffer == GfxDepthBuffer.Depth ? _depthFormat : _depthStencilFormat
                }
            };
            IntPtr pipeline = _api.CreatePipeline(_device, info);

            return pipeline != IntPtr.Zero ? pipeline : throw new InvalidOperationException($"No pipeline ({Name(key)}): {_api.Error}");
        }

        public void Dispose()
        {
            foreach (ref IntPtr pipeline in _pipelines.AsSpan())
            {
                if (pipeline != IntPtr.Zero && pipeline != Failed)
                {
                    _api.ReleasePipeline(_device, pipeline);
                }

                pipeline = IntPtr.Zero;
            }

            foreach (ref IntPtr shader in _shaders.AsSpan())
            {
                if (shader != IntPtr.Zero)
                {
                    _api.ReleaseShader(_device, shader);
                }

                shader = IntPtr.Zero;
            }
        }
    }
}
