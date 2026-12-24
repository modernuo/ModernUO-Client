// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics;
using System.Threading;
using ClassicUO.Loop;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Loop
{
    // Dispose while other threads call Wake, on this platform's waiter (macOS: the kqueue, which owns the guard; its waiter
    // needs a window). Smoke only: a wake on a just-closed handle fails silently, so a pass does not prove the ordering.
    [Collection(nameof(LoopWaiterDisposeCollection))]
    public class LoopWaiterDisposeTests
    {
        [CollectionDefinition(nameof(LoopWaiterDisposeCollection), DisableParallelization = true)]
        public sealed class LoopWaiterDisposeCollection
        {
        }

        private static (Action Wake, IDisposable Owner) Create()
        {
            if (OperatingSystem.IsWindows())
            {
                var win = new Win32LoopWaiter();

                return (win.Wake, win);
            }

            if (OperatingSystem.IsLinux())
            {
                var linux = new LinuxEpollLoopWaiter(0, sdl: false);

                return (linux.Wake, linux);
            }

            var kq = new MacKqueue();

            return (kq.Wake, kq);
        }

        [Fact]
        public void Dispose_While_Other_Threads_Wake()
        {
            Action wake = null;
            bool stop = false;
            Exception failure = null;
            var threads = new Thread[4];

            for (int i = 0; i < threads.Length; i++)
            {
                threads[i] = new Thread(() =>
                {
                    try
                    {
                        while (!Volatile.Read(ref stop))
                        {
                            Volatile.Read(ref wake)?.Invoke();
                        }
                    }
                    catch (Exception e)
                    {
                        Volatile.Write(ref failure, e);
                    }
                });
                threads[i].Start();
            }

            try
            {
                var sw = Stopwatch.StartNew();

                for (int i = 0; i < 500 && sw.ElapsedMilliseconds < 2000; i++)
                {
                    var (next, owner) = Create();
                    Volatile.Write(ref wake, next);
                    Thread.SpinWait(2000);
                    owner.Dispose();
                    next(); // after Dispose: a no-op
                }
            }
            finally
            {
                Volatile.Write(ref stop, true);

                foreach (Thread t in threads)
                {
                    t.Join();
                }
            }

            failure.Should().BeNull();
        }
    }
}
