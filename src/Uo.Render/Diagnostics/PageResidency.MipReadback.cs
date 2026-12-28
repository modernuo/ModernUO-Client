#if MUOC_DEVTOOLS
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Uo.Pack;
using Uo.Render.Diagnostics;
using static SDL3.SDL;
using static SDL3.SdlNative;

namespace Uo.Render;

public sealed unsafe partial class PageResidency
{
    static readonly string MipOutput = Environment.GetEnvironmentVariable("MUOC_GPU_MIP_COPY_OUT");
    static int _nextReadbackOwner;
    int _readbackOwner, _readbackGeneration;
    readonly List<MipDownload> _mipDownloads = new();

    sealed class MipDownload
    {
        internal IntPtr Buffer;
        internal long Serial, Started;
        internal MipReadbackRegion Region;
        internal byte[] Expected;
        internal string Directory, PackPath, PackHash;
        internal int OldLayers, NewLayers, SourceOffset, SourceBytes;
    }

    static string Csv(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";
    static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    void RecordMipReadback(IntPtr copy, IntPtr texture, int newLayers)
    {
        if (string.IsNullOrEmpty(MipOutput)) return;
        if (Retire == null) throw new InvalidOperationException("Mip readback requires tracked GPU copy fences");
        if (++_readbackGeneration > 8) throw new InvalidOperationException("Mip readback capped at eight growth generations per array");
        if (_readbackOwner == 0) _readbackOwner = Interlocked.Increment(ref _nextReadbackOwner);
        string directory = Path.Combine(Path.GetFullPath(MipOutput), $"array-{_readbackOwner}-growth-{_readbackGeneration}");
        Directory.CreateDirectory(directory);
        string retained = Path.Combine(directory, "retained.csv");
        using (var writer = new StreamWriter(retained, append: false))
        {
            writer.WriteLine("page,layer,mips,old_layers,new_layers,serial");
            for (int layer = 0; layer < Layers; layer++)
                if (_logicalOf[layer] >= 0) writer.WriteLine($"{_logicalOf[layer]},{layer},{MipCount},{Layers},{newLayers},{Retire.Serial}");
        }
        File.WriteAllText(Path.Combine(directory, "requested.csv"), "page,layer,mip,width,height,bytes,source_offset,source_bytes,source_format,expanded,pack_file,pack_sha256\n");
        File.WriteAllText(Path.Combine(directory, "completed.csv"), "timestamp_ticks,serial,page,layer,mip,width,height,format,bytes,differences,gpu_sha256,pack_sha256,gpu_file,expected_file\n");
        int[] retainedPages = _logicalOf.AsSpan(0, Layers).ToArray();
        int previousPage = -1;
        byte[] chain = null;
        string packHash = null;
        foreach (var region in MipReadbackLayout.Build(retainedPages, PageSize, MipCount, UploadFormat))
        {
            string source = _paths[region.Page];
            if (previousPage != region.Page)
            {
                var raw = new byte[PageFormats.ChainBytes(PageSize, MipCount, Format)];
                var header = AtlasPage.Read(source, raw);
                if (header.MipCount != MipCount || header.Width != PageSize || header.Height != PageSize || header.Format != Format)
                    throw new InvalidDataException("Readback source header changed since residency construction");
                chain = raw;
                if (Expanding) { chain = new byte[_chainBytes]; PixelExpand.Expand(raw, chain); }
                using var input = File.OpenRead(source);
                packHash = Convert.ToHexStringLower(SHA256.HashData(input));
                previousPage = region.Page;
            }
            var transferInfo = new SDL_GPUTransferBufferCreateInfo
            {
                usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD,
                size = (uint)region.Bytes
            };
            IntPtr transfer = SDL_CreateGPUTransferBuffer(_device, in transferInfo);
            if (transfer == IntPtr.Zero) _owner?.NotMade("mip download");
            if (transfer == IntPtr.Zero) throw new InvalidOperationException("Mip download allocation failed: " + SDL_GetError());
            int sourceOffset = PageFormats.ChainBytes(PageSize, region.Mip, Format);
            int sourceBytes = PageFormats.MipBytes(PageSize, region.Mip, Format);
            _mipDownloads.Add(new MipDownload
            {
                Buffer = transfer, Serial = Retire.Serial, Started = Stopwatch.GetTimestamp(), Region = region,
                Expected = chain.AsSpan(region.Offset, region.Bytes).ToArray(), Directory = directory,
                PackPath = source, PackHash = packHash, OldLayers = Layers, NewLayers = newLayers,
                SourceOffset = sourceOffset, SourceBytes = sourceBytes
            });
            var src = new SDL_GPUTextureRegion
            {
                texture = texture, mip_level = (uint)region.Mip, layer = (uint)region.Layer,
                w = (uint)region.Dimension, h = (uint)region.Dimension, d = 1
            };
            var dst = new SDL_GPUTextureTransferInfo
            {
                transfer_buffer = transfer, pixels_per_row = (uint)region.Dimension, rows_per_layer = (uint)region.Dimension
            };
            SDL_DownloadFromGPUTexture(copy, in src, in dst);
            File.AppendAllText(Path.Combine(directory, "requested.csv"),
                $"{region.Page},{region.Layer},{region.Mip},{region.Dimension},{region.Dimension},{region.Bytes},{sourceOffset},{sourceBytes},{(int)Format},{Expanding.ToString().ToLowerInvariant()},{Csv(Path.GetFullPath(source))},{packHash}\n");
        }
        Retire.Staged = true;
    }

    void PollMipReadback()
    {
        if (string.IsNullOrEmpty(MipOutput)) return;
        for (int i = _mipDownloads.Count - 1; i >= 0; i--)
        {
            var item = _mipDownloads[i];
            if (!Retire.IsRetired(item.Serial))
            {
                if (Stopwatch.GetElapsedTime(item.Started).TotalSeconds >= 30)
                    throw new TimeoutException("GPU mip readback fence did not retire within 30 seconds");
                continue;
            }
            var mapped = SDL_MapGPUTransferBuffer(_device, item.Buffer, false);
            if (mapped == IntPtr.Zero) throw new InvalidOperationException("GPU mip readback map failed: " + SDL_GetError());
            byte[] bytes;
            try { bytes = new ReadOnlySpan<byte>((void*)mapped, item.Region.Bytes).ToArray(); }
            finally { SDL_UnmapGPUTransferBuffer(_device, item.Buffer); }
            var r = item.Region;
            string stem = $"page-{r.Page}-layer-{r.Layer}-mip-{r.Mip}";
            string gpuFile = Path.Combine(item.Directory, stem + ".gpu.bin");
            string expectedFile = Path.Combine(item.Directory, stem + ".pack.bin");
            File.WriteAllBytes(gpuFile, bytes);
            File.WriteAllBytes(expectedFile, item.Expected);
            int differences = 0;
            for (int b = 0; b < bytes.Length; b++) if (bytes[b] != item.Expected[b]) differences++;
            File.AppendAllText(Path.Combine(item.Directory, "completed.csv"),
                $"{Stopwatch.GetTimestamp()},{item.Serial},{r.Page},{r.Layer},{r.Mip},{r.Dimension},{r.Dimension},{(int)UploadFormat},{r.Bytes},{differences},{Hash(bytes)},{item.PackHash},{Csv(gpuFile)},{Csv(expectedFile)}\n");
            SDL_ReleaseGPUTransferBuffer(_device, item.Buffer);
            _mipDownloads.RemoveAt(i);
            if (differences != 0) throw new InvalidDataException($"GPU growth copy mismatch: page {r.Page} mip {r.Mip}: {differences} bytes");
        }
    }

    void DisposeMipReadback()
    {
        try { PollMipReadback(); }
        finally
        {
            foreach (var item in _mipDownloads) SDL_ReleaseGPUTransferBuffer(_device, item.Buffer);
            _mipDownloads.Clear();
            ObserveDiagnosticRetirement("dispose-before-fence");
        }
    }
}
#endif
