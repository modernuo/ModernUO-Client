using System.Runtime.InteropServices;
using static SDL3.SDL;
using static SDL3.SdlNative;

namespace Uo.Render;

public sealed unsafe partial class Renderer
{
    IntPtr _landSurface, _landAnchorBuffer, _landAnchorTransfer;
    IntPtr _vsLandClip, _psLandClip, _vsLandSurface, _psLandSurface;
    IntPtr _landColorPipeline, _landTranslucentPipeline, _landSurfacePipeline;
    SDL_GPUTextureFormat _landColorFormat;
    uint _landW, _landH, _landAnchorCapacity;
    bool _landClipFrame, _landClipPrepared, _landInactiveCached;
    bool? _supportsLandSurface;
    uint _landPreparedDepth;
    int _landPreparedSamples;
    SDL_GPUTextureFormat _landPreparedFormat;
    string _landPreparedHostReason;
    IntPtr _landPreparedHostTarget;
    bool _landSurfaceOwned;
    string _landFailure;
    (bool Requested, uint Width, uint Height, SDL_GPUTextureFormat Format, bool Geo, int Samples)? _landRequest;
    IntPtr _landCommand;
    uint _landPass;
    public string LandClipInactiveReason { get; private set; } = "disabled";
    public bool LandClipActive => _landClipFrame;
    public float LandSurfaceCameraQ { get; private set; }
    public string LandClipFailureReason => _landFailure;
    public long LandSurfaceBytes => (long)_landW * _landH * 4;
    public long LandAnchorBytes => _landAnchorCapacity * 8L;
    public bool SupportsLandSurface => _supportsLandSurface ??= SDL_GPUTextureSupportsFormat(Device, SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R32_FLOAT,
        SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER);

    [StructLayout(LayoutKind.Sequential)]
    struct LandUniforms
    {
        public uint DynamicFirst, Pass;
        public float CameraQ;
        public uint DynamicCount;
    }

    enum LandFrameState { Disabled, Refused, Active }
    readonly struct RefusedLandSubmission { }

    LandFrameState SelectLandFrame(ref FrameInput f, uint w, uint h, SDL_GPUTextureFormat format, bool drawable)
    {
        if (!f.LandClip && !_landClipPrepared) return LandFrameState.Disabled;
        if (PrepareLandFrame(ref f, w, h, format, drawable)) return LandFrameState.Active;
        return f.LandClip ? LandFrameState.Refused : LandFrameState.Disabled;
    }

    bool PrepareLandFrame(ref FrameInput f, uint w, uint h, SDL_GPUTextureFormat format, bool drawable)
    {
        if (!f.StreamOnly && Mode != RendererMode.Window)
            UpdateLandClipRequest(f.LandClip, w, h, format, f.Uniforms.DepthModel != 0, f.LandClipSamples);
        PrepareLandClip(in f);
        if (_landClipFrame && drawable) PrepareLandDraw(ref f, w, h, format);
        return _landClipFrame;
    }

    bool PrepareWindowLandFrame(ref FrameInput f, uint w, uint h, SDL_GPUTextureFormat format)
    {
        UpdateLandClipRequest(f.LandClip, w, h, format, f.Uniforms.DepthModel != 0, f.LandClipSamples);
        if (_landClipFrame) PrepareLandDraw(ref f, w, h, format);
        return _landClipFrame;
    }

    /// <summary>Invalidate a native refusal only when the requested target or settings change. Hosts call this
    /// before reading the failure reason, including on held frames; a replacement device has a new renderer.</summary>
    public void UpdateLandClipRequest(bool requested, uint width, uint height, SDL_GPUTextureFormat format, bool geo, int samples)
    {
        var request = (requested, width, height, format, geo, samples);
        if (_landRequest == request) return;
        bool changed = _landRequest.HasValue;
        _landRequest = request;
        // The first window size arrives after uploads and may follow an allocation refusal in this frame.
        if (!changed) return;
        _landFailure = null;
        _landInactiveCached = false;
    }

    void PrepareLandClip(in FrameInput f)
    {
        if (!f.LandClip)
        {
            if (!_landClipPrepared) return;
            _landClipFrame = _landClipPrepared = _landInactiveCached = false;
            _landFailure = null;
            LandClipInactiveReason = "disabled";
            ReleaseLandImages();
            return;
        }
        var format = Mode == RendererMode.External ? f.TargetFormat : ColorFormat;
        if (_landInactiveCached && _landPreparedFormat == format && _landPreparedDepth == f.Uniforms.DepthModel &&
            _landPreparedSamples == f.LandClipSamples && _landPreparedHostReason == f.LandClipHostReason &&
            _landPreparedHostTarget == f.LandSurfaceTarget) return;
        _landInactiveCached = false;
        _landClipPrepared = true;
        bool supported = format is SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM or SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM;
        if (supported && _landFailure == null && f.Uniforms.DepthModel == 0 && f.LandClipSamples <= 1 && f.LandClipHostReason == null)
            supported = SupportsLandSurface;
        LandClipInactiveReason = LandSurface.InactiveReason(f.LandClip, f.Uniforms.DepthModel != 0, f.LandClipSamples, supported);
        if (LandClipInactiveReason == null && f.LandClipHostReason != null) LandClipInactiveReason = f.LandClipHostReason;
        if (LandClipInactiveReason == null && _landFailure != null) LandClipInactiveReason = _landFailure;
        _landClipFrame = LandClipInactiveReason == null;
        if (!_landClipFrame)
        {
            if (_landSurface != IntPtr.Zero || _landAnchorBuffer != IntPtr.Zero) ReleaseLandImages();
            CacheLandInactive(in f, format);
            return;
        }
        try
        {
            EnsureLandShaders();
            uint count = (uint)Math.Max(1, f.DynamicCount);
            if (count > _landAnchorCapacity)
            {
                uint capacity = Math.Max(count, _landAnchorCapacity * 2);
                IntPtr buffer = IntPtr.Zero, transfer = IntPtr.Zero;
                try
                {
                    buffer = CreateBuffer(capacity * 4, "land physical anchors");
                    transfer = CreateTransfer(capacity * 4, true);
                }
                catch
                {
                    if (buffer != IntPtr.Zero && !DeviceIsLost) SDL_ReleaseGPUBuffer(Device, buffer);
                    if (transfer != IntPtr.Zero && !DeviceIsLost) SDL_ReleaseGPUTransferBuffer(Device, transfer);
                    throw;
                }
                if (_landAnchorBuffer != IntPtr.Zero) SDL_ReleaseGPUBuffer(Device, _landAnchorBuffer);
                if (_landAnchorTransfer != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(Device, _landAnchorTransfer);
                _landAnchorBuffer = buffer; _landAnchorTransfer = transfer; _landAnchorCapacity = capacity;
            }
            if (f.DynamicCount > 0)
            {
                if (f.LandAnchors == null || f.LandAnchors.Length < f.DynamicCount) throw new InvalidOperationException("missing physical anchors");
                var mapped = (float*)SDL_MapGPUTransferBuffer(Device, _landAnchorTransfer, true);
                if (mapped == null) Refused("land anchor map");
                if (mapped == null) throw new InvalidOperationException("land anchor transfer: " + SDL_GetError());
                try
                {
                    for (int i = 0; i < f.DynamicCount; i++) mapped[i] = f.LandAnchors[i];
                }
                finally { SDL_UnmapGPUTransferBuffer(Device, _landAnchorTransfer); }
            }
        }
        catch (Exception ex) when (!DeviceIsLost)
        {
            _landFailure = "target format/allocation: " + ex.Message;
            LandClipInactiveReason = _landFailure;
            _landClipFrame = false;
            ReleaseLandImages();
            CacheLandInactive(in f, format);
        }
    }

    void CacheLandInactive(in FrameInput f, SDL_GPUTextureFormat format)
    {
        _landInactiveCached = true;
        _landPreparedFormat = format;
        _landPreparedDepth = f.Uniforms.DepthModel;
        _landPreparedSamples = f.LandClipSamples;
        _landPreparedHostReason = f.LandClipHostReason;
        _landPreparedHostTarget = f.LandSurfaceTarget;
    }

    void EnsureLandShaders()
    {
        if (_vsLandClip == IntPtr.Zero) _vsLandClip = CreateShader("sprite_vslandclip", "VSMain", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, 0, 4, 2);
        if (_psLandClip == IntPtr.Zero) _psLandClip = CreateShader("sprite_pslandclip", "PSMain", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 4, 1, 0);
        if (_vsLandSurface == IntPtr.Zero) _vsLandSurface = CreateShader("sprite_vslandsurface", "VSMain", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, 0, 4, 2);
        if (_psLandSurface == IntPtr.Zero) _psLandSurface = CreateShader("sprite_pslandsurface", "PSLandSurface", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 3, 1, 0);
    }

    void UploadLandAnchors(IntPtr copy, in FrameInput f)
    {
        if (!_landClipFrame || f.DynamicCount == 0) return;
        var src = new SDL_GPUTransferBufferLocation { transfer_buffer = _landAnchorTransfer };
        var dst = new SDL_GPUBufferRegion { buffer = _landAnchorBuffer, size = (uint)f.DynamicCount * 4 };
        SDL_UploadToGPUBuffer(copy, in src, in dst, true);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.AnchorUpload(this, in f, dst.buffer, dst.size);
#endif
        RenderDiagnostics.Add(DiagMetric.BufferUploadBytes, dst.size);
        RenderDiagnostics.Add(DiagMetric.BufferUploadCalls, 1);
    }

    readonly System.Collections.Generic.List<(SDL_GPUTextureFormat Format, bool Geo, InstanceBlend Blend, IntPtr Pipeline)> _landBlendPipelines = new();
    System.Collections.Generic.List<(SDL_GPUTextureFormat Format, IntPtr Opaque, IntPtr Translucent)> _landPipelines;

    (IntPtr Opaque, IntPtr Translucent) LandPipelines(SDL_GPUTextureFormat format)
    {
        _landPipelines ??= new();
        foreach (var p in _landPipelines)
            if (p.Format == format) return (p.Opaque, p.Translucent);
        var opaque = CreatePipeline(format, false, landClip: true);
        IntPtr translucent;
        try { translucent = CreatePipeline(format, true, landClip: true); }
        catch { if (!DeviceIsLost) SDL_ReleaseGPUGraphicsPipeline(Device, opaque); throw; }
        _landPipelines.Add((format, opaque, translucent));
        return (opaque, translucent);
    }

    IntPtr LandBlendPipeline(SDL_GPUTextureFormat format, InstanceBlend blend, bool geo = false)
    {
        foreach (var p in _landBlendPipelines)
            if (p.Format == format && p.Geo == geo && p.Blend == blend) return p.Pipeline;
        if (blend is InstanceBlend.NormalOrdered or InstanceBlend.Screen)
        {
            var ordered = CreatePipeline(format, true, null, geo, effect: true, landClip: true);
            _landBlendPipelines.Add((format, geo, blend, ordered));
            return ordered;
        }
        (SDL_GPUBlendFactor src, SDL_GPUBlendFactor dst, SDL_GPUBlendOp op) = blend switch
        {
            InstanceBlend.Multiply => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
            InstanceBlend.ScreenLess => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
            InstanceBlend.NormalHalf => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
            InstanceBlend.ShadowBlue => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_REVERSE_SUBTRACT),
            _ => throw new ArgumentOutOfRangeException(nameof(blend)),
        };
        var state = new SDL_GPUColorTargetBlendState
        {
            enable_blend = true,
            src_color_blendfactor = src,
            dst_color_blendfactor = dst,
            color_blend_op = op,
            src_alpha_blendfactor = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE,
            dst_alpha_blendfactor = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO,
            alpha_blend_op = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD,
        };
        var pipeline = CreatePipeline(format, true, state, geo, effect: true, landClip: true);
        _landBlendPipelines.Add((format, geo, blend, pipeline));
        return pipeline;
    }

    void BindChecked(IntPtr pass, IntPtr pipeline, ref FrameInput f, int vx, int vy, int vw, int vh, bool sampleSurface = true)
    {
        SDL_BindGPUGraphicsPipeline(pass, pipeline);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Bound(this, pipeline, in f, sampleSurface);
#endif
        var vp = new SDL_GPUViewport { x = vx, y = vy, w = vw, h = vh, min_depth = 0, max_depth = 1 };
        SDL_SetGPUViewport(pass, in vp);
        var sc = new SDL_Rect { x = vx, y = vy, w = vw, h = vh };
        SDL_SetGPUScissor(pass, in sc);
        Span<IntPtr> bufs = stackalloc IntPtr[3] { InstanceBuffer, _frameTableBuf, _pageTableBuf };
        SDL_BindGPUVertexStorageBuffers(pass, 0, bufs, 3);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Storage(this, in f, 0, bufs);
#endif
        Span<SDL_GPUTextureSamplerBinding> samp = stackalloc SDL_GPUTextureSamplerBinding[3];
        samp[0] = new SDL_GPUTextureSamplerBinding { texture = f.Pages.Texture, sampler = ForcePoint && !f.LinearFilter ? _samplerPoint : _samplerLinear }; // sharp-bilinear in the shader when scale >= 1
        samp[1] = new SDL_GPUTextureSamplerBinding { texture = _hueTex, sampler = _samplerHue };
        samp[2] = new SDL_GPUTextureSamplerBinding { texture = f.AnimPages?.Texture ?? _dummyAnimTex, sampler = _samplerHue }; // Load only
        SDL_BindGPUFragmentSamplers(pass, 0, samp, 3);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Samplers(this, in f, 0, samp);
#endif
        Span<IntPtr> fbufs = stackalloc IntPtr[1] { _paletteBuf };
        SDL_BindGPUFragmentStorageBuffers(pass, 0, fbufs, 1);
    }

    void BindLand(IntPtr pass, IntPtr pipeline, ref FrameInput f, int vx, int vy, int vw, int vh, bool sampleSurface = true)
    {
        SDL_BindGPUGraphicsPipeline(pass, pipeline);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Bound(this, pipeline, in f, sampleSurface);
#endif
        var vp = new SDL_GPUViewport { x = vx, y = vy, w = vw, h = vh, min_depth = 0, max_depth = 1 };
        SDL_SetGPUViewport(pass, in vp);
        var sc = new SDL_Rect { x = vx, y = vy, w = vw, h = vh };
        SDL_SetGPUScissor(pass, in sc);
        Span<IntPtr> bufs = stackalloc IntPtr[3] { InstanceBuffer, _frameTableBuf, _pageTableBuf };
        SDL_BindGPUVertexStorageBuffers(pass, 0, bufs, 3);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Storage(this, in f, 0, bufs);
#endif
        BindLandResources(ref f, pass, sampleSurface);
        Span<SDL_GPUTextureSamplerBinding> samp = stackalloc SDL_GPUTextureSamplerBinding[3];
        samp[0] = new SDL_GPUTextureSamplerBinding { texture = f.Pages.Texture, sampler = ForcePoint && !f.LinearFilter ? _samplerPoint : _samplerLinear }; // sharp-bilinear in the shader when scale >= 1
        samp[1] = new SDL_GPUTextureSamplerBinding { texture = _hueTex, sampler = _samplerHue };
        samp[2] = new SDL_GPUTextureSamplerBinding { texture = f.AnimPages?.Texture ?? _dummyAnimTex, sampler = _samplerHue }; // Load only
        SDL_BindGPUFragmentSamplers(pass, 0, samp, 3);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Samplers(this, in f, 0, samp);
#endif
        Span<IntPtr> fbufs = stackalloc IntPtr[1] { _paletteBuf };
        SDL_BindGPUFragmentStorageBuffers(pass, 0, fbufs, 1);
    }

    void BindLandResources(ref FrameInput f, IntPtr pass, bool sampleSurface)
    {
        Span<IntPtr> anchors = stackalloc IntPtr[1] { _landAnchorBuffer };
        SDL_BindGPUVertexStorageBuffers(pass, 3, anchors, 1);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Storage(this, in f, 3, anchors);
#endif
        PushLandUniforms(ref f, pass);
        if (sampleSurface)
        {
            Span<SDL_GPUTextureSamplerBinding> surface = stackalloc SDL_GPUTextureSamplerBinding[1]
            {
                new() { texture = _landSurface, sampler = _samplerPoint }
            };
            SDL_BindGPUFragmentSamplers(pass, 3, surface, 1);
#if MUOC_DEVTOOLS
            LandSubmissionCheck.Samplers(this, in f, 3, surface);
#endif
        }
    }

    void PushLandUniforms(ref FrameInput f, IntPtr pass)
    {
        var u = new LandUniforms { DynamicFirst = f.DynamicFirst, Pass = _landPass, CameraQ = f.Uniforms.CamPxY / 22f, DynamicCount = (uint)f.DynamicCount };
        SDL_PushGPUVertexUniformData(_landCommand, 1, (IntPtr)(&u), (uint)sizeof(LandUniforms));
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Uniforms(this, in f, u.DynamicFirst, u.Pass, u.CameraQ, u.DynamicCount);
#endif
    }

    void PrepareLandDraw(ref FrameInput f, uint w, uint h, SDL_GPUTextureFormat format)
    {
        LandSurfaceCameraQ = f.Uniforms.CamPxY / 22f;
        try { EnsureLandDrawResources(ref f, w, h, format); }
        catch (Exception ex) when (!DeviceIsLost)
        {
            _landFailure = "target format/allocation: " + ex.Message;
            LandClipInactiveReason = _landFailure;
            _landClipFrame = false;
            ReleaseLandImages();
            CacheLandInactive(in f, format);
        }
    }

    void EnsureLandDrawResources(ref FrameInput f, uint w, uint h, SDL_GPUTextureFormat format)
    {
        if (f.LandSurfaceTarget != IntPtr.Zero)
        {
            if (_landSurfaceOwned && _landSurface != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _landSurface);
            _landSurface = f.LandSurfaceTarget;
            _landSurfaceOwned = false;
            _landW = w; _landH = h;
        }
        else if (_landSurface == IntPtr.Zero || _landW != w || _landH != h)
        {
            var ci = new SDL_GPUTextureCreateInfo
            {
                type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R32_FLOAT,
                usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER,
                width = w, height = h, layer_count_or_depth = 1, num_levels = 1
            };
            var replacement = CreateNamedTexture(Device, ci, $"land q surface {w}x{h}", this);
            if (replacement == IntPtr.Zero) throw new InvalidOperationException("land q target: " + SDL_GetError());
            if (_landSurfaceOwned && _landSurface != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _landSurface);
            _landSurface = replacement; _landSurfaceOwned = true; _landW = w; _landH = h;
        }
        if (_landSurfacePipeline == IntPtr.Zero)
            _landSurfacePipeline = CreatePipeline(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R32_FLOAT, false, landClip: true, landPass: 2);
        if ((_landColorPipeline != IntPtr.Zero || _landTranslucentPipeline != IntPtr.Zero) && _landColorFormat != format)
        {
            if (_landColorPipeline != IntPtr.Zero) SDL_ReleaseGPUGraphicsPipeline(Device, _landColorPipeline);
            if (_landTranslucentPipeline != IntPtr.Zero) SDL_ReleaseGPUGraphicsPipeline(Device, _landTranslucentPipeline);
            _landColorPipeline = _landTranslucentPipeline = IntPtr.Zero;
        }
        _landColorFormat = format;
        if (_landColorPipeline == IntPtr.Zero)
        {
            var replacement = CreatePipeline(format, false, landClip: true, landPass: 1);
            if (_landColorPipeline != IntPtr.Zero) SDL_ReleaseGPUGraphicsPipeline(Device, _landColorPipeline);
            _landColorPipeline = replacement; _landColorFormat = format;
        }
        if (_landTranslucentPipeline == IntPtr.Zero)
            _landTranslucentPipeline = CreatePipeline(format, true, landClip: true, landPass: 1);
        LandPipelines(format);
        for (int i = 0; i < f.TransRunCount; i++)
            if (f.TransRuns[i].Blend != InstanceBlend.Normal) LandBlendPipeline(format, f.TransRuns[i].Blend);
    }

    void DrawLandPasses(IntPtr cmd, ref FrameInput f, ref FrameUniforms u, ref SDL_GPUColorTargetInfo color,
        ref SDL_GPUDepthStencilTargetInfo depth, int vx, int vy, int vw, int vh, uint w, uint h, SDL_GPUTextureFormat format)
    {
        _landCommand = cmd;
        // Reuse the ordinary depth attachment sequentially: surface, land color, then object-only depth.
        var surface = new SDL_GPUColorTargetInfo
        {
            texture = _landSurface, clear_color = new SDL_FColor { r = LandSurface.Empty },
            load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE
        };
        _landPass = 2;
        fixed (SDL_GPUDepthStencilTargetInfo* d = &depth)
        {
            var p = SDL_BeginGPURenderPass(cmd, &surface, 1, d);
            DrawLand(p, _landSurfacePipeline, cmd, ref f, ref u, vx, vy, vw, vh);
            SDL_EndGPURenderPass(p);
            depth.cycle = false; // Same attachment for the following clears, rather than fresh in-flight D32 images.
            _landPass = 1;
            fixed (SDL_GPUColorTargetInfo* c = &color)
                p = SDL_BeginGPURenderPass(cmd, c, 1, d);
            DrawLand(p, _landColorPipeline, cmd, ref f, ref u, vx, vy, vw, vh);
            int translucent = Math.Min(f.TranslucentCount, MaxTranslucent);
            if (translucent > 0)
            {
                BindLand(p, _landTranslucentPipeline, ref f, vx, vy, vw, vh, sampleSurface: false);
                u.Pass = 1;
                fixed (FrameUniforms* uniforms = &u)
                    SDL_PushGPUVertexUniformData(cmd, 0, (IntPtr)uniforms, (uint)sizeof(FrameUniforms));
                DrawFramePrimitives<LandSubmission>(p, in f, in u, 6, (uint)translucent, 0, 0);
                DrawCalls++;
            }
            SDL_EndGPURenderPass(p);
        }
        color.load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD;
        _landPass = 0;
    }

    void DrawLand(IntPtr pass, IntPtr pipe, IntPtr cmd, ref FrameInput f, ref FrameUniforms u, int vx, int vy, int vw, int vh)
    {
        if (f.ChunkCount == 0 || f.Instances == 0) return;
        BindLand(pass, pipe, ref f, vx, vy, vw, vh, sampleSurface: false);
        u.Pass = 0;
        fixed (FrameUniforms* uniforms = &u)
            SDL_PushGPUVertexUniformData(cmd, 0, (IntPtr)uniforms, (uint)sizeof(FrameUniforms));
        DrawFramePrimitives<LandSubmission>(pass, in f, in u, 6, (uint)f.Instances, 0, 0);
        DrawCalls++;
    }

    void ReleaseLandImages()
    {
        if (_landSurfaceOwned && _landSurface != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _landSurface);
        if (_landAnchorBuffer != IntPtr.Zero) SDL_ReleaseGPUBuffer(Device, _landAnchorBuffer);
        if (_landAnchorTransfer != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(Device, _landAnchorTransfer);
        _landSurface = _landAnchorBuffer = _landAnchorTransfer = IntPtr.Zero;
        _landSurfaceOwned = false;
        _landW = _landH = _landAnchorCapacity = 0;
    }

    void DisposeLandClip()
    {
        ReleaseLandImages();
        if (_landPipelines != null)
            foreach (var p in _landPipelines)
            {
                SDL_ReleaseGPUGraphicsPipeline(Device, p.Opaque);
                SDL_ReleaseGPUGraphicsPipeline(Device, p.Translucent);
            }
        foreach (var p in _landBlendPipelines)
            SDL_ReleaseGPUGraphicsPipeline(Device, p.Pipeline);
        foreach (var p in new[] { _landColorPipeline, _landTranslucentPipeline, _landSurfacePipeline })
            if (p != IntPtr.Zero) SDL_ReleaseGPUGraphicsPipeline(Device, p);
        foreach (var s in new[] { _vsLandClip, _psLandClip, _vsLandSurface, _psLandSurface })
            if (s != IntPtr.Zero) SDL_ReleaseGPUShader(Device, s);
    }
}
