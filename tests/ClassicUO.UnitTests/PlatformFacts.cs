using System;
using Xunit;

namespace ClassicUO.UnitTests
{
    // Tests of one operating system's behaviour: skipped elsewhere with the reason in the results, not passed silently.
    internal static class PlatformSkip
    {
        public static string Unless(bool match, string platform) => match ? null : $"{platform} only";
    }

    public sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute() => Skip = PlatformSkip.Unless(OperatingSystem.IsWindows(), "Windows");
    }

    public sealed class WindowsTheoryAttribute : TheoryAttribute
    {
        public WindowsTheoryAttribute() => Skip = PlatformSkip.Unless(OperatingSystem.IsWindows(), "Windows");
    }

    public sealed class LinuxFactAttribute : FactAttribute
    {
        public LinuxFactAttribute() => Skip = PlatformSkip.Unless(OperatingSystem.IsLinux(), "Linux");
    }

    public sealed class MacFactAttribute : FactAttribute
    {
        public MacFactAttribute() => Skip = PlatformSkip.Unless(OperatingSystem.IsMacOS(), "macOS");
    }
}
