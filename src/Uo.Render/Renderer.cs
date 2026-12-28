using System.Runtime.InteropServices;
using static SDL3.SDL;
using static SDL3.SdlNative;

namespace Uo.Render;

/// <summary>How the renderer gets its device and colour target.</summary>
public enum RendererMode
{
    /// <summary>Own device; claims the window and draws into the swapchain.</summary>
    Window,
    /// <summary>Own device; draws into its own offscreen texture (screenshots, benches).</summary>
    Offscreen,
    /// <summary>A device owned by someone else (FNA3D); draws into the texture passed with each frame. Never touches the
    /// window or swapchain.</summary>
    External,
}

/// <summary>A wait on a GPU fence failed (e.g. the device was lost). Thrown before any memory the fenced work uses is
/// reused or read, so a failure surfaces as this error and never as a partially written buffer.</summary>
public sealed class GpuFenceException(string message) : Exception(message);

/// <summary>SDL_GPU device, pipelines and persistent buffers. The world pass is one draw call for opaque sprites plus
/// one for the (usually few) translucent ones.</summary>
public sealed unsafe partial class Renderer : IDisposable
{
    public readonly IntPtr Device, Window;
    /// <summary>When the page staging copies of each frame command buffer have finished (memory round 3): the page
    /// residencies reuse a staging slot only after its last copy retired, so they never cycle it.</summary>
    readonly CopyRetirement _copies;
    public CopyRetirement Copies => _copies;
    public readonly RendererMode Mode;
    public readonly bool OwnsDevice;
    public bool Offscreen => Mode == RendererMode.Offscreen;
    /// <summary>Swapchain / offscreen format, or the external target's format at creation (pipelines for other target
    /// formats are built on first use).</summary>
    public readonly SDL_GPUTextureFormat ColorFormat;
    IntPtr _vs, _ps, _vsGeo, _psGeo;
    readonly List<(SDL_GPUTextureFormat Format, bool Geo, IntPtr Opaque, IntPtr Translucent)> _pipelines = new(2);
    // Translucent effect pipelines accept world-depth ties; ordinary alpha stays on the strict pipeline.
    readonly List<(SDL_GPUTextureFormat Format, bool Geo, InstanceBlend Blend, IntPtr Pipeline)> _blendPipelines = new();
    IntPtr _depth;
    uint _depthW, _depthH;
    readonly IntPtr _samplerPoint, _samplerLinear, _samplerHue;
    readonly IntPtr _hueTex;
    readonly IntPtr _paletteBuf, _dummyAnimTex;
    /// <summary>The instance buffer; replaced by <see cref="GrowInstances"/>.</summary>
    public IntPtr InstanceBuffer { get; private set; }
    /// <summary>Instances the buffer holds now.</summary>
    public int InstanceCapacity { get; private set; }
    // set by GrowInstances: the old buffer, copied into the new one at the start of the next frame's copy pass
    IntPtr _growFrom;
    uint _growBytes;
    /// <summary>Instance buffer growth steps (main-thread time to create the buffer; the GPU copy runs in the next frame).</summary>
    public GrowthStats InstanceGrowth;
    IntPtr _frameTableBuf;
    readonly IntPtr _pageTableBuf;
    readonly IntPtr _frameTransfer, _pageTableTransfer;
    public readonly uint FrameTransferSize;
    /// <summary>Frame table layout (8-byte entries): visible chunks [0, ChunkTableCapacity), translucent list
    /// [TransBase, + MaxTranslucent), override hash [OverrideBase, + OverrideSlots).</summary>
    public readonly int ChunkTableCapacity, OverrideSlots;
    /// <summary>Translucent list entries the frame table holds; grows (<see cref="EnsureTranslucentCapacity"/>).</summary>
    public int MaxTranslucent { get; private set; }
    /// <summary>The most translucent entries <see cref="EnsureTranslucentCapacity"/> grows to (2 MB of frame table; the
    /// 8 MB frame transfer buffer keeps room for chunk uploads).</summary>
    public const int TranslucentLimit = 1 << 18;
    /// <summary>Times the frame table was regrown for more translucent entries.</summary>
    public int TranslucentGrowths;
    public uint TransBase => (uint)ChunkTableCapacity;
    public uint OverrideBase => (uint)(ChunkTableCapacity + MaxTranslucent);
    readonly int _pageTableBytes;
    public bool VSync = true;
    public readonly bool ImmediateSupported, MailboxSupported;
    public readonly SDL_GPUShaderFormat ShaderFormat;

    // offscreen target (screenshot mode)
    IntPtr _offscreen;
    uint _offW, _offH;

    // Key step = 2^-23 in NDC z: two float ULPs above 0.5; every rank step remains representable across the window.
    // Range: |key - camKey| < 2^22 (about +/-327 diagonals * 100 * 128), avoiding the former front/back clamp ties.
    public const float DepthScale = 1f / (1 << 23);

    static SDL_GPUShaderFormat EmbeddedFormats()
    {
        SDL_GPUShaderFormat formats = 0;
        if (typeof(Renderer).Assembly.GetManifestResourceInfo("sprite_vs.dxil") != null) formats |= SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL;
        if (SpirvShadersEmbedded) formats |= SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV;
        if (typeof(Renderer).Assembly.GetManifestResourceInfo("sprite_vs.msl") != null) formats |= SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL;
        return formats;
    }

    /// <summary>The build embeds the SPIR-V shaders (Shaders\compiled\*.spv), which a Vulkan device needs.</summary>
    public static bool SpirvShadersEmbedded => typeof(Renderer).Assembly.GetManifestResourceInfo("sprite_vs.spv") != null;

    static IntPtr CreateDevice(string driver)
    {
        var d = SDL_CreateGPUDevice(EmbeddedFormats(), false, driver);
        if (d == IntPtr.Zero) throw new Exception($"SDL_CreateGPUDevice({driver ?? "default"}): " + SDL_GetError());
        return d;
    }

    /// <summary>Own device. <paramref name="driver"/>: "direct3d12", "vulkan", "metal", or null for SDL's choice among drivers we
    /// have shaders for.</summary>
    public Renderer(IntPtr window, bool offscreen, PackSet pack, int instanceCapacity, int maxVisibleChunks, string driver = "direct3d12",
        int maxTranslucent = 0, int overrideSlots = 0)
        : this(CreateDevice(driver), true, window, offscreen ? RendererMode.Offscreen : RendererMode.Window, pack, instanceCapacity, maxVisibleChunks, maxTranslucent, overrideSlots)
    {
        if (!offscreen)
        {
            if (!SDL_ClaimWindowForGPUDevice(Device, window))
            {
                var e = new Exception("claim window: " + SDL_GetError());
                Dispose(); // the caller never gets this renderer: release what the base constructor created, and the device
                throw e;
            }
            _windowClaimed = true;
            ImmediateSupported = SDL_WindowSupportsGPUPresentMode(Device, window, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE);
            MailboxSupported = SDL_WindowSupportsGPUPresentMode(Device, window, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX);
            ColorFormat = SDL_GetGPUSwapchainTextureFormat(Device, window);
        }
        else
        {
            ColorFormat = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM;
        }
    }

    /// <summary>Renders with a device owned by the host (FNA3D's SDL_GPUDevice*). The host keeps the window and
    /// swapchain; each frame passes its colour target in <see cref="FrameInput"/>. Shaders are picked from the formats
    /// the device accepts (DXIL on D3D12, SPIR-V on Vulkan, MSL on Metal).</summary>
    /// <param name="losesDevice">See <see cref="Refused"/>; null for a host that does not want to know.</param>
    /// <param name="lostByFailure">Goes with it. See <see cref="NotMade"/>.</param>
    public static Renderer CreateExternal(IntPtr device, SDL_GPUTextureFormat colorFormat, PackSet pack, int instanceCapacity, int maxVisibleChunks,
        int maxTranslucent = 4096, int overrideSlots = 8192, Action<string> losesDevice = null, Func<bool> lostByFailure = null)
    {
        if (device == IntPtr.Zero) throw new ArgumentException("no SDL_GPUDevice", nameof(device));
        var r = new Renderer(device, false, IntPtr.Zero, RendererMode.External, pack, instanceCapacity, maxVisibleChunks, maxTranslucent, overrideSlots, colorFormat, losesDevice, lostByFailure);
        try
        {
            r.Pipelines(colorFormat);
            // the effect-blend pipelines too, so the first such effect doesn't build one mid-frame
            foreach (var b in new[] { InstanceBlend.NormalOrdered, InstanceBlend.Multiply, InstanceBlend.ScreenLess, InstanceBlend.NormalHalf, InstanceBlend.ShadowBlue })
                r.BlendPipeline(colorFormat, b);
        }
        catch
        {
            // the caller never gets r: release its buffers, textures and the pipelines built so far
            r.Dispose();
            throw;
        }
        return r;
    }

    Renderer(IntPtr device, bool ownsDevice, IntPtr window, RendererMode mode, PackSet pack, int instanceCapacity, int maxVisibleChunks,
        int maxTranslucent, int overrideSlots, SDL_GPUTextureFormat colorFormat = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_INVALID,
        Action<string> losesDevice = null, Func<bool> lostByFailure = null)
    {
        _losesDevice = losesDevice;
        _lostByFailure = lostByFailure;
        Device = device;
        OwnsDevice = ownsDevice;
        _copies = new CopyRetirement(CopyFinished, f => SDL_ReleaseGPUFence(Device, f));
        Window = window;
        Mode = mode;
        ColorFormat = colorFormat;
        try
        {
            if (overrideSlots != 0 && (overrideSlots & (overrideSlots - 1)) != 0) throw new ArgumentException("override slots must be a power of two");
            var have = SDL_GetGPUShaderFormats(Device) & EmbeddedFormats();
            if ((have & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL) != 0) ShaderFormat = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL;
            else if ((have & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV) != 0) ShaderFormat = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV;
            else if ((have & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL) != 0) ShaderFormat = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL;
            else throw new NotSupportedException($"device {SDL_GetGPUDeviceDriver(Device)} accepts shader formats {SDL_GetGPUShaderFormats(Device)}; embedded: {EmbeddedFormats()}");

            _vs = CreateShader("sprite_vs", "VSMain", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, 0, 3, 1);
            _ps = CreateShader("sprite_ps", "PSMain", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 3, 1, 0);

            _samplerPoint = CreateSampler(SDL_GPUFilter.SDL_GPU_FILTER_NEAREST, SDL_GPUSamplerMipmapMode.SDL_GPU_SAMPLERMIPMAPMODE_NEAREST, 0);
            // zoomed out: trilinear, limited to mips the 2-px gutter still protects (sprite.hlsl LINEAR_MAX_LOD must match)
            _samplerLinear = CreateSampler(SDL_GPUFilter.SDL_GPU_FILTER_LINEAR, SDL_GPUSamplerMipmapMode.SDL_GPU_SAMPLERMIPMAPMODE_LINEAR, 1.5f);
            _samplerHue = CreateSampler(SDL_GPUFilter.SDL_GPU_FILTER_NEAREST, SDL_GPUSamplerMipmapMode.SDL_GPU_SAMPLERMIPMAPMODE_NEAREST, 0);

            InstanceBuffer = CreateBuffer((uint)(instanceCapacity * sizeof(SpriteInstance)), "instances");
            InstanceCapacity = instanceCapacity;
            ChunkTableCapacity = maxVisibleChunks;
            MaxTranslucent = maxTranslucent;
            OverrideSlots = overrideSlots;
            _frameTableBuf = CreateBuffer((uint)((maxVisibleChunks + maxTranslucent + overrideSlots) * sizeof(ChunkDraw)), "frame table");
            _pageTableBytes = Math.Max(1, pack.TablePageCount) * 4;
            _pageTableBuf = CreateBuffer((uint)_pageTableBytes, "page table");

            FrameTransferSize = 8u << 20;
            _frameTransfer = CreateTransfer(FrameTransferSize, true);
            _pageTableTransfer = CreateTransfer((uint)_pageTableBytes, true);

            _hueTex = CreateHueTexture(pack);
            _paletteBuf = CreatePaletteBuffer(pack);
            _dummyAnimTex = CreateNamedTexture(Device, new SDL_GPUTextureCreateInfo
            {
                type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D_ARRAY, format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8_UINT,
                usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER, width = 1, height = 1, layer_count_or_depth = 1, num_levels = 1,
            }, "Uo.Render dummy anim pages", this);
        }
        catch
        {
            // a constructor that throws hands nothing back: release what was created so far (and an owned device)
            Dispose();
            throw;
        }
    }

    /// <summary>The palette upload's staging size. The payload (18.5 MiB) goes up in chunks of this size through one
    /// transfer buffer, waiting for each chunk's copy, instead of through one transfer buffer of the payload's size:
    /// SDL_GPU's Vulkan backend gives every transfer buffer a dedicated host-cached allocation (private read-write memory
    /// in this process), so the one-shot buffer was an 18.5 MiB native allocation per renderer.</summary>
    public const uint PaletteChunkBytes = 4u << 20;

    /// <summary>The chunks of a palette upload of <paramref name="bytes"/>: (offset, size) pairs through a staging buffer of
    /// <see cref="PaletteChunkBytes"/> (or less, for a smaller payload), covering every byte once and in order.</summary>
    public static IEnumerable<(uint Offset, uint Size)> PaletteChunks(uint bytes)
    {
        uint chunk = Math.Min(bytes, PaletteChunkBytes);
        for (uint off = 0; off < bytes; off += chunk) yield return (off, Math.Min(chunk, bytes - off));
    }

    /// <summary>palettes.bin's u16 table as one storage buffer (18.5 MiB for all 37.9k palettes), uploaded once. The file is
    /// read straight into the mapped transfer buffer: no CPU copy of the palettes is allocated or kept (the GPU buffer is
    /// their only reader; a new renderer reads the file again). The upload is chunked (<see cref="PaletteChunks"/>, one
    /// fence wait per chunk, five chunks at startup), so its staging memory is 4 MiB instead of the payload's size. The
    /// sizes are validated against the file (<see cref="PaletteUploadSize"/>) before anything is allocated, and every
    /// failure releases what it created.</summary>
    IntPtr CreatePaletteBuffer(PackSet pack)
    {
        FileStream fs = null;
        IntPtr buf = IntPtr.Zero, tb = IntPtr.Zero;
        bool mapped = false;
        try
        {
            long dataBytes = 0;
            uint bytes = 4;
            if (pack.PalettePath != null)
            {
                fs = new FileStream(pack.PalettePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
                (dataBytes, bytes) = PaletteUploadSize(pack.PaletteCount, pack.PaletteOffset, fs.Length);
                fs.Position = pack.PaletteOffset;
            }
            buf = CreateBuffer(bytes, "palettes");
            tb = CreateTransfer(Math.Min(bytes, PaletteChunkBytes), true);
            UploadChunked(bytes, "palette upload",
                stage: (off, n) =>
                {
                    // cycle false: the previous chunk's copy has finished (UploadChunked waited on its fence, or threw
                    // before staging again), so the buffer is free to rewrite
                    var ptr = SDL_MapGPUTransferBuffer(Device, tb, false);
                    if (ptr == IntPtr.Zero) Refused("palette map");
                    if (ptr == IntPtr.Zero) throw new Exception("palette transfer buffer map: " + SDL_GetError());
                    mapped = true;
                    var dst = new Span<byte>((void*)ptr, (int)n);
                    int fromFile = (int)Math.Clamp(dataBytes - off, 0, n);
                    if (fromFile > 0) fs.ReadExactly(dst.Slice(0, fromFile));
                    dst.Slice(fromFile).Clear(); // the rounding to 4 bytes (and an empty pack's 4 bytes)
                    SDL_UnmapGPUTransferBuffer(Device, tb);
                    mapped = false;
                },
                submit: (off, n) =>
                {
                    var cmd = SDL_AcquireGPUCommandBuffer(Device);
                    if (cmd == IntPtr.Zero) Refused("palette command buffer");
                    if (cmd == IntPtr.Zero) throw new Exception("palette upload command buffer: " + SDL_GetError());
                    var copy = SDL_BeginGPUCopyPass(cmd);
                    var src2 = new SDL_GPUTransferBufferLocation { transfer_buffer = tb };
                    var region = new SDL_GPUBufferRegion { buffer = buf, offset = off, size = n };
                    SDL_UploadToGPUBuffer(copy, in src2, in region, false);
                    RenderDiagnostics.Add(DiagMetric.BufferUploadBytes, region.size);
                    RenderDiagnostics.Add(DiagMetric.BufferUploadCalls, 1);
                    SDL_EndGPUCopyPass(copy);
                    var fence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
                    if (fence == IntPtr.Zero) Refused("palette submit");
                    if (fence == IntPtr.Zero) throw new Exception("palette upload submit: " + SDL_GetError());
                    return fence;
                },
                wait: fence =>
                {
                    if (TryWaitFence(fence)) return true;
                    Refused("palette wait");
                    return false;
                },
                release: f => { if (!DeviceIsLost) SDL_ReleaseGPUFence(Device, f); },
                lastError: SDL_GetError);
            var done = buf;
            buf = IntPtr.Zero; // handed to the caller
            return done;
        }
        finally
        {
            // No fence is outstanding here: UploadChunked releases each one, also after a failed wait. Releasing the
            // transfer and palette buffers is safe even if a copy might still be running, because SDL_GPU defers their
            // destruction until the command buffers using them complete. None of these calls throws.
            if (!DeviceIsLost)
            {
                if (mapped) SDL_UnmapGPUTransferBuffer(Device, tb);
                if (tb != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(Device, tb);
                if (buf != IntPtr.Zero) SDL_ReleaseGPUBuffer(Device, buf);
            }
            fs?.Dispose();
        }
    }

    /// <summary>The chunk loop of an upload through one reused transfer buffer (a seam, tested without a GPU): for each
    /// <see cref="PaletteChunks"/> chunk, <paramref name="stage"/> fills the transfer buffer, <paramref name="submit"/>
    /// records the copy and returns its fence, and the fence is waited on and released before the next chunk is staged.
    /// A failed wait releases the fence and throws <see cref="GpuFenceException"/> before anything is staged again, so
    /// the transfer buffer is never rewritten while a copy might still read it, and the caller never gets a partially
    /// uploaded buffer.</summary>
    public static void UploadChunked(uint bytes, string what, Action<uint, uint> stage, Func<uint, uint, IntPtr> submit,
        Func<IntPtr, bool> wait, Action<IntPtr> release, Func<string> lastError)
    {
        foreach (var (off, n) in PaletteChunks(bytes))
        {
            stage(off, n);
            var fence = submit(off, n);
            bool ok;
            try { ok = wait(fence); }
            finally { release(fence); }
            if (!ok) throw new GpuFenceException($"{what}: fence wait failed for the chunk at {off} ({n} of {bytes} bytes): {lastError()}");
        }
    }

    /// <summary>The palette upload's sizes, validated before any GPU allocation (packs are untrusted): the count within
    /// <see cref="Uo.Pack.AnimPaletteFile.MaxPalettes"/>, the payload (checked arithmetic) within
    /// <see cref="Uo.Pack.AnimPaletteFile.MaxPaletteBytes"/> and inside the file. Returns the payload bytes and the
    /// buffer bytes (rounded up to 4, at least 4).</summary>
    public static (long DataBytes, uint BufferBytes) PaletteUploadSize(int paletteCount, long paletteOffset, long fileLength)
    {
        if (paletteCount < 0 || paletteCount > Uo.Pack.AnimPaletteFile.MaxPalettes)
            throw new InvalidDataException($"palette count {paletteCount} outside 0..{Uo.Pack.AnimPaletteFile.MaxPalettes}");
        long dataBytes = checked((long)paletteCount * Uo.Pack.AnimPaletteFile.Entries * sizeof(ushort));
        if (dataBytes > Uo.Pack.AnimPaletteFile.MaxPaletteBytes)
            throw new InvalidDataException($"palette data {dataBytes} bytes over the {Uo.Pack.AnimPaletteFile.MaxPaletteBytes} limit");
        if (paletteOffset < 0 || checked(paletteOffset + dataBytes) > fileLength)
            throw new InvalidDataException($"palette data at {paletteOffset} + {dataBytes} bytes runs past the file ({fileLength} bytes)");
        uint bufferBytes = checked((uint)Math.Max(4L, (dataBytes + 3) & ~3L));
        return (dataBytes, bufferBytes);
    }

    /// <summary>Makes room for <paramref name="count"/> translucent entries (at most <see cref="TranslucentLimit"/>) by
    /// recreating the frame table at the next power of two; call between frames. The old buffer is released (SDL_GPU
    /// destroys it after the command buffers using it finish); every live section is uploaded again after replacement. Returns
    /// false when <paramref name="count"/> exceeds the limit (the capacity is then the limit).</summary>
    public bool EnsureTranslucentCapacity(int count)
    {
        if (count <= MaxTranslucent) return true;
        int cap = (int)Math.Min(TranslucentLimit, System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(count, 1024)));
        if (cap <= MaxTranslucent) return false;
        var buf = CreateBuffer((uint)((ChunkTableCapacity + cap + OverrideSlots) * sizeof(ChunkDraw)), "frame table");
        SDL_ReleaseGPUBuffer(Device, _frameTableBuf);
        _frameTableBuf = buf;
        _tableContent.Invalidate(); _transContent.Invalidate(); _overrideContent.Invalidate();
        MaxTranslucent = cap;
        TranslucentGrowths++;
        return count <= cap;
    }

    /// <summary>Replaces the instance buffer with one of <paramref name="capacity"/> instances; call between frames. The
    /// old contents are copied GPU-side at the start of the next <see cref="RenderFrame"/>'s copy pass, before that
    /// frame's uploads, so every baked instance keeps its offset. False (nothing changed) if the buffer can't be created.</summary>
    public bool GrowInstances(int capacity)
    {
        if (capacity <= InstanceCapacity) return true;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var ci = new SDL_GPUBufferCreateInfo { usage = SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_GRAPHICS_STORAGE_READ, size = (uint)((long)capacity * sizeof(SpriteInstance)) };
        var b = SDL_CreateGPUBuffer(Device, in ci);
        if (b == IntPtr.Zero)
        {
            NotMade("instance buffer");
            Console.Error.WriteLine($"instance buffer growth to {capacity} failed: {SDL_GetError()}");
            return false;
        }
        SDL_SetGPUBufferName(Device, b, "instances");
        if (_growFrom != IntPtr.Zero)
        {
            // grown twice before a frame: the oldest contents are still pending; copy them, then drop the middle buffer
            SDL_ReleaseGPUBuffer(Device, InstanceBuffer);
        }
        else
        {
            _growFrom = InstanceBuffer;
            _growBytes = (uint)(InstanceCapacity * sizeof(SpriteInstance));
        }
        int from = InstanceCapacity;
        InstanceBuffer = b;
        _dynamicContent.Invalidate();
        InstanceCapacity = capacity;
        InstanceGrowth.Add((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency, from, capacity);
        return true;
    }

    void CopyGrownInstances(IntPtr copy)
    {
        if (_growFrom == IntPtr.Zero) return;
        var src = new SDL_GPUBufferLocation { buffer = _growFrom };
        var dst = new SDL_GPUBufferLocation { buffer = InstanceBuffer };
        SDL_CopyGPUBufferToBuffer(copy, in src, in dst, _growBytes, false);
        SDL_ReleaseGPUBuffer(Device, _growFrom);
        _growFrom = IntPtr.Zero;
    }

    IntPtr CreateBuffer(uint size, string name)
    {
        var b = TryCreateBuffer(size, name);
        if (b == IntPtr.Zero) throw new Exception($"buffer {name}: " + SDL_GetError());
        return b;
    }

    IntPtr TryCreateBuffer(uint size, string name)
    {
        var ci = new SDL_GPUBufferCreateInfo { usage = SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_GRAPHICS_STORAGE_READ, size = size };
        var b = SDL_CreateGPUBuffer(Device, in ci);
        if (b != IntPtr.Zero) SDL_SetGPUBufferName(Device, b, name);
        else NotMade(name);
        return b;
    }

    IntPtr CreateTransfer(uint size, bool upload)
    {
        var t = TryCreateTransfer(size, upload);
        if (t == IntPtr.Zero) throw new Exception("transfer buffer: " + SDL_GetError());
        return t;
    }

    IntPtr TryCreateTransfer(uint size, bool upload)
    {
        var ci = new SDL_GPUTransferBufferCreateInfo
        {
            usage = upload ? SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD : SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD,
            size = size,
        };
        var t = SDL_CreateGPUTransferBuffer(Device, in ci);
        if (t == IntPtr.Zero) NotMade("transfer buffer");
        return t;
    }

    IntPtr CreateSampler(SDL_GPUFilter filter, SDL_GPUSamplerMipmapMode mip, float maxLod)
    {
        var ci = new SDL_GPUSamplerCreateInfo
        {
            min_filter = filter, mag_filter = filter, mipmap_mode = mip,
            address_mode_u = SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE,
            address_mode_v = SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE,
            address_mode_w = SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE,
            min_lod = 0, max_lod = maxLod,
        };
        var s = SDL_CreateGPUSampler(Device, in ci);
        if (s == IntPtr.Zero) NotMade("sampler");
        if (s == IntPtr.Zero) throw new Exception("sampler: " + SDL_GetError()); // a draw would read it
        return s;
    }

    static byte[] LoadResource(string name)
    {
        using var s = typeof(Renderer).Assembly.GetManifestResourceStream(name) ?? throw new Exception("missing shader resource " + name);
        var b = new byte[s.Length];
        s.ReadExactly(b);
        return b;
    }

    IntPtr CreateShader(string name, string entry, SDL_GPUShaderStage stage, uint samplers, uint storageBuffers, uint uniforms)
    {
        string resource = name + ShaderFormat switch
        {
            SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL => ".dxil",
            SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL => ".msl",
            _ => ".spv",
        };
        var code = LoadResource(resource);
        var ep = System.Text.Encoding.UTF8.GetBytes(entry + "\0");
        fixed (byte* c = code)
        fixed (byte* e = ep)
        {
            var ci = new SDL_GPUShaderCreateInfo
            {
                code_size = (UIntPtr)code.Length, code = c, entrypoint = e,
                format = ShaderFormat, stage = stage,
                num_samplers = samplers, num_storage_buffers = storageBuffers, num_uniform_buffers = uniforms,
            };
            var sh = SDL_CreateGPUShader(Device, in ci);
            if (sh == IntPtr.Zero) NotMade("shader");
            if (sh == IntPtr.Zero) throw new Exception($"shader {resource}: " + SDL_GetError());
            return sh;
        }
    }

    /// <summary>Opaque and translucent pipelines for a colour target format, built on first use.</summary>
    (IntPtr Opaque, IntPtr Translucent) Pipelines(SDL_GPUTextureFormat format, bool geo = false)
    {
        foreach (var p in _pipelines)
            if (p.Format == format && p.Geo == geo) return (p.Opaque, p.Translucent);
        var opaque = CreatePipeline(format, false, null, geo);
        IntPtr translucent;
        try { translucent = CreatePipeline(format, true, null, geo); }
        catch { if (!DeviceIsLost) SDL_ReleaseGPUGraphicsPipeline(Device, opaque); throw; }
        _pipelines.Add((format, geo, opaque, translucent));
        return (opaque, translucent);
    }

    /// <summary>The translucent pipeline for an effect blend (ClassicUO GameEffect's FNA BlendState: the colour factors as
    /// there, alpha One/Zero as FNA's defaults). NormalOrdered and Screen share an inclusive premultiplied pipeline.</summary>
    IntPtr BlendPipeline(SDL_GPUTextureFormat format, InstanceBlend blend, bool geo = false)
    {
        foreach (var p in _blendPipelines)
            if (p.Format == format && p.Geo == geo && p.Blend == blend) return p.Pipeline;
        if (blend is InstanceBlend.NormalOrdered or InstanceBlend.Screen)
        {
            var ordered = CreatePipeline(format, true, null, geo, effect: true);
            _blendPipelines.Add((format, geo, blend, ordered));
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
        var pipeline = CreatePipeline(format, true, state, geo, effect: true);
        _blendPipelines.Add((format, geo, blend, pipeline));
        return pipeline;
    }

    /// <summary>clip-2 depth model (FrameUniforms.DepthModel): sprite.hlsl compiled with GEO, the fragment writing the geometric
    /// depth. Created with the first GEO pipeline, so a renderer that never turns depth_model on loads only the default pair.</summary>
    void EnsureGeoShaders()
    {
        if (_vsGeo == IntPtr.Zero) _vsGeo = CreateShader("sprite_vsgeo", "VSMain", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, 0, 3, 1);
        if (_psGeo == IntPtr.Zero) _psGeo = CreateShader("sprite_psgeo", "PSMainGeo", SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, 3, 1, 0);
    }

    /// <summary>The GEO shaders exist (<see cref="EnsureGeoShaders"/>).</summary>
    public bool GeoShadersLoaded => _vsGeo != IntPtr.Zero && _psGeo != IntPtr.Zero;

    static bool UsesInclusiveDepth(bool translucent, bool effect) => translucent && effect;

    static SDL_GPUCompareOp DepthComparison(bool translucent, bool effect, bool explicitOrder)
        => explicitOrder || UsesInclusiveDepth(translucent, effect)
            ? SDL_GPUCompareOp.SDL_GPU_COMPAREOP_LESS_OR_EQUAL : SDL_GPUCompareOp.SDL_GPU_COMPAREOP_LESS;

    IntPtr CreatePipeline(SDL_GPUTextureFormat format, bool translucent, SDL_GPUColorTargetBlendState? blend = null, bool geo = false, bool effect = false, bool landClip = false, int landPass = 0, bool tie = false)
    {
        var color = new SDL_GPUColorTargetDescription { format = format };
        if (blend.HasValue)
        {
            color.blend_state = blend.Value;
        }
        else if (translucent)
        {
            // premultiplied output (ClassicUO's AlphaBlend)
            color.blend_state = new SDL_GPUColorTargetBlendState
            {
                enable_blend = true,
                src_color_blendfactor = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE,
                dst_color_blendfactor = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA,
                color_blend_op = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD,
                src_alpha_blendfactor = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE,
                dst_alpha_blendfactor = SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA,
                alpha_blend_op = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD,
            };
        }
        if (tie) EnsureTieShaders();
        if (geo) EnsureGeoShaders();
        if (landClip) EnsureLandShaders();
        SDL_GPUColorTargetDescription* tieTargets = stackalloc SDL_GPUColorTargetDescription[2];
        tieTargets[0] = color;
        tieTargets[1] = new SDL_GPUColorTargetDescription { format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R32_UINT };
        var ci = new SDL_GPUGraphicsPipelineCreateInfo
        {
            vertex_shader = tie ? _vsTie : landClip ? (landPass == 2 ? _vsLandSurface : _vsLandClip) : geo ? _vsGeo : _vs,
            fragment_shader = tie ? (translucent ? _psTieAlpha : _psTieOpaque) : landClip ? (landPass == 2 ? _psLandSurface : landPass == 1 ? _ps : _psLandClip) : geo ? _psGeo : _ps,
            primitive_type = SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLELIST,
            // Depth clip, not clamp: SDL maps enable_depth_clip=false to Vulkan depthClampEnable, which needs the depthClamp
            // feature, and FNA3D creates its device without it (VUID-VkPipelineRasterizationStateCreateInfo-depthClampEnable-00782).
            // The vertex shader saturates depth, so clip and clamp draw the same.
            rasterizer_state = new SDL_GPURasterizerState
            {
                fill_mode = SDL_GPUFillMode.SDL_GPU_FILLMODE_FILL, cull_mode = SDL_GPUCullMode.SDL_GPU_CULLMODE_NONE, enable_depth_clip = true,
            },
            depth_stencil_state = new SDL_GPUDepthStencilState
            {
                // Effects follow the world and accept its ties; ordinary alpha must not blend earlier baked ranks over later opaque ranks.
                compare_op = DepthComparison(translucent, effect, tie),
                enable_depth_test = true,
                enable_depth_write = !translucent,
            },
            target_info = new SDL_GPUGraphicsPipelineTargetInfo
            {
                color_target_descriptions = tie && !translucent ? tieTargets : &color,
                num_color_targets = tie && !translucent ? 2u : 1u,
                depth_stencil_format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D32_FLOAT,
                has_depth_stencil_target = true,
            },
        };
        var p = SDL_CreateGPUGraphicsPipeline(Device, in ci);
#if MUOC_DEVTOOLS
        LandSubmissionCheck.Pipeline(p, in ci, in color, translucent, effect, landPass);
#endif
        if (p == IntPtr.Zero) NotMade("pipeline");
        if (p == IntPtr.Zero) throw new Exception($"pipeline ({format}): " + SDL_GetError());
        return p;
    }

    IntPtr CreateHueTexture(PackSet pack)
    {
        int rows = Math.Max(1, pack.HueCount);
        var ci = new SDL_GPUTextureCreateInfo
        {
            type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D,
            format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM,
            usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER,
            width = 32, height = (uint)rows, layer_count_or_depth = 1, num_levels = 1,
        };
        var tex = CreateNamedTexture(Device, ci, "Uo.Render hues", this);
        if (tex == IntPtr.Zero) throw new Exception("hue texture: " + SDL_GetError());
        uint bytes = (uint)(rows * 32 * 4);
        IntPtr tb = IntPtr.Zero;
        try
        {
            tb = CreateTransfer(bytes, true);
            UploadHues(pack, tex, tb, rows, bytes);
        }
        catch when (!DeviceIsLost)
        {
            if (tb != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(Device, tb);
            SDL_ReleaseGPUTexture(Device, tex);
            throw;
        }
        SDL_ReleaseGPUTransferBuffer(Device, tb);
        return tex;
    }

    void UploadHues(PackSet pack, IntPtr tex, IntPtr tb, int rows, uint bytes)
    {
        var ptr = SDL_MapGPUTransferBuffer(Device, tb, false);
        if (ptr == IntPtr.Zero) Refused("hue map");
        if (pack.HueCount > 0)
            fixed (uint* src = pack.Hues) Buffer.MemoryCopy(src, (void*)ptr, bytes, bytes);
        SDL_UnmapGPUTransferBuffer(Device, tb);
        var cmd = SDL_AcquireGPUCommandBuffer(Device);
        if (cmd == IntPtr.Zero) Refused("hue command buffer");
        var copy = SDL_BeginGPUCopyPass(cmd);
        var src2 = new SDL_GPUTextureTransferInfo { transfer_buffer = tb, pixels_per_row = 32, rows_per_layer = (uint)rows };
        var dst = new SDL_GPUTextureRegion { texture = tex, w = 32, h = (uint)rows, d = 1 };
        SDL_UploadToGPUTexture(copy, in src2, in dst, false);
        RenderDiagnostics.Add(DiagMetric.TextureUploadBytes, bytes);
        RenderDiagnostics.Add(DiagMetric.TextureUploadCalls, 1);
        SDL_EndGPUCopyPass(copy);
        if (!SDL_SubmitGPUCommandBuffer(cmd)) Refused("hue submit");
    }

    public void ApplyPresentMode()
    {
        if (Mode != RendererMode.Window) return;
        var mode = VSync ? SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_VSYNC
            : ImmediateSupported ? SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE
            : MailboxSupported ? SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX
            : SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_VSYNC;
        SDL_SetGPUSwapchainParameters(Device, Window, SDL_GPUSwapchainComposition.SDL_GPU_SWAPCHAINCOMPOSITION_SDR, mode);
    }

    /// <summary>Our depth texture follows the colour target's size (recreated when the host recreates its target).</summary>
    void EnsureDepth(uint w, uint h)
    {
        if (_depth != IntPtr.Zero && _depthW == w && _depthH == h) return;
        if (_depth != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _depth);
        var ci = new SDL_GPUTextureCreateInfo
        {
            type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D,
            format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D32_FLOAT,
            usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET,
            width = w, height = h, layer_count_or_depth = 1, num_levels = 1,
        };
        _depth = CreateNamedTexture(Device, ci, $"Uo.Render depth {w}x{h}", this);
        _depthW = w; _depthH = h;
        DepthRecreations++;
    }

    public int DepthRecreations;
    bool _saidNoAttachment;

    /// <summary>SDL_CreateGPUTexture with a debug name. SDL applies names only on a debug-mode device (FNA3D: Debug builds),
    /// where they show up in validation messages and GPU crash dumps.</summary>
    /// <param name="owner">Asked about a failure (<see cref="NotMade"/>); null: nobody.</param>
    internal static IntPtr CreateNamedTexture(IntPtr device, SDL_GPUTextureCreateInfo ci, string name, Renderer owner)
    {
        uint props = SDL_CreateProperties();
        SDL_SetStringProperty(props, SDL_PROP_GPU_TEXTURE_CREATE_NAME_STRING, name);
        ci.props = props;
        var tex = SDL_CreateGPUTexture(device, in ci);
        SDL_DestroyProperties(props);
        if (tex == IntPtr.Zero) owner?.NotMade(name);
        return tex;
    }

    public void EnsureOffscreen(uint w, uint h)
    {
        if (_offscreen != IntPtr.Zero && _offW == w && _offH == h) return;
        if (_offscreen != IntPtr.Zero) SDL_ReleaseGPUTexture(Device, _offscreen);
        var ci = new SDL_GPUTextureCreateInfo
        {
            type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D,
            format = ColorFormat,
            usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER,
            width = w, height = h, layer_count_or_depth = 1, num_levels = 1,
        };
        _offscreen = CreateNamedTexture(Device, ci, $"Uo.Render offscreen {w}x{h}", this);
        _offW = w; _offH = h;
    }

    public struct FrameInput
    {
        public TieDraw[] TieDraws;
        public int TieOpaqueCount, TieAlphaCount;
        public ChunkStore Chunks;
        public PageResidency Pages;
        /// <summary>Indexed8 anim pages (null: none); its table is uploaded at <see cref="PackSet.AnimPageBase"/>.</summary>
        public PageResidency AnimPages;
        public int AnimTableBase;
        public ChunkDraw[] Table;
        public int ChunkCount, Instances;
        public FrameUniforms Uniforms;
        public bool LinearFilter;
        public long Frame;
        public int ChunkUploadBudget;
        public string ScreenshotPath; // offscreen only
        public bool GpuSample;        // offscreen bench: submit and wait, timing this frame's GPU work
        // Dynamic instances (mobiles, items): uploaded every frame to a reserved range of the instance buffer starting at
        // DynamicFirst. The caller appends a chunk-table entry for the range, so they draw in the same depth-tested call.
        public SpriteInstance[] Dynamic;
        public float[] LandAnchors;
        public bool LandClip;
        public int LandClipSamples;
        public IntPtr LandSurfaceTarget;
        public string LandClipHostReason;
        public int DynamicCount;
        public uint DynamicFirst;
        /// <summary>Translucent pass: instance indices, back to front (ascending depth key); at most MaxTranslucent.</summary>
        public uint[] Translucent;
        public int TranslucentCount;
        /// <summary>When the list holds effect blends with their own pipeline: the list as runs of one blend each, in order
        /// (0 runs = one premultiplied draw).</summary>
        public TransRun[] TransRuns;
        public int TransRunCount;
        /// <summary>Override hash (OverrideSlots entries) or null; uploaded only when non-null.</summary>
        public OverrideEntry[] Overrides;
        /// <summary>With <see cref="SharesFrame"/>: the host's command buffer, with no pass open. Zero: it has none, the frame is
        /// lost and nothing is taken from the upload queues.</summary>
        public IntPtr Commands;
        /// <summary>External mode: the host's colour target this frame (re-fetched every frame: hosts recreate it on resize).</summary>
        public IntPtr Target;
        public uint TargetWidth, TargetHeight;
        public SDL_GPUTextureFormat TargetFormat;
        /// <summary>Keep the target's contents (LOAD) instead of clearing it, so host layers drawn earlier stay underneath.</summary>
        public bool LoadTarget;
        /// <summary>Run the copy pass (chunk and page uploads, tables) but draw nothing: no target is touched.</summary>
        public bool StreamOnly;
        /// <summary>The camera jumped this frame (teleport): a good moment for the arrays to grow (<see cref="GrowthPolicy"/>).</summary>
        public bool Hold;
        /// <summary>Viewport inside the target in pixels; width 0 = the whole target.</summary>
        public int ViewportX, ViewportY, ViewportWidth, ViewportHeight;
    }

    public int LastChunkUploads, DrawCalls;
    readonly UploadContentCache _tableContent = new(), _dynamicContent = new(), _transContent = new(), _overrideContent = new();
    ChunkDraw[] _transUpload = [];
    public long AcquireWaitTicks;
    public bool ForcePoint;
    public SDL_FColor ClearColor = new() { r = 0.02f, g = 0.02f, b = 0.03f, a = 1 };
    public uint TargetW, TargetH;
    public int ViewportW, ViewportH;

    readonly record struct FrameTarget(IntPtr Command, IntPtr Texture, uint Width, uint Height, SDL_GPUTextureFormat Format, bool Drawable);

    /// <summary>External mode, set before the first frame: the frame is recorded into the host's command buffer
    /// (<see cref="FrameInput.Commands"/>), at the place where the host calls, and submitted by the host, which then calls
    /// <see cref="FrameSubmitted"/>. False: each frame has a command buffer of its own and is submitted at once.</summary>
    public bool SharesFrame;

    /// <summary>The device made a texture of an integer format to sample from, as the animation pages are. The shaders only Load
    /// from it, which every driver of ours can, but SDL's debug mode refuses it.</summary>
    public bool HasIntegerTexture => _dummyAnimTex != IntPtr.Zero;

    /// <summary>With <see cref="SharesFrame"/>, asked before each submit of the host's: it carries staging copies.</summary>
    public bool WantsFence => _copies.NeedsFence;

    /// <summary>With <see cref="SharesFrame"/>, after each submit of the host's, also one that holds nothing of this renderer.
    /// Never blocks.</summary>
    /// <param name="fence">Its fence when <see cref="WantsFence"/> asked for one; it is released here once it is done.</param>
    /// <exception cref="GpuFenceException">See <see cref="Refused"/>.</exception>
    public void FrameSubmitted(IntPtr fence)
    {
        long serial = _copies.Submit();
        if (fence != IntPtr.Zero) _copies.Track(serial, fence);
        _copies.Poll(); // here too: the host also submits frames without a world, and nobody else would give the fences back
    }

    /// <summary>Records one frame, and submits it unless the host does (<see cref="SharesFrame"/>). Returns false if the swapchain
    /// was unavailable (minimized), or the external target or the host's command buffer is missing. In external mode with a
    /// command buffer of its own call it before the host submits the one that samples the target: queue order then has the
    /// world finished first.</summary>
    public bool RenderFrame(ref FrameInput f)
    {
        if (!AcquireFrameTarget(ref f, out var target)) return false;
        var land = SelectLandFrame(ref f, target.Width, target.Height, target.Format, !f.StreamOnly && target.Drawable);
        if (land == LandFrameState.Active) return RenderPreparedFrame<LandSubmission>(target.Command, target.Texture, target.Width, target.Height, target.Format, target.Drawable, ref f);
        if (land == LandFrameState.Refused) return RenderPreparedFrame<RefusedLandSubmission>(target.Command, target.Texture, target.Width, target.Height, target.Format, target.Drawable, ref f);
#if MUOC_DEVTOOLS
        if (LandSubmissionCheck.Enabled) return RenderPreparedFrame<CheckedSubmission>(target.Command, target.Texture, target.Width, target.Height, target.Format, target.Drawable, ref f);
#endif
        return RenderPreparedFrame<OrdinarySubmission>(target.Command, target.Texture, target.Width, target.Height, target.Format, target.Drawable, ref f);
    }

    /// <summary>Host mode: keep the frame's capture specialization through native submission.</summary>
    public bool RenderFrame<TSubmission>(ref FrameInput f) where TSubmission : struct
    {
        if (!AcquireFrameTarget(ref f, out var target)) return false;
        var land = SelectLandFrame(ref f, target.Width, target.Height, target.Format, !f.StreamOnly && target.Drawable);
        if (land == LandFrameState.Refused) return RenderPreparedFrame<RefusedLandSubmission>(target.Command, target.Texture, target.Width, target.Height, target.Format, target.Drawable, ref f);
        if (typeof(TSubmission) == typeof(LandSubmission) && land != LandFrameState.Active)
        {
            // Resource refusal is exceptional; the host observes this outcome before overlay replay.
#if MUOC_DEVTOOLS
            return RenderPreparedFrame<CheckedSubmission>(target.Command, target.Texture, target.Width, target.Height, target.Format, target.Drawable, ref f);
#else
            return RenderPreparedFrame<OrdinarySubmission>(target.Command, target.Texture, target.Width, target.Height, target.Format, target.Drawable, ref f);
#endif
        }
        return RenderPreparedFrame<TSubmission>(target.Command, target.Texture, target.Width, target.Height, target.Format, target.Drawable, ref f);
    }

    bool AcquireFrameTarget(ref FrameInput f, out FrameTarget frameTarget)
    {
        frameTarget = default;
        if (Mode == RendererMode.External && !f.StreamOnly && (f.Target == IntPtr.Zero || f.TargetWidth == 0 || f.TargetHeight == 0)) return false;
        if (SharesFrame && f.Commands == IntPtr.Zero) return false; // the host counts it
        var cmd = SharesFrame ? f.Commands : SDL_AcquireGPUCommandBuffer(Device);
        if (cmd == IntPtr.Zero)
        {
            SubmitFailures++;
            LastSubmitError = SDL_GetError();
            return false;
        }
        IntPtr target = IntPtr.Zero;
        uint tw = 0, th = 0;
        var format = ColorFormat;
        bool drawable = true;
        bool streaming = f.StreamOnly;
        if (!streaming)
        {
            if (Mode == RendererMode.Offscreen)
            {
                target = _offscreen; tw = _offW; th = _offH;
            }
            else if (Mode == RendererMode.External)
            {
                target = f.Target; tw = f.TargetWidth; th = f.TargetHeight; format = f.TargetFormat;
            }
            else
            {
                // Uploads can set or release an art hold. Acquiring now would present an undrawn
                // swapchain texture when that upload leaves the frame held.
                drawable = false;
            }
        }
        frameTarget = new FrameTarget(cmd, target, tw, th, format, drawable);
        return true;
    }

    bool RenderPreparedFrame<TSubmission>(IntPtr cmd, IntPtr target, uint tw, uint th, SDL_GPUTextureFormat format, bool drawable, ref FrameInput f)
        where TSubmission : struct
    {
        if (f.TieDraws == null) EnsureTieWinner(false, 0, 0); // releasing never fails
        long diagUpload = RenderDiagnostics.Stamp();
        // ---- stage instance uploads + frame table into the frame transfer buffer
        uint tableBytes = (uint)(f.ChunkCount * sizeof(ChunkDraw));
        uint dynBytes = (uint)(f.DynamicCount * sizeof(SpriteInstance));
        int transCount = Math.Min(f.TranslucentCount, MaxTranslucent);
        uint transBytes = (uint)(transCount * sizeof(ChunkDraw));
        uint ovBytes = f.Overrides != null && OverrideSlots > 0 ? (uint)(OverrideSlots * sizeof(OverrideEntry)) : 0;
        _tableContent.EnsureCapacity(f.Table.Length * sizeof(ChunkDraw));
        _dynamicContent.EnsureCapacity((f.Dynamic?.Length ?? 0) * sizeof(SpriteInstance));
        _transContent.EnsureCapacity(MaxTranslucent * sizeof(ChunkDraw));
        _overrideContent.EnsureCapacity(OverrideSlots * sizeof(OverrideEntry));
        if (_transUpload.Length < MaxTranslucent) _transUpload = new ChunkDraw[MaxTranslucent];
        for (int i = 0; i < transCount; i++) _transUpload[i] = new ChunkDraw { First = f.Translucent[i] };
        var tableData = MemoryMarshal.AsBytes(f.Table.AsSpan(0, f.ChunkCount));
        var dynamicData = MemoryMarshal.AsBytes(f.Dynamic.AsSpan(0, f.DynamicCount));
        var transData = MemoryMarshal.AsBytes(_transUpload.AsSpan(0, transCount));
        var overrideData = MemoryMarshal.AsBytes(f.Overrides.AsSpan(0, (int)ovBytes / sizeof(OverrideEntry)));
        bool uploadTable = PrepareUpload(_tableContent, tableData, _frameTableBuf, 0, tableBytes, DiagMetric.ChunkTableUploadSkips);
        bool uploadDynamic = PrepareUpload(_dynamicContent, dynamicData, InstanceBuffer, f.DynamicFirst * (uint)sizeof(SpriteInstance), dynBytes, DiagMetric.DynamicUploadSkips);
        bool uploadTrans = PrepareUpload(_transContent, transData, _frameTableBuf, TransBase * 8, transBytes, DiagMetric.TranslucentUploadSkips);
        bool uploadOverride = PrepareUpload(_overrideContent, overrideData, _frameTableBuf, OverrideBase * 8, ovBytes, DiagMetric.OverrideUploadSkips);
        bool map = f.Chunks.UploadQueueLength > 0 || uploadTable || uploadDynamic || uploadTrans || uploadOverride;
        byte* mapped = null;
        if (map)
        {
            mapped = MapForFrame(_frameTransfer);
            RenderDiagnostics.Add(DiagMetric.FrameTransferMaps, 1);
        }
        uint offset = 0;
        LastChunkUploads = f.Chunks.StageUploads(mapped, ref offset, FrameTransferSize - tableBytes - dynBytes - transBytes - ovBytes - 1024, f.ChunkUploadBudget);
        offset = (offset + 255) & ~255u;
        uint tableOffset = offset;
        if (uploadTable)
            fixed (ChunkDraw* src = f.Table) Buffer.MemoryCopy(src, mapped + tableOffset, tableBytes, tableBytes);
        uint dynOffset = (tableOffset + tableBytes + 255) & ~255u;
        if (uploadDynamic)
            fixed (SpriteInstance* src = f.Dynamic) Buffer.MemoryCopy(src, mapped + dynOffset, dynBytes, dynBytes);
        uint transOffset = (dynOffset + dynBytes + 255) & ~255u;
        var tdst = (uint*)(mapped + transOffset);
        if (uploadTrans)
            for (int i = 0; i < transCount; i++) { tdst[2 * i] = f.Translucent[i]; tdst[2 * i + 1] = 0; }
        uint ovOffset = (transOffset + transBytes + 255) & ~255u;
        if (uploadOverride)
            fixed (OverrideEntry* src = f.Overrides) Buffer.MemoryCopy(src, mapped + ovOffset, ovBytes, ovBytes);
        if (map) SDL_UnmapGPUTransferBuffer(Device, _frameTransfer);

        var copy = SDL_BeginGPUCopyPass(cmd);
        CopyGrownInstances(copy); // before this frame's instance uploads, which may land inside the old range
        var ch = f.Chunks;
        for (int i = 0; i < ch.UploadCount; i++)
        {
            var src = new SDL_GPUTransferBufferLocation { transfer_buffer = _frameTransfer, offset = ch.UploadSrc[i] };
            var dst = new SDL_GPUBufferRegion { buffer = InstanceBuffer, offset = ch.UploadDst[i], size = ch.UploadSize[i] };
            SDL_UploadToGPUBuffer(copy, in src, in dst, false);
            RenderDiagnostics.Add(DiagMetric.BufferUploadBytes, dst.size);
            RenderDiagnostics.Add(DiagMetric.BufferUploadCalls, 1);
        }
        // A cycled backing has unspecified contents. Partial uploads MUST preserve the existing backing; SDL orders
        // the writes after earlier reads.
        bool cycle = false;
        if (uploadTable)
        {
            UploadFrameTable(copy, tableOffset, 0, tableBytes, ref cycle);
            CountUpload(DiagMetric.ChunkTableUploadCalls, DiagMetric.ChunkTableUploadBytes, tableBytes);
        }
        if (uploadTrans)
        {
            UploadFrameTable(copy, transOffset, TransBase * 8, transBytes, ref cycle);
            CountUpload(DiagMetric.TranslucentUploadCalls, DiagMetric.TranslucentUploadBytes, transBytes);
        }
        if (uploadOverride)
        {
            UploadFrameTable(copy, ovOffset, OverrideBase * 8, ovBytes, ref cycle);
            CountUpload(DiagMetric.OverrideUploadCalls, DiagMetric.OverrideUploadBytes, ovBytes);
        }
        if (uploadDynamic)
        {
            var src = new SDL_GPUTransferBufferLocation { transfer_buffer = _frameTransfer, offset = dynOffset };
            var dst = new SDL_GPUBufferRegion { buffer = InstanceBuffer, offset = f.DynamicFirst * (uint)sizeof(SpriteInstance), size = dynBytes };
            SDL_UploadToGPUBuffer(copy, in src, in dst, false);
            RenderDiagnostics.Add(DiagMetric.BufferUploadBytes, dst.size);
            RenderDiagnostics.Add(DiagMetric.BufferUploadCalls, 1);
            CountUpload(DiagMetric.DynamicUploadCalls, DiagMetric.DynamicUploadBytes, dynBytes);
        }
        _copies.Poll();
        f.Pages.Retire = _copies;
        if (f.AnimPages != null) f.AnimPages.Retire = _copies;
        f.Pages.Upload(copy, f.Frame, f.StreamOnly || f.Hold);
        f.AnimPages?.Upload(copy, f.Frame, f.StreamOnly || f.Hold);
        if (f.Pages.TableDirty || f.AnimPages is { TableDirty: true })
        {
            var p = MapForFrame(_pageTableTransfer);
            int artBytes = Math.Min(f.Pages.Table.Length * 4, _pageTableBytes);
            fixed (uint* src = f.Pages.Table) Buffer.MemoryCopy(src, p, _pageTableBytes, artBytes);
            if (f.AnimPages != null)
            {
                int animBytes = Math.Min(f.AnimPages.Table.Length * 4, _pageTableBytes - f.AnimTableBase * 4);
                fixed (uint* src = f.AnimPages.Table) Buffer.MemoryCopy(src, p + f.AnimTableBase * 4, animBytes, animBytes);
                f.AnimPages.TableDirty = false;
            }
            SDL_UnmapGPUTransferBuffer(Device, _pageTableTransfer);
            var src2 = new SDL_GPUTransferBufferLocation { transfer_buffer = _pageTableTransfer };
            var dst = new SDL_GPUBufferRegion { buffer = _pageTableBuf, size = (uint)_pageTableBytes };
            SDL_UploadToGPUBuffer(copy, in src2, in dst, true);
            RenderDiagnostics.Add(DiagMetric.BufferUploadBytes, dst.size);
            RenderDiagnostics.Add(DiagMetric.BufferUploadCalls, 1);
            CountUpload(DiagMetric.PageTableUploadCalls, DiagMetric.PageTableUploadBytes, dst.size);
            f.Pages.TableDirty = false;
        }
        else RenderDiagnostics.Add(DiagMetric.PageTableUploadSkips, 1);
        if (f.TieDraws != null && !UploadTieDraws(copy, in f))
        {
            SDL_EndGPUCopyPass(copy);
            return FailTieFrame(cmd);
        }
        if (typeof(TSubmission) == typeof(LandSubmission)) UploadLandAnchors(copy, in f);
        SDL_EndGPUCopyPass(copy);
        RenderDiagnostics.Elapsed(DiagMetric.UploadTicks, diagUpload);

        if (f.StreamOnly || f.Pages.ArtHeld)
        {
            // uploads only: the host keeps showing its previous frame while the view streams in
            DrawCalls = 0;
            if (SubmitFrame(cmd)) return true;
            SubmitFailures++;
            LastSubmitError = SDL_GetError();
            return false;
        }

        if (Mode == RendererMode.Window)
        {
            long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
            drawable = SDL_WaitAndAcquireGPUSwapchainTexture(cmd, Window, out target, out tw, out th) && target != IntPtr.Zero;
            AcquireWaitTicks = System.Diagnostics.Stopwatch.GetTimestamp() - w0;
            if (drawable && typeof(TSubmission) == typeof(LandSubmission))
            {
                bool available = PrepareWindowLandFrame(ref f, tw, th, format);
                if (!available)
                {
#if MUOC_DEVTOOLS
                    return DrawPreparedFrame<CheckedSubmission>(cmd, target, tw, th, format, ref f, transCount, ovBytes);
#else
                    return DrawPreparedFrame<OrdinarySubmission>(cmd, target, tw, th, format, ref f, transCount, ovBytes);
#endif
                }
            }
            else if (drawable && typeof(TSubmission) == typeof(RefusedLandSubmission))
                UpdateLandClipRequest(true, tw, th, format, f.Uniforms.DepthModel != 0, f.LandClipSamples);
        }
        if (!drawable)
        {
            SubmitFrame(cmd); // it carries this frame's uploads even when acquisition failed
            return false;
        }
        if (typeof(TSubmission) == typeof(RefusedLandSubmission))
        {
#if MUOC_DEVTOOLS
            if (LandSubmissionCheck.Enabled) return DrawPreparedFrame<CheckedSubmission>(cmd, target, tw, th, format, ref f, transCount, ovBytes);
#endif
            return DrawPreparedFrame<OrdinarySubmission>(cmd, target, tw, th, format, ref f, transCount, ovBytes);
        }
        return DrawPreparedFrame<TSubmission>(cmd, target, tw, th, format, ref f, transCount, ovBytes);
    }

    bool DrawPreparedFrame<TSubmission>(IntPtr cmd, IntPtr target, uint tw, uint th, SDL_GPUTextureFormat format,
        ref FrameInput f, int transCount, uint ovBytes) where TSubmission : struct
    {
        TargetW = tw; TargetH = th;
        EnsureDepth(tw, th);
        if (!EnsureTieWinner(f.TieDraws != null, tw, th)) return FailTieFrame(cmd);
        if (target == IntPtr.Zero || _depth == IntPtr.Zero)
        {
            // SDL's drivers read a missing attachment all the same. The next frame tries again.
            if (!_saidNoAttachment) Console.Error.WriteLine($"no world target or depth of {tw}x{th}: {SDL_GetError()}; the world is not drawn");
            _saidNoAttachment = true;
            SubmitFrame(cmd); // it carries this frame's uploads
            return false;
        }
        bool geo = f.Uniforms.DepthModel != 0;
        var (opaque, translucentPipe) = typeof(TSubmission) == typeof(LandSubmission) ? LandPipelines(format) : Pipelines(format, geo);

        int vx = 0, vy = 0, vw = (int)tw, vh = (int)th;
        if (f.ViewportWidth > 0 && f.ViewportHeight > 0) { vx = f.ViewportX; vy = f.ViewportY; vw = f.ViewportWidth; vh = f.ViewportHeight; }
        ViewportW = vw; ViewportH = vh;

        var color = new SDL_GPUColorTargetInfo
        {
            texture = target,
            clear_color = ClearColor,
            load_op = f.LoadTarget ? SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD : SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR,
            store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE,
        };
        var depth = new SDL_GPUDepthStencilTargetInfo
        {
            texture = _depth, clear_depth = 1, load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR,
            store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_DONT_CARE,
            stencil_load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE, stencil_store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_DONT_CARE,
            cycle = true,
        };
        DrawCalls = 0;
        var u = f.Uniforms;
        u.InvViewportX = 1f / vw;
        u.InvViewportY = 1f / vh;
        u.Sharp = f.LinearFilter || ForcePoint ? 0u : 1u;
        u.AtlasSize = 1f / u.InvAtlas;
        if (f.AnimPages != null) { u.AnimAtlasSize = f.AnimPages.PageSize; u.InvAnimAtlas = 1f / f.AnimPages.PageSize; }
        u.OverrideMask = ovBytes > 0 ? (uint)(OverrideSlots - 1) : 0;
        u.OverrideBase = OverrideBase;
        u.TransBase = TransBase;
#if MUOC_DEVTOOLS
        if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandSubmissionCheck.Begin(this, in f);
#endif
        if (typeof(TSubmission) == typeof(LandSubmission)) DrawLandPasses(cmd, ref f, ref u, ref color, ref depth, vx, vy, vw, vh, tw, th, format);
        if (f.TieDraws != null) DrawExplicitTieObjects(cmd, ref f, ref u, ref color, ref depth, format, vx, vy, vw, vh);
        else DrawObjects<TSubmission>(cmd, ref f, ref u, ref color, ref depth, opaque, translucentPipe, format, geo, transCount, vx, vy, vw, vh);

#if MUOC_DEVTOOLS
        if (typeof(TSubmission) != typeof(OrdinarySubmission)) LandSubmissionCheck.End(this, in f);
#endif

        if (f.ScreenshotPath != null && Offscreen)
        {
            bool saved = SubmitAndSave(cmd, f.ScreenshotPath, _offscreen, tw, th, ColorFormat, frame: true);
            if (!saved) InvalidateUploadContents();
            return saved;
        }

        if (Offscreen && Throttle)
        {
            // No swapchain to pace us: keep at most 2 frames in flight with fences, so the frame interval
            // becomes max(CPU, GPU) and a GPU-bound run measures GPU frame time.
            long ts = System.Diagnostics.Stopwatch.GetTimestamp();
            var fence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
            long serial = _copies.Submit();
            if (fence == IntPtr.Zero)
            {
                InvalidateUploadContents();
                _copies.Failed(serial); // no proof either way: its copies stay pending (CopyRetirement.Failed)
                SubmitFailures++;
                LastSubmitError = SDL_GetError();
                return false;
            }
            if (f.GpuSample)
            {
                WaitAndReleaseFence(fence, "GPU sample");
                _copies.MarkRetired(serial);
                GpuSampleTicks = System.Diagnostics.Stopwatch.GetTimestamp() - ts;
                return true;
            }
            // the new fence takes its slot first, so a failed wait on the old one leaves no fence untracked
            var old = _fences[_fenceHead];
            long oldSerial = _fenceSerials[_fenceHead];
            _fences[_fenceHead] = fence;
            _fenceSerials[_fenceHead] = serial;
            _fenceHead = (_fenceHead + 1) % _fences.Length;
            if (old != IntPtr.Zero)
            {
                WaitAndReleaseFence(old, "frame throttle");
                _copies.MarkRetired(oldSerial);
            }
            return true;
        }

        if (!SubmitFrame(cmd))
        {
            // e.g. VK_ERROR_DEVICE_LOST after a driver reset: every later frame fails too
            SubmitFailures++;
            LastSubmitError = SDL_GetError();
            return false;
        }
        return true;
    }

    /// <summary>Frames whose command buffer could not be acquired or submitted, and SDL's error for the last one (a lost
    /// device, typically). SDL_GPU doesn't recover from that, and its Vulkan backend leaks every failed submit.</summary>
    public int SubmitFailures;
    public string LastSubmitError;

    /// <summary>Submits the frame command buffer; with a fence (tracked by <see cref="Copies"/>) when it carries page
    /// staging copies, so their slots can be reused once it signals, or when an earlier failed submit still waits for a
    /// later fence (<see cref="CopyRetirement.Failed"/>). The host's command buffer is left to the host.</summary>
    bool SubmitFrame(IntPtr cmd)
    {
        if (SharesFrame) return true; // FrameSubmitted
        if (!_copies.NeedsFence)
        {
            bool ok = SDL_SubmitGPUCommandBuffer(cmd);
            if (!ok) InvalidateUploadContents();
            _copies.Submit();
            return ok;
        }
        var fence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
        if (fence == IntPtr.Zero) InvalidateUploadContents();
        _copies.Track(_copies.Submit(), fence);
        return fence != IntPtr.Zero;
    }

    void InvalidateUploadContents()
    {
        _tableContent.Invalidate(); _dynamicContent.Invalidate(); _transContent.Invalidate(); _overrideContent.Invalidate();
    }

    bool PrepareUpload(UploadContentCache cache, ReadOnlySpan<byte> bytes, IntPtr buffer, uint offset, uint size, DiagMetric skips)
    {
        bool upload = cache.Prepare(bytes, buffer, offset);
        if (size == 0) return false;
        if (!upload)
        {
            RenderDiagnostics.Add(skips, 1);
        }
        return upload;
    }

    static void CountUpload(DiagMetric calls, DiagMetric bytes, uint size)
    {
        RenderDiagnostics.Add(calls, 1);
        RenderDiagnostics.Add(bytes, size);
    }

    void UploadFrameTable(IntPtr copy, uint srcOffset, uint dstOffset, uint bytes, ref bool cycle)
    {
        var src = new SDL_GPUTransferBufferLocation { transfer_buffer = _frameTransfer, offset = srcOffset };
        var dst = new SDL_GPUBufferRegion { buffer = _frameTableBuf, offset = dstOffset, size = bytes };
        SDL_UploadToGPUBuffer(copy, in src, in dst, cycle);
        RenderDiagnostics.Add(DiagMetric.BufferUploadBytes, bytes);
        RenderDiagnostics.Add(DiagMetric.BufferUploadCalls, 1);
        cycle = false;
    }


    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    void BindSelected<TSubmission>(IntPtr pass, IntPtr pipeline, ref FrameInput f, int vx, int vy, int vw, int vh) where TSubmission : struct
    {
        if (typeof(TSubmission) == typeof(LandSubmission)) BindLand(pass, pipeline, ref f, vx, vy, vw, vh);
#if MUOC_DEVTOOLS
        else if (typeof(TSubmission) == typeof(CheckedSubmission)) BindChecked(pass, pipeline, ref f, vx, vy, vw, vh);
#endif
        else Bind(pass, pipeline, ref f, vx, vy, vw, vh);
    }

    void DrawObjects<TSubmission>(IntPtr cmd, ref FrameInput f, ref FrameUniforms u,
        ref SDL_GPUColorTargetInfo color, ref SDL_GPUDepthStencilTargetInfo depth,
        IntPtr opaque, IntPtr translucentPipe, SDL_GPUTextureFormat format, bool geo, int transCount,
        int vx, int vy, int vw, int vh) where TSubmission : struct
    {
        fixed (SDL_GPUColorTargetInfo* colorPtr = &color)
        fixed (SDL_GPUDepthStencilTargetInfo* depthPtr = &depth)
        fixed (FrameUniforms* uniforms = &u)
        {
            var pass = SDL_BeginGPURenderPass(cmd, colorPtr, 1, depthPtr);
            if (f.ChunkCount > 0 && f.Instances > 0)
            {
                BindSelected<TSubmission>(pass, opaque, ref f, vx, vy, vw, vh);
                u.Pass = 0;
                SDL_PushGPUVertexUniformData(cmd, 0, (IntPtr)uniforms, (uint)sizeof(FrameUniforms));
                DrawFramePrimitives<TSubmission>(pass, in f, in u, 6, (uint)f.Instances, 0, 0);
                DrawCalls++;
            }
            if (transCount > 0 && f.TransRunCount == 0)
            {
                BindSelected<TSubmission>(pass, translucentPipe, ref f, vx, vy, vw, vh);
                u.Pass = 1;
                SDL_PushGPUVertexUniformData(cmd, 0, (IntPtr)uniforms, (uint)sizeof(FrameUniforms));
                DrawFramePrimitives<TSubmission>(pass, in f, in u, 6, (uint)transCount, 0, 0);
                DrawCalls++;
            }
            else if (transCount > 0)
            {
                // effect blends: one draw per run, its first list entry passed as TransBase (SV_InstanceID restarts at 0;
                // first_instance isn't portable with it)
                u.Pass = 1;
                IntPtr bound = IntPtr.Zero;
                for (int r = 0; r < f.TransRunCount; r++)
                {
                    var run = f.TransRuns[r];
                    int count = Math.Min(run.Count, transCount - run.Start);
                    if (count <= 0) continue;
                    var pipe = run.Blend == InstanceBlend.Normal ? translucentPipe : (typeof(TSubmission) == typeof(LandSubmission) ? LandBlendPipeline(format, run.Blend, geo) : BlendPipeline(format, run.Blend, geo));
                    if (pipe != bound) { BindSelected<TSubmission>(pass, pipe, ref f, vx, vy, vw, vh); bound = pipe; }
                    u.TransBase = TransBase + (uint)run.Start;
                    SDL_PushGPUVertexUniformData(cmd, 0, (IntPtr)uniforms, (uint)sizeof(FrameUniforms));
                    DrawFramePrimitives<TSubmission>(pass, in f, in u, 6, (uint)count, 0, 0);
                    DrawCalls++;
                }
            }
            SDL_EndGPURenderPass(pass);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    void DrawFramePrimitives<TSubmission>(IntPtr pass, in FrameInput frame, in FrameUniforms uniforms,
        uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance) where TSubmission : struct
    {
#if MUOC_DEVTOOLS
        if (typeof(TSubmission) != typeof(OrdinarySubmission))
            LandSubmissionCheck.Draw(this, in frame, in uniforms, vertexCount, instanceCount, firstVertex, firstInstance);
#endif
        SDL_DrawGPUPrimitives(pass, vertexCount, instanceCount, firstVertex, firstInstance);
    }

    void Bind(IntPtr pass, IntPtr pipeline, ref FrameInput f, int vx, int vy, int vw, int vh)
    {
        SDL_BindGPUGraphicsPipeline(pass, pipeline);
        var vp = new SDL_GPUViewport { x = vx, y = vy, w = vw, h = vh, min_depth = 0, max_depth = 1 };
        SDL_SetGPUViewport(pass, in vp);
        var sc = new SDL_Rect { x = vx, y = vy, w = vw, h = vh };
        SDL_SetGPUScissor(pass, in sc);
        Span<IntPtr> bufs = stackalloc IntPtr[3] { InstanceBuffer, _frameTableBuf, _pageTableBuf };
        SDL_BindGPUVertexStorageBuffers(pass, 0, bufs, 3);
        Span<SDL_GPUTextureSamplerBinding> samp = stackalloc SDL_GPUTextureSamplerBinding[3];
        samp[0] = new SDL_GPUTextureSamplerBinding { texture = f.Pages.Texture, sampler = ForcePoint && !f.LinearFilter ? _samplerPoint : _samplerLinear }; // sharp-bilinear in the shader when scale >= 1
        samp[1] = new SDL_GPUTextureSamplerBinding { texture = _hueTex, sampler = _samplerHue };
        samp[2] = new SDL_GPUTextureSamplerBinding { texture = f.AnimPages?.Texture ?? _dummyAnimTex, sampler = _samplerHue }; // Load only
        SDL_BindGPUFragmentSamplers(pass, 0, samp, 3);
        Span<IntPtr> fbufs = stackalloc IntPtr[1] { _paletteBuf };
        SDL_BindGPUFragmentStorageBuffers(pass, 0, fbufs, 1);
    }

    /// <summary>Offscreen bench: fence-throttle submissions (see RenderFrame).</summary>
    public bool Throttle;
    readonly IntPtr[] _fences = new IntPtr[2];
    readonly long[] _fenceSerials = new long[2];
    int _fenceHead;
    /// <summary>Submit → fence-signalled time of the last GpuSample frame (taken after the GPU was idle).</summary>
    public long GpuSampleTicks;

    bool TryWaitFence(IntPtr fence)
    {
        if (fence == IntPtr.Zero) return false;
        Span<IntPtr> one = stackalloc IntPtr[1] { fence };
        return SDL_WaitForGPUFences(Device, true, one, 1);
    }

    bool CopyFinished(IntPtr fence)
    {
        if (_losesDevice != null) SDL_ClearError();
        if (!SDL_QueryGPUFence(Device, fence))
        {
            // SDL answers "not done" to a question that failed too, and tells that by its text alone
            if (_losesDevice != null && *SDL3.SdlNative.SDL_GetErrorBytes() != 0) Refused("fence query");
            return false;
        }
        // A query alone does not service SDL's deferred destroys. This already-signalled wait retires command refs too.
        if (TryWaitFence(fence)) return true;
        Refused("copy retirement");
        throw new GpuFenceException("copy retirement: " + SDL_GetError());
    }

    readonly Action<string> _losesDevice;
    readonly Func<bool> _lostByFailure;

    /// <summary>SDL refused work on the device that we share with a host which wants to know (<see cref="Refused"/>). No call to
    /// SDL_GPU is made any more, also not by the end of this object.</summary>
    public bool DeviceIsLost { get; private set; }

    /// <summary>The host found the loss. No native call is made from here on, and <see cref="Dispose"/> ends the workers only.</summary>
    public void HostLostDevice() => DeviceIsLost = true;

    /// <summary>After work that SDL refused: a map, a command buffer, a submit, a wait or a fence query. With a host that wants to
    /// know, its device is lost by that, whatever the reason: it is told, and what is under way ends here. With another one this does
    /// nothing, and the caller goes on as it can.</summary>
    /// <exception cref="GpuFenceException">The device is lost.</exception>
    internal void Refused(string what)
    {
        if (_losesDevice == null) return;
        string reason = $"{what}: {SDL_GetError()}";
        DeviceIsLost = true;
        _losesDevice(reason);
        throw new GpuFenceException(reason);
    }

    /// <summary>Right after SDL made nothing: <see cref="Refused"/> if its text names a lost device. Otherwise, and with a host that
    /// does not want to know, the caller goes on as it can.</summary>
    /// <exception cref="GpuFenceException">The device is lost.</exception>
    internal void NotMade(string what)
    {
        if (_lostByFailure != null && _lostByFailure()) Refused(what);
    }

    byte* MapForFrame(IntPtr transfer)
    {
        var p = (byte*)SDL_MapGPUTransferBuffer(Device, transfer, true);
        if (p == null) Refused("transfer buffer map");
        return p;
    }

    /// <summary>Waits for <paramref name="fence"/> and releases it, also when the wait fails; a failed wait (e.g. device
    /// lost) then throws <see cref="GpuFenceException"/>, so no caller goes on to reuse or read memory the GPU might still
    /// be using.</summary>
    void WaitAndReleaseFence(IntPtr fence, string what)
    {
        bool ok;
        try { ok = TryWaitFence(fence); }
        finally { if (fence != IntPtr.Zero) SDL_ReleaseGPUFence(Device, fence); }
        if (!ok) throw new GpuFenceException($"{what}: fence wait failed: {SDL_GetError()}");
    }

    /// <summary>Median submit -> fence-signalled time of an empty command buffer on an idle GPU: the fixed overhead
    /// included in every GpuSample, subtracted to estimate net GPU frame time.</summary>
    public double MeasureSubmitOverheadMs(int n = 64)
    {
        DrainInFlight();
        var t = new double[n];
        for (int i = 0; i < n; i++)
        {
            var cmd = SDL_AcquireGPUCommandBuffer(Device);
            long ts = System.Diagnostics.Stopwatch.GetTimestamp();
            var fence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
            WaitAndReleaseFence(fence, "submit overhead");
            t[i] = (System.Diagnostics.Stopwatch.GetTimestamp() - ts) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }
        Array.Sort(t);
        return t[n / 2];
    }

    /// <summary>Waits for all in-flight frames; used before a GPU timing sample so the sample measures one frame alone.
    /// Every fence is released even if a wait fails; a failure then throws <see cref="GpuFenceException"/>. Nothing on a host's
    /// device that is lost: the wait may never end there.</summary>
    public void DrainInFlight()
    {
        if (DeviceIsLost) return;
        string failed = null;
        for (int i = 0; i < _fences.Length; i++)
        {
            if (_fences[i] == IntPtr.Zero) continue;
            if (!TryWaitFence(_fences[i]))
            {
                Refused("drain in-flight frames");
                failed ??= SDL_GetError();
            }
            SDL_ReleaseGPUFence(Device, _fences[i]);
            _fences[i] = IntPtr.Zero;
        }
        if (!SDL_WaitForGPUIdle(Device))
        {
            Refused("drain in-flight frames");
            failed ??= SDL_GetError();
        }
        else if (_copies != null)
        {
            _copies.MarkRetired(_copies.Serial - 1);
            _copies.Poll(); // every fence has signalled: release them
        }
        if (failed != null) throw new GpuFenceException("drain in-flight frames: GPU wait failed: " + failed);
    }

    /// <summary>RGBA8 pixels of the last screenshot (top row first).</summary>
    public byte[] LastScreenshot;

    /// <summary>Downloads a colour texture (RGBA8 or BGRA8) and writes it as PNG (null path: only <see cref="LastScreenshot"/>).
    /// Waits for the GPU. Used by test harnesses on targets they own.</summary>
    public bool SaveTexture(IntPtr texture, uint w, uint h, SDL_GPUTextureFormat format, string path)
        => SubmitAndSave(SDL_AcquireGPUCommandBuffer(Device), path, texture, w, h, format);

    bool SubmitAndSave(IntPtr cmd, string path, IntPtr texture, uint w, uint h, SDL_GPUTextureFormat format, bool frame = false)
    {
        uint bytes = w * h * 4;
        var tb = CreateTransfer(bytes, false);
        var copy = SDL_BeginGPUCopyPass(cmd);
        var src = new SDL_GPUTextureRegion { texture = texture, w = w, h = h, d = 1 };
        var dst = new SDL_GPUTextureTransferInfo { transfer_buffer = tb, pixels_per_row = w, rows_per_layer = h };
        SDL_DownloadFromGPUTexture(copy, in src, in dst);
        SDL_EndGPUCopyPass(copy);
        var fence = SDL_SubmitGPUCommandBufferAndAcquireFence(cmd);
        long serial = frame ? _copies.Submit() : 0; // the frame command buffer: it carries this frame's uploads
        if (frame && fence == IntPtr.Zero) _copies.Failed(serial); // the wait below throws; its copies stay pending
        byte[] px;
        try
        {
            // a failed wait throws before the download is mapped: never a half-written screenshot
            WaitAndReleaseFence(fence, "screenshot download");
            if (frame) _copies.MarkRetired(serial);
            var p = (byte*)SDL_MapGPUTransferBuffer(Device, tb, false);
            if (p == null) throw new Exception("screenshot transfer buffer map: " + SDL_GetError());
            px = new ReadOnlySpan<byte>(p, (int)bytes).ToArray();
            SDL_UnmapGPUTransferBuffer(Device, tb);
        }
        finally { SDL_ReleaseGPUTransferBuffer(Device, tb); }
        if (format == SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM)
            for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]);
        LastScreenshot = px;
        if (path != null) Png.Write(path, (int)w, (int)h, px);
        return true;
    }

    bool _windowClaimed, _disposed;

    /// <summary>Releases everything this renderer created. Also the cleanup of a constructor that failed part way, so any
    /// handle may still be null. One-shot: a second call (a retried world dispose) releases nothing again.</summary>
    public void Dispose()
    {
        if (Device == IntPtr.Zero || _disposed) return;
        _disposed = true;
        if (DeviceIsLost) return; // what is left goes with the process
        // a failed wait must not stop the releases below, unless the device is lost by it
        try { DrainInFlight(); }
        catch (GpuFenceException e)
        {
            Console.Error.WriteLine("renderer dispose: " + e.Message);
            if (DeviceIsLost) return;
        }
        _copies?.Dispose(); // the fences that a failed drain left
#if MUOC_DEVTOOLS
        DisposeCotProbe();
#endif
        static void Tex(IntPtr d, IntPtr t) { if (t != IntPtr.Zero) SDL_ReleaseGPUTexture(d, t); }
        static void Buf(IntPtr d, IntPtr b) { if (b != IntPtr.Zero) SDL_ReleaseGPUBuffer(d, b); }
        static void Xfer(IntPtr d, IntPtr t) { if (t != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(d, t); }
        static void Smp(IntPtr d, IntPtr t) { if (t != IntPtr.Zero) SDL_ReleaseGPUSampler(d, t); }
        static void Pipe(IntPtr d, IntPtr p) { if (p != IntPtr.Zero) SDL_ReleaseGPUGraphicsPipeline(d, p); }
        static void Shd(IntPtr d, IntPtr p) { if (p != IntPtr.Zero) SDL_ReleaseGPUShader(d, p); }
        DisposeTieOrder();
        DisposeLandClip();
        Tex(Device, _depth);
        Tex(Device, _offscreen);
        Tex(Device, _hueTex);
        Tex(Device, _dummyAnimTex);
        Buf(Device, _paletteBuf);
        Buf(Device, InstanceBuffer);
        Buf(Device, _growFrom);
        Buf(Device, _frameTableBuf);
        Buf(Device, _pageTableBuf);
        Xfer(Device, _frameTransfer);
        Xfer(Device, _pageTableTransfer);
        Smp(Device, _samplerPoint);
        Smp(Device, _samplerLinear);
        Smp(Device, _samplerHue);
        foreach (var p in _pipelines)
        {
            Pipe(Device, p.Opaque);
            Pipe(Device, p.Translucent);
        }
        foreach (var p in _blendPipelines) Pipe(Device, p.Pipeline);
        Shd(Device, _vs);
        Shd(Device, _ps);
        Shd(Device, _vsGeo);
        Shd(Device, _psGeo);
        if (_windowClaimed) SDL_ReleaseWindowFromGPUDevice(Device, Window);
        if (OwnsDevice) SDL_DestroyGPUDevice(Device);
    }
}
