// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading;
using ClassicUO.Graphics.Fna;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>Real graphics devices run without other test classes beside them; leave them out with
    /// <c>--filter Category!=GpuDevice</c>.</summary>
    [CollectionDefinition(nameof(GpuDeviceCollection), DisableParallelization = true)]
    public sealed class GpuDeviceCollection { }

    /// <summary>Skipped with a reason where no device can be made.</summary>
    internal sealed class DeviceFactAttribute : FactAttribute
    {
        private static readonly Lazy<string> _reason = new(Reason);

        /// <summary>Null where a device can be made.</summary>
        internal static string SkipReason => _reason.Value;

        public DeviceFactAttribute() => Skip = SkipReason;

        // asked beforehand: outside Windows, an error that FNA throws through FNA3D ends the process
        private static string Reason()
        {
            if (OperatingSystem.IsMacOS())
            {
                return "macOS makes windows on the main thread only, which the test host keeps";
            }

            if (!FnaLibraries.TryLoadFna3d(out _))
            {
                return "the FNA3D native library is not next to the tests";
            }

            if (OperatingSystem.IsWindows())
            {
                return FnaHost.FallbackDriver() == "D3D11" ? null : "no graphics driver that FNA3D can use";
            }

            return FnaHost.ProbeSdlGpu(out string reason) ? null : $"no display or no graphics driver: {reason}";
        }
    }

    internal sealed class DeviceTheoryAttribute : TheoryAttribute
    {
        public DeviceTheoryAttribute() => Skip = DeviceFactAttribute.SkipReason;
    }

    /// <summary>The thread of the tests with a real device.</summary>
    internal static class GpuDevice
    {
        // SDL wants its windows used on the thread that made them; the first one is also SDL's own
        private static readonly Lazy<BlockingCollection<Action>> _windowThread = new(() =>
        {
            var work = new BlockingCollection<Action>();
            new Thread(() =>
            {
                foreach (Action action in work.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = "test windows" }.Start();

            return work;
        });

        // far above the slowest run seen (under 4 minutes, in the graphics driver): only a stuck thread takes longer
        private static readonly TimeSpan _limit = TimeSpan.FromMinutes(6);
        private static volatile bool _stuck;

        public static void OnWindowThread(Action test)
        {
            Assert.False(_stuck, "the window thread is still stuck in an earlier device test");
            ExceptionDispatchInfo failure = null;
            var done = new ManualResetEventSlim(); // not disposed: a stuck test may still set it
            _windowThread.Value.Add(() =>
            {
                try { test(); }
                catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
                finally { done.Set(); }
            });
            _stuck = !done.Wait(_limit);
            Assert.False(_stuck, $"the device test did not end within {_limit.TotalMinutes} minutes: stuck in SDL, FNA3D or the graphics driver?");
            failure?.Throw();
        }
    }
}
