using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer;

/// <summary>Turns only native target-allocation errors into return values; FNA's callback must not throw through NativeAOT.</summary>
internal static unsafe partial class FnaResourceAllocation
{
    static IntPtr _info, _warn, _error;
    [ThreadStatic] static bool _active;
    internal static string Error { get; private set; }
#if CUO_DEVTOOLS
    static readonly bool ObserveRestoration = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CUO_NATIVE_ATTACHMENT_FAULT"));
    internal static bool IsActive => _active;
    internal static long RestorationCount { get; private set; }
#endif

    [LibraryImport("FNA3D", EntryPoint = "FNA3D_HookLogFunctions")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void Hook(IntPtr info, IntPtr warn, IntPtr error);
    [LibraryImport("SDL3", EntryPoint = "SDL_GetError")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr SdlError();

    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicFields, typeof(FNALoggerEXT))]
    internal static Scope Begin()
    {
        if (_active) throw new InvalidOperationException("nested native allocation scope");
        if (_error == IntPtr.Zero)
        {
            static IntPtr Callback(string name) => Marshal.GetFunctionPointerForDelegate((Delegate)typeof(FNALoggerEXT)
                .GetField(name, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null));
            _info = Callback("LogInfoFunc"); _warn = Callback("LogWarnFunc"); _error = Callback("LogErrorFunc");
        }
        Error = null;
        Hook(_info, _warn, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&CaptureError);
        _active = true;
        return new Scope();
    }

    internal readonly struct Scope : IDisposable
    {
        public void Dispose()
        {
            _active = false;
            Hook(_info, _warn, _error);
#if CUO_DEVTOOLS
            if (ObserveRestoration) RestorationCount++;
#endif
        }
    }

    internal static bool CanCapture(string message, string sdlError)
    {
        // DXGI device removed/hung/reset and driver-internal error keep fatal handling.
        if (DeviceLost(message) || DeviceLost(sdlError)) return false;
        return message is "Failed to create texture!" or "Failed to recreate color buffer texture!" or "Failed to create depth stencil buffer!" ||
            message.Contains("8007000E", StringComparison.OrdinalIgnoreCase) && (
            message.StartsWith("Texture2D creation failed!", StringComparison.Ordinal) ||
            message.StartsWith("Texture2D shader view creation failed!", StringComparison.Ordinal) ||
            message.StartsWith("Texture2D render target creation failed!", StringComparison.Ordinal) ||
            message.StartsWith("Depth-stencil renderbuffer creation failed!", StringComparison.Ordinal) ||
            message.StartsWith("Depth-stencil renderbuffer RT view creation failed!", StringComparison.Ordinal));
    }

    private static bool DeviceLost(string value) =>
        value.Contains("DEVICE_LOST", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("DEVICE_REMOVED", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("DEVICE_HUNG", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("DEVICE_RESET", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("887A0005", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("887A0006", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("887A0007", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("887A0020", StringComparison.OrdinalIgnoreCase);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void CaptureError(IntPtr raw)
    {
        string message = Marshal.PtrToStringUTF8(raw) ?? "";
        if (_active && CanCapture(message, Marshal.PtrToStringUTF8(SdlError()) ?? ""))
        {
            Error = message;
            return;
        }
        // Preserve FNA's original callback, including the client's fatal device-loss handling, for every other error.
        ((delegate* unmanaged[Cdecl]<IntPtr, void>)_error)(raw);
    }
}
