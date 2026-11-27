#if MUOC_DEVTOOLS
using System.Diagnostics;

namespace Uo.Render;

public sealed unsafe partial class PageResidency
{
    // Identity only: SDL owns this handle after the ordinary release call. Never release it again.
    IntPtr _diagnosticReleasedTexture;
    long _diagnosticReleasedSerial, _diagnosticReleasedBytes;
    int _diagnosticReleaseOwner;
    static readonly string RetirementDirectory = Environment.GetEnvironmentVariable("MUOC_GPU_RETIRE_GATE");

    void ObserveDiagnosticTextureRelease(IntPtr texture)
    {
        if (string.IsNullOrEmpty(RetirementDirectory) || Allowance == null) return;
        if (_diagnosticReleasedTexture != IntPtr.Zero) throw new InvalidOperationException("A released GPU array is still awaiting its fence");
        _diagnosticReleasedTexture = texture;
        _diagnosticReleasedSerial = _retiringSerial;
        _diagnosticReleasedBytes = VramBytes;
        _diagnosticReleaseOwner = Retire?.DiagnosticRetirementId ?? 0;
        WriteTextureRetirement("release-requested");
    }

    void ObserveDiagnosticTextureReleased()
    {
        if (_diagnosticReleasedTexture != IntPtr.Zero) WriteTextureRetirement("ordinary-released");
    }

    void ObserveDiagnosticRetirement(string status)
    {
        if (_diagnosticReleasedTexture == IntPtr.Zero) return;
        WriteTextureRetirement(status);
        _diagnosticReleasedTexture = IntPtr.Zero;
    }

    void WriteTextureRetirement(string status)
    {
        Directory.CreateDirectory(RetirementDirectory);
        string path = Path.Combine(RetirementDirectory, "resource-retirement.csv");
        if (!File.Exists(path)) File.WriteAllText(path, "timestamp_ticks,owner,serial,texture,bytes,status\n");
        File.AppendAllText(path, $"{Stopwatch.GetTimestamp()},{_diagnosticReleaseOwner},{_diagnosticReleasedSerial},{_diagnosticReleasedTexture.ToInt64()},{_diagnosticReleasedBytes},{status}\n");
    }
}
#endif
