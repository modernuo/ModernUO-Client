#if CUO_DEVTOOLS
using System.Diagnostics;
using static SDL3.SDL;

namespace Uo.Render;

public sealed unsafe partial class PageResidency
{
    IntPtr _diagnosticRetainedTexture;
    long _diagnosticRetainedSerial, _diagnosticRetainedBytes;

    bool RetainDiagnosticTexture(IntPtr texture)
    {
        string directory = Environment.GetEnvironmentVariable("CUO_GPU_RETIRE_GATE");
        if (string.IsNullOrEmpty(directory) || Allowance == null) return false;
        if (_diagnosticRetainedTexture != IntPtr.Zero) throw new InvalidOperationException("An old GPU array is already retained");
        _diagnosticRetainedTexture = texture;
        _diagnosticRetainedSerial = _retiringSerial;
        _diagnosticRetainedBytes = VramBytes;
        WriteTextureRetirement(directory, "retained");
        return true;
    }

    void ReleaseDiagnosticRetainedTexture(string status)
    {
        if (_diagnosticRetainedTexture == IntPtr.Zero) return;
        SDL_ReleaseGPUTexture(_device, _diagnosticRetainedTexture);
        string directory = Environment.GetEnvironmentVariable("CUO_GPU_RETIRE_GATE");
        if (!string.IsNullOrEmpty(directory)) WriteTextureRetirement(directory, status);
        _diagnosticRetainedTexture = IntPtr.Zero;
    }

    void WriteTextureRetirement(string directory, string status)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "resource-retirement.csv");
        if (!File.Exists(path)) File.WriteAllText(path, "timestamp_ticks,serial,texture,bytes,status\n");
        File.AppendAllText(path, $"{Stopwatch.GetTimestamp()},{_diagnosticRetainedSerial},{_diagnosticRetainedTexture.ToInt64()},{_diagnosticRetainedBytes},{status}\n");
    }
}
#endif
