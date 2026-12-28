// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using System.Runtime.InteropServices;
using static SDL3.SDL;
using static SDL3.SdlNative;

namespace Uo.Render;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CotProbeInput
{
    public SpriteInstance Instance;
    public float AnchorX, AnchorY, PadX, PadY;
}

// Raw probe I/O boundary for device-free diagnostics. Selection and expected snapshots stay in Run.
public interface ICotProbeTransport
{
    bool Pending { get; }
    bool Submit(ReadOnlySpan<CotProbeInput> inputs, FrameUniforms uniforms, long generation);
    bool TryRead(Span<byte> rgba, out long generation, out int count);
}

public sealed unsafe partial class Renderer
{
    public const int CotProbeWidth = 8192, CotProbeRows = 4;
    public const int CotProbeCapacity = CotProbeWidth * CotProbeRows;
    IntPtr _cotProbeVs, _cotProbePs, _cotProbePipe, _cotProbeBuffer, _cotProbeUpload, _cotProbeDownload, _cotProbeTexture, _cotProbeFence;
    long _cotProbeGeneration;
    int _cotProbeCount;

    public ICotProbeTransport CotProbeTransport;
    public bool CotProbePending => CotProbeTransport?.Pending ?? (_cotProbeFence != IntPtr.Zero);

    void EnsureCotProbe()
    {
        if (_cotProbePipe != IntPtr.Zero) return;
        _cotProbeVs = CreateShader("cot_probe_vs", "VSCotProbe", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, 0, 1, 1);
        _cotProbePs = CreateShader("cot_probe_ps", "PSCotProbe", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 0, 0, 0);
        _cotProbeBuffer = CreateBuffer((uint)(CotProbeCapacity * sizeof(CotProbeInput)), "CoT probe samples");
        _cotProbeUpload = CreateTransfer((uint)(CotProbeCapacity * sizeof(CotProbeInput)), true);
        _cotProbeDownload = CreateTransfer(CotProbeCapacity * 4, false);
        _cotProbeTexture = CreateNamedTexture(Device, new SDL_GPUTextureCreateInfo
        {
            type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D,
            format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM,
            usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET,
            width = CotProbeWidth, height = CotProbeRows, layer_count_or_depth = 1, num_levels = 1,
        }, "CoT unit-coverage probe", this);
        var color = new SDL_GPUColorTargetDescription { format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM };
        var info = new SDL_GPUGraphicsPipelineCreateInfo
        {
            vertex_shader = _cotProbeVs, fragment_shader = _cotProbePs,
            primitive_type = SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLELIST,
            rasterizer_state = new SDL_GPURasterizerState
            {
                fill_mode = SDL_GPUFillMode.SDL_GPU_FILLMODE_FILL,
                cull_mode = SDL_GPUCullMode.SDL_GPU_CULLMODE_NONE, enable_depth_clip = true,
            },
            target_info = new SDL_GPUGraphicsPipelineTargetInfo { color_target_descriptions = &color, num_color_targets = 1 },
        };
        _cotProbePipe = SDL_CreateGPUGraphicsPipeline(Device, in info);
        if (_cotProbePipe == IntPtr.Zero) NotMade("CoT probe pipeline");
        if (_cotProbePipe == IntPtr.Zero) throw new Exception("CoT probe pipeline: " + SDL_GetError());
    }

    /// <summary>Never waits on the GPU; the caller retains expected values until this generation retires.</summary>
    public bool TryReadCotProbe(Span<byte> rgba, out long generation, out int count)
    {
        if (CotProbeTransport != null) return CotProbeTransport.TryRead(rgba, out generation, out count);
        generation = _cotProbeGeneration;
        count = _cotProbeCount;
        if (_cotProbeFence == IntPtr.Zero || !SDL_QueryGPUFence(Device, _cotProbeFence)) return false;
        SDL_ReleaseGPUFence(Device, _cotProbeFence);
        _cotProbeFence = IntPtr.Zero;
        var p = SDL_MapGPUTransferBuffer(Device, _cotProbeDownload, false);
        if (p == IntPtr.Zero) throw new Exception("CoT probe map: " + SDL_GetError());
        new ReadOnlySpan<byte>((void*)p, count * 4).CopyTo(rgba);
        SDL_UnmapGPUTransferBuffer(Device, _cotProbeDownload);
        return true;
    }

    public bool SubmitCotProbe(ReadOnlySpan<CotProbeInput> inputs, FrameUniforms uniforms, long generation)
    {
        if (CotProbeTransport != null) return CotProbeTransport.Submit(inputs, uniforms, generation);
        if (_cotProbeFence != IntPtr.Zero || inputs.Length == 0) return false;
        if (inputs.Length > CotProbeCapacity) throw new ArgumentOutOfRangeException(nameof(inputs));
        EnsureCotProbe();
        if (_cotProbeTexture == IntPtr.Zero) return false; // it was not made: no probe
        uint bytes = (uint)(inputs.Length * sizeof(CotProbeInput));
        var ptr = SDL_MapGPUTransferBuffer(Device, _cotProbeUpload, false);
        if (ptr == IntPtr.Zero) throw new Exception("CoT probe upload map: " + SDL_GetError());
        inputs.CopyTo(new Span<CotProbeInput>((void*)ptr, inputs.Length));
        SDL_UnmapGPUTransferBuffer(Device, _cotProbeUpload);
        var cmd = SDL_AcquireGPUCommandBuffer(Device);
        var copy = SDL_BeginGPUCopyPass(cmd);
        var src = new SDL_GPUTransferBufferLocation { transfer_buffer = _cotProbeUpload };
        var dst = new SDL_GPUBufferRegion { buffer = _cotProbeBuffer, size = bytes };
        SDL_UploadToGPUBuffer(copy, in src, in dst, false);
        SDL_EndGPUCopyPass(copy);
        var color = new SDL_GPUColorTargetInfo
        {
            texture = _cotProbeTexture,
            load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE,
        };
        var pass = SDL_BeginGPURenderPass(cmd, &color, 1, null);
        SDL_BindGPUGraphicsPipeline(pass, _cotProbePipe);
        var buffer = _cotProbeBuffer;
        SDL_BindGPUVertexStorageBuffers(pass, 0, new Span<IntPtr>(&buffer, 1), 1);
        SDL_PushGPUVertexUniformData(cmd, 0, (IntPtr)(&uniforms), (uint)sizeof(FrameUniforms));
        SDL_DrawGPUPrimitives(pass, 6, (uint)inputs.Length, 0, 0);
        SDL_EndGPURenderPass(pass);
        copy = SDL_BeginGPUCopyPass(cmd);
        var texture = new SDL_GPUTextureRegion { texture = _cotProbeTexture, w = CotProbeWidth, h = CotProbeRows, d = 1 };
        var download = new SDL_GPUTextureTransferInfo { transfer_buffer = _cotProbeDownload, pixels_per_row = CotProbeWidth, rows_per_layer = CotProbeRows };
        SDL_DownloadFromGPUTexture(copy, in texture, in download);
        SDL_EndGPUCopyPass(copy);
        _cotProbeFence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
        if (_cotProbeFence == IntPtr.Zero) throw new Exception("CoT probe submit: " + SDL_GetError());
        _cotProbeGeneration = generation;
        _cotProbeCount = inputs.Length;
        return true;
    }

    void DisposeCotProbe()
    {
        if (_cotProbeFence != IntPtr.Zero)
        {
            // Device loss must not strand the probe or the rest of Renderer.Dispose.
            try { WaitAndReleaseFence(_cotProbeFence, "CoT probe"); }
            catch (GpuFenceException e) { Console.Error.WriteLine("renderer dispose: " + e.Message); }
            finally { _cotProbeFence = IntPtr.Zero; }
        }
        if (_cotProbeTexture != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _cotProbeTexture);
        if (_cotProbeBuffer != IntPtr.Zero) SDL_ReleaseGPUBuffer(Device, _cotProbeBuffer);
        if (_cotProbeUpload != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(Device, _cotProbeUpload);
        if (_cotProbeDownload != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(Device, _cotProbeDownload);
        if (_cotProbePipe != IntPtr.Zero) SDL_ReleaseGPUGraphicsPipeline(Device, _cotProbePipe);
        if (_cotProbeVs != IntPtr.Zero) SDL_ReleaseGPUShader(Device, _cotProbeVs);
        if (_cotProbePs != IntPtr.Zero) SDL_ReleaseGPUShader(Device, _cotProbePs);
    }
}
#endif
