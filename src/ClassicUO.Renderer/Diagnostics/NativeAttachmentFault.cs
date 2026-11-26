#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Diagnostics;

public readonly record struct NativeAttachmentPlan(int Kind, int Count, bool DeviceLost)
{
    public static NativeAttachmentPlan Parse(string text)
    {
        var v = text?.Split(':');
        if (v == null || v.Length < 2 || v.Length > 3 || !int.TryParse(v[1], out int count)
            || count < 1 || count > 2 || v.Length == 3 && v[2] != "device-lost")
            throw new ArgumentException("CUO_NATIVE_ATTACHMENT_FAULT requires color|depth|msaa:1|2[:device-lost]");
        int kind = v[0] switch { "color" => 1, "depth" => 2, "msaa" => 3, _ => 0 };
        if (kind == 0) throw new ArgumentException("Unknown native attachment fault");
        return new(kind, count, v.Length == 3);
    }
}

internal static unsafe partial class NativeAttachmentFault
{
    static readonly string Configuration = Environment.GetEnvironmentVariable("CUO_NATIVE_ATTACHMENT_FAULT");
    static readonly string Output = Environment.GetEnvironmentVariable("CUO_NATIVE_ATTACHMENT_OUT");
    static readonly NativeAttachmentPlan Plan = string.IsNullOrEmpty(Configuration) ? default : NativeAttachmentPlan.Parse(Configuration);
    static int _attempt, _activeKind;

    [LibraryImport("FNA3D", EntryPoint = "FNA3D_CuoDevtoolsAllocationFaultEXT")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial uint Control(int kind);

    internal static Scope BeginAttempt()
    {
        if (Plan.Kind == 0 || _attempt >= Plan.Count) return default;
        if (_activeKind != 0) throw new InvalidOperationException("Nested native fault attempt");
        uint before;
        try { before = Control(0); }
        catch (EntryPointNotFoundException ex)
        {
            throw new NotSupportedException("Native attachment injection requires the diagnostic FNA3D artifact (device-allocation-fault.patch, CUO_DEVTOOLS=1)", ex);
        }
        _activeKind = Plan.Kind;
        int attempt = ++_attempt;
        Write(attempt, "armed", before, false);
        Control(Plan.DeviceLost ? -Plan.Kind : Plan.Kind);
        return new Scope(attempt, before, FnaResourceAllocation.RestorationCount);
    }

    internal static void Parameters(ref DepthFormat depth, ref int samples)
    {
        if (_activeKind == 2) depth = DepthFormat.Depth24Stencil8;
        if (_activeKind == 3) samples = 4;
    }

    static void Write(int attempt, string status, uint count, bool restored)
    {
        if (string.IsNullOrEmpty(Output)) return;
        string path = Path.GetFullPath(Output);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (!File.Exists(path)) File.WriteAllText(path, "timestamp_ticks,kind,attempt,status,native_injections,callback_restored,device_lost\n");
        File.AppendAllText(path, $"{Stopwatch.GetTimestamp()},{Plan.Kind},{attempt},{status},{count},{restored.ToString().ToLowerInvariant()},{Plan.DeviceLost.ToString().ToLowerInvariant()}\n");
    }

    internal readonly struct Scope(int attempt, uint before, long restorations) : IDisposable
    {
        public void Dispose()
        {
            if (attempt == 0) return;
            uint after = Control(0);
            _activeKind = 0;
            bool restored = !FnaResourceAllocation.IsActive && FnaResourceAllocation.RestorationCount > restorations;
            Write(attempt, after == before + 1 && restored ? "injected" : "invalid", after, restored);
            if (after != before + 1 || !restored)
                throw new InvalidOperationException("Native attachment fault was not consumed once with its original FNA callback restored");
        }
    }
}
#endif
