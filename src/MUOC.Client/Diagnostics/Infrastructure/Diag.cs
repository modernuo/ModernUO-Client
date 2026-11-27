#if MUOC_DEVTOOLS
// Shared mismatch logging for contained checkers; each caller owns its switch/env control.
// Lifetime: LONG-LIVED infrastructure; no per-frame state or release stub.
using System.Diagnostics;
using MUOC.Utility.Logging;

namespace MUOC.DevTools;

internal static class Diag
{
    [Conditional("MUOC_DEVTOOLS")]
    public static void Report(string checker, string detail)
    {
        Log.Warn($"[{checker}] {detail}");
    }
}
#endif
