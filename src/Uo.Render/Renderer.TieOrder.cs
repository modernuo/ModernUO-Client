using System.Runtime.InteropServices;
using static SDL3.SDL;
using static SDL3.SdlNative;

namespace Uo.Render;

public sealed unsafe partial class Renderer
{
    IntPtr _tieWinner, _tieBuffer, _tieTransfer;
    IntPtr _vsTie, _psTieOpaque, _psTieAlpha;
    uint _tieWidth, _tieHeight, _tieCapacity;
    readonly Dictionary<(SDL_GPUTextureFormat Format, InstanceBlend Blend, bool Opaque), IntPtr> _tiePipelines = new();
    public long TieWinnerBytes => (long)_tieWidth * _tieHeight * 4;

    void EnsureTieShaders()
    {
        if (_vsTie == IntPtr.Zero) _vsTie = CreateShader("sprite_vstie", "VSMain", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, 0, 4, 2);
        if (_psTieOpaque == IntPtr.Zero) _psTieOpaque = CreateShader("sprite_pstieopaque", "PSTieOpaque", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 3, 1, 0);
        if (_psTieAlpha == IntPtr.Zero) _psTieAlpha = CreateShader("sprite_pstiealpha", "PSTieAlpha", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 4, 2, 0);
    }

    // The tie-order resources are created mid-frame. A failed create or map (VK_ERROR_DEVICE_LOST after a driver
    // reset, or a refused allocation) returns false and the frame fails as a failed submit does (FailTieFrame), so
    // GpuWorldRenderer reports it to GpuDeviceLost instead of an exception escaping the frame.
    bool EnsureTieWinner(bool enabled, uint width, uint height)
    {
        if (!enabled)
        {
            if (_tieWinner != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _tieWinner);
            _tieWinner = IntPtr.Zero; _tieWidth = _tieHeight = 0;
            return true;
        }
        if (_tieWinner != IntPtr.Zero && _tieWidth == width && _tieHeight == height) return true;
        if (_tieWinner != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _tieWinner);
        _tieWinner = IntPtr.Zero; _tieWidth = _tieHeight = 0;
        _tieWinner = CreateNamedTexture(Device, new SDL_GPUTextureCreateInfo
        {
            type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D,
            format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R32_UINT,
            usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER,
            width = width, height = height, layer_count_or_depth = 1, num_levels = 1,
        }, $"Uo.Render opaque winner {width}x{height}", this);
        if (_tieWinner == IntPtr.Zero) return false;
        _tieWidth = width; _tieHeight = height;
        return true;
    }

    /// <summary>Ends a frame whose tie-order resources could not be created: submits what is recorded (as an undrawable
    /// frame does) and counts it in <see cref="SubmitFailures"/> with the create's error.</summary>
    bool FailTieFrame(IntPtr cmd)
    {
        string error = "explicit tie order: " + SDL_GetError();
        SubmitFrame(cmd);
        SubmitFailures++;
        LastSubmitError = error;
        return false;
    }

    bool UploadTieDraws(IntPtr copy, in FrameInput frame)
    {
        int count = checked(frame.TieOpaqueCount + frame.TieAlphaCount);
        uint bytes = checked((uint)count * (uint)sizeof(TieDraw));
        if (bytes == 0) return true;
        if (_tieCapacity < bytes)
        {
            uint capacity = System.Numerics.BitOperations.RoundUpToPowerOf2(bytes);
            IntPtr nextBuffer = TryCreateBuffer(capacity, "explicit tie indirection");
            if (nextBuffer == IntPtr.Zero) return false;
            IntPtr nextTransfer = TryCreateTransfer(capacity, true);
            if (nextTransfer == IntPtr.Zero) { SDL_ReleaseGPUBuffer(Device, nextBuffer); return false; }
            if (_tieBuffer != IntPtr.Zero) SDL_ReleaseGPUBuffer(Device, _tieBuffer);
            if (_tieTransfer != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(Device, _tieTransfer);
            _tieBuffer = nextBuffer; _tieTransfer = nextTransfer; _tieCapacity = capacity;
        }
        void* mapped = (void*)SDL_MapGPUTransferBuffer(Device, _tieTransfer, true);
        if (mapped == null)
        {
            Refused("tie order map");
            return false;
        }
        fixed (TieDraw* source = frame.TieDraws) Buffer.MemoryCopy(source, mapped, bytes, bytes);
        SDL_UnmapGPUTransferBuffer(Device, _tieTransfer);
        var src = new SDL_GPUTransferBufferLocation { transfer_buffer = _tieTransfer };
        var dst = new SDL_GPUBufferRegion { buffer = _tieBuffer, size = bytes };
        SDL_UploadToGPUBuffer(copy, in src, in dst, true);
        RenderDiagnostics.Add(DiagMetric.BufferUploadBytes, bytes);
        RenderDiagnostics.Add(DiagMetric.BufferUploadCalls, 1);
        return true;
    }

    IntPtr TiePipeline(SDL_GPUTextureFormat format, InstanceBlend blend, bool opaque)
    {
        var key = (format, blend, opaque);
        if (_tiePipelines.TryGetValue(key, out var pipeline)) return pipeline;
        SDL_GPUColorTargetBlendState? state = null;
        if (!opaque && blend is not (InstanceBlend.Normal or InstanceBlend.NormalOrdered or InstanceBlend.Screen))
        {
            (SDL_GPUBlendFactor src, SDL_GPUBlendFactor dst, SDL_GPUBlendOp op) = blend switch
            {
                InstanceBlend.Multiply => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
                InstanceBlend.ScreenLess => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
                InstanceBlend.NormalHalf => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
                InstanceBlend.ShadowBlue => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_REVERSE_SUBTRACT),
                _ => throw new ArgumentOutOfRangeException(nameof(blend)),
            };
            state = new SDL_GPUColorTargetBlendState
            {
                enable_blend = true, src_color_blendfactor = src, dst_color_blendfactor = dst, color_blend_op = op,
                src_alpha_blendfactor = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE,
                dst_alpha_blendfactor = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO,
                alpha_blend_op = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD,
            };
        }
        pipeline = CreatePipeline(format, !opaque, state, tie: true);
        _tiePipelines.Add(key, pipeline);
        return pipeline;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct TieUniforms { public uint Base; public int Camera; public uint Pad0, Pad1; }

    void BindTie(IntPtr pass, IntPtr pipeline, ref FrameInput frame, bool alpha, int vx, int vy, int vw, int vh)
    {
        Bind(pass, pipeline, ref frame, vx, vy, vw, vh);
        Span<IntPtr> buffer = stackalloc IntPtr[1] { _tieBuffer };
        SDL_BindGPUVertexStorageBuffers(pass, 3, buffer, 1);
        if (alpha)
        {
            Span<SDL_GPUTextureSamplerBinding> winner = stackalloc SDL_GPUTextureSamplerBinding[1]
                { new() { texture = _tieWinner, sampler = _samplerPoint } };
            SDL_BindGPUFragmentSamplers(pass, 3, winner, 1);
            SDL_BindGPUFragmentStorageBuffers(pass, 1, buffer, 1);
        }
    }

    void DrawExplicitTieObjects(IntPtr cmd, ref FrameInput frame, ref FrameUniforms uniforms,
        ref SDL_GPUColorTargetInfo color, ref SDL_GPUDepthStencilTargetInfo depth,
        SDL_GPUTextureFormat format, int vx, int vy, int vw, int vh)
    {
        SDL_GPUColorTargetInfo* colors = stackalloc SDL_GPUColorTargetInfo[2];
        colors[0] = color;
        colors[1] = new SDL_GPUColorTargetInfo
        {
            texture = _tieWinner, clear_color = new SDL_FColor(),
            load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE, cycle = true,
        };
        depth.store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE;
        var tie = new TieUniforms { Camera = TieDepth.Primary(uniforms.CamDepth, true) };
        fixed (SDL_GPUDepthStencilTargetInfo* d = &depth)
        fixed (FrameUniforms* u = &uniforms)
        {
            var pass = SDL_BeginGPURenderPass(cmd, colors, 2, d);
            if (pass == IntPtr.Zero) throw new InvalidOperationException("opaque winner pass: " + SDL_GetError());
            if (frame.TieOpaqueCount > 0)
            {
                BindTie(pass, TiePipeline(format, InstanceBlend.Normal, true), ref frame, false, vx, vy, vw, vh);
                uniforms.Pass = 0;
                SDL_PushGPUVertexUniformData(cmd, 0, (IntPtr)u, (uint)sizeof(FrameUniforms));
                SDL_PushGPUVertexUniformData(cmd, 1, (IntPtr)(&tie), (uint)sizeof(TieUniforms));
                SDL_DrawGPUPrimitives(pass, 6, (uint)frame.TieOpaqueCount, 0, 0);
                DrawCalls++;
            }
            SDL_EndGPURenderPass(pass);
            if (frame.TieAlphaCount == 0) return;
            colors[0].load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD; colors[0].cycle = false;
            depth.load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD; depth.cycle = false;
            depth.store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_DONT_CARE;
            pass = SDL_BeginGPURenderPass(cmd, colors, 1, d);
            if (pass == IntPtr.Zero) throw new InvalidOperationException("winner alpha pass: " + SDL_GetError());
            uniforms.Pass = 1;
            for (int r = 0; r < frame.TransRunCount; r++)
            {
                var run = frame.TransRuns[r];
                BindTie(pass, TiePipeline(format, run.Blend, false), ref frame, true, vx, vy, vw, vh);
                tie.Base = checked((uint)(frame.TieOpaqueCount + run.Start));
                SDL_PushGPUVertexUniformData(cmd, 0, (IntPtr)u, (uint)sizeof(FrameUniforms));
                SDL_PushGPUVertexUniformData(cmd, 1, (IntPtr)(&tie), (uint)sizeof(TieUniforms));
                SDL_DrawGPUPrimitives(pass, 6, (uint)run.Count, 0, 0);
                DrawCalls++;
            }
            SDL_EndGPURenderPass(pass);
        }
    }

    void DisposeTieOrder()
    {
        if (_tieWinner != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _tieWinner);
        if (_tieBuffer != IntPtr.Zero) SDL_ReleaseGPUBuffer(Device, _tieBuffer);
        if (_tieTransfer != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(Device, _tieTransfer);
        foreach (var pipeline in _tiePipelines.Values) SDL_ReleaseGPUGraphicsPipeline(Device, pipeline);
        if (_vsTie != IntPtr.Zero) SDL_ReleaseGPUShader(Device, _vsTie);
        if (_psTieOpaque != IntPtr.Zero) SDL_ReleaseGPUShader(Device, _psTieOpaque);
        if (_psTieAlpha != IntPtr.Zero) SDL_ReleaseGPUShader(Device, _psTieAlpha);
    }
}
