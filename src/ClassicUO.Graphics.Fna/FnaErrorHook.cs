// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics.Fna;

/// <summary>What an FNA3D error-callback message means for the device (FnaErrorHook).</summary>
internal enum FnaErrorKind
{
    /// <summary>Any other error: FNA's own callback logs it and throws, as before.</summary>
    Other,

    /// <summary>A lost device reported by a call that returns cleanly after logging: the session can survive it.</summary>
    DeviceLostSurvivable,

    /// <summary>A lost device reported where FNA3D goes on to use the failed result (SDL_GPU's stall paths wait on the
    /// NULL fence of the failed submit, which SDL's Vulkan and D3D12 backends dereference): returning would crash natively,
    /// so it keeps FNA's callback and the client's save-and-exit (GpuDeviceLost.OnFnaError).</summary>
    DeviceLostFatal
}

/// <summary>
/// The client's FNA3D error callback, installed over FNA's (FNALoggerEXT throws from the native callback, which NativeAOT
/// turns into a fail-fast). A lost device reported by a call that returns cleanly is handed to the client's survive path
/// (block E) instead of throwing; every other message goes to FNA's callback unchanged. Info and warn stay FNA's.
/// </summary>
internal static unsafe partial class FnaErrorHook
{
    // FNA's callbacks; FNALoggerEXT keeps their delegates in static fields for the process lifetime
    static IntPtr _fnaInfo, _fnaWarn, _fnaError;
    static Action<string> _onDeviceLost;

    [LibraryImport("FNA3D", EntryPoint = "FNA3D_HookLogFunctions")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void Hook(IntPtr info, IntPtr warn, IntPtr error);

    internal static bool Installed => _onDeviceLost != null;

    internal static IntPtr Info { get { LoadFna(); return _fnaInfo; } }

    internal static IntPtr Warn { get { LoadFna(); return _fnaWarn; } }

    /// <summary>The error callback FNA3D should have outside a scoped hook (FnaResourceAllocation restores it).</summary>
    internal static IntPtr Error
    {
        get
        {
            LoadFna();
            return Installed ? (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&OnError : _fnaError;
        }
    }

    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicFields, typeof(FNALoggerEXT))]
    private static void LoadFna()
    {
        if (_fnaError != IntPtr.Zero)
        {
            return;
        }

        static IntPtr Callback(string name) => Marshal.GetFunctionPointerForDelegate((Delegate)typeof(FNALoggerEXT)
            .GetField(name, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null));

        _fnaInfo = Callback("LogInfoFunc");
        _fnaWarn = Callback("LogWarnFunc");
        _fnaError = Callback("LogErrorFunc");
    }

    /// <summary>
    /// Installs the hook. Call after FNA hooked its own callbacks (FNAPlatform's static constructor, which runs when the Game
    /// is constructed), so FNA does not overwrite it. <paramref name="onDeviceLost"/> runs on the thread of the failing FNA3D
    /// call, inside the native callback: it may only record the loss.
    /// </summary>
    internal static void Install(Action<string> onDeviceLost)
    {
        LoadFna();
        _onDeviceLost = onDeviceLost;
        Hook(_fnaInfo, _fnaWarn, Error);
    }

    [ThreadStatic] private static string _collected;

    /// <summary>A call into FNA3D that returns cleanly after an error: instead of a throw from the native callback, the error
    /// comes back.</summary>
    /// <param name="error">The first; null without one.</param>
    internal static T Collect<T>(Func<T> call, out string error)
    {
        LoadFna();
        _collected = null;
        Hook(_fnaInfo, _fnaWarn, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&OnCollect);

        try
        {
            T result = call();
            error = _collected;

            return result;
        }
        finally
        {
            Hook(_fnaInfo, _fnaWarn, Error);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCollect(IntPtr raw) => _collected ??= Marshal.PtrToStringUTF8(raw) ?? "";

    /// <summary>Tests only: FNA's callbacks again.</summary>
    internal static void UninstallForTests()
    {
        LoadFna();
        _onDeviceLost = null;
        Hook(_fnaInfo, _fnaWarn, _fnaError);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnError(IntPtr raw) => Dispatch(raw, Marshal.PtrToStringUTF8(raw) ?? "");

    /// <summary>The error callback's decision; FnaResourceAllocation calls it for errors it does not capture.</summary>
    internal static void Dispatch(IntPtr raw, string message)
    {
        Action<string> onDeviceLost = _onDeviceLost;

        if (onDeviceLost != null && Classify(message) == FnaErrorKind.DeviceLostSurvivable)
        {
            onDeviceLost(message);

            return;
        }

        LoadFna();
        ((delegate* unmanaged[Cdecl]<IntPtr, void>)_fnaError)(raw);
    }

    // D3D11_INTERNAL_LogError (FNA3D_Driver_D3D11.c) formats "<msg>! Error Code: <system text> (0x%08X)" or
    // "<msg>! Error Code: 0x%08X", with a DXGI_ERROR_DEVICE_REMOVED result replaced by GetDeviceRemovedReason.
    // Only the context Maps: each returns right after logging (ERROR_CHECK_UNLOCK_RETURN) without touching the mapping.
    private static readonly string[] _d3d11Survivable =
    [
        "Could not map backbuffer vertex buffer for writing! Error Code: ",
        "Could not map Texture2D for reading! Error Code: ",
        "Could not map TextureCube for reading! Error Code: ",
        "Could not map vertex buffer for writing! Error Code: ",
        "Could not map vertex buffer for reading! Error Code: ",
        "Could not map index buffer for writing! Error Code: ",
        "Could not map index buffer for reading! Error Code: "
    ];

    // DXGI_ERROR_DEVICE_REMOVED, _DEVICE_HUNG, _DEVICE_RESET, _DRIVER_INTERNAL_ERROR, as D3D11_INTERNAL_LogError prints them
    private static readonly string[] _dxgiDeviceLostCodes = ["0x887A0005", "0x887A0006", "0x887A0007", "0x887A0020"];

    // FNA3D_Driver_SDL.c SDLGPU_INTERNAL_FlushUploadCommandsAndAcquireFence; the rest is SDL_GetError
    internal const string SdlGpuSubmitFailed = "SDL_SubmitGPUCommandBufferAndAcquireFence failed: ";

    internal static FnaErrorKind Classify(string message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return FnaErrorKind.Other;
        }

        if (message.StartsWith(SdlGpuSubmitFailed, StringComparison.Ordinal))
        {
            return SdlDeviceLost(message.AsSpan(SdlGpuSubmitFailed.Length)) ? FnaErrorKind.DeviceLostFatal : FnaErrorKind.Other;
        }

        foreach (string prefix in _d3d11Survivable)
        {
            if (message.StartsWith(prefix, StringComparison.Ordinal))
            {
                return EndsWithDxgiDeviceLost(message) ? FnaErrorKind.DeviceLostSurvivable : FnaErrorKind.Other;
            }
        }

        return FnaErrorKind.Other;
    }

    private static bool EndsWithDxgiDeviceLost(string message)
    {
        ReadOnlySpan<char> tail = message.AsSpan();

        if (tail.EndsWith(")", StringComparison.Ordinal))
        {
            tail = tail[..^1];
        }

        foreach (string code in _dxgiDeviceLostCodes)
        {
            if (tail.EndsWith(code, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // SDL's texts: Vulkan "vkQueueSubmit VK_ERROR_DEVICE_LOST" (CHECK_VULKAN_ERROR_AND_RETURN), D3D12
    // "Failed to enqueue fence signal!! Error Code: <system text> (0x887A0005)" (D3D12_INTERNAL_SetError)
    private static bool SdlDeviceLost(ReadOnlySpan<char> sdlError)
    {
        if (sdlError.Contains("VK_ERROR_DEVICE_LOST", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (string code in _dxgiDeviceLostCodes)
        {
            if (sdlError.Contains(code, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
