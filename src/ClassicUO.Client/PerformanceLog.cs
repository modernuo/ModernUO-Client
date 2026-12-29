// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;

namespace ClassicUO
{
    // performance_log: once a minute a "[perf]" line with frame times, memory, collections and the Gpu world's pages, a line for
    // each very slow frame, and at the start the settings that differ from the defaults. For reports of public testers, so it is
    // in every build. Nothing that names a player, an account, a server or a folder is written. A frame only adds to counters.
    internal static class PerformanceLog
    {
        internal const int LINE_SECONDS = 60;
        internal const int SLOW_FRAME_MS = 100;
        private const int SLOW_LINES = 10; // each minute

        private static readonly FrameTimes _work = new FrameTimes();
        private static readonly FrameTimes _present = new FrameTimes();
        private static long _windowStart, _turnStart, _updateMax, _allocated;
        private static int _slowLines, _gen0, _gen1, _gen2;
        private static TimeSpan _pause, _cpu;

        public static bool On { get; private set; }

        public static void Start(Settings settings)
        {
            On = settings.PerformanceLog;

            if (!On)
            {
                return;
            }

            Log.Info($"[perf] on: client {CUOEnviroment.Version}, {Environment.ProcessorCount} logical processors, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 20} MB of memory");
            Log.Info($"[perf] settings that are not the defaults: {ChangedSettings(settings)}");
            Begin(Stopwatch.GetTimestamp());
        }

        /// <summary>The start of a turn of the frame loop, before its Update.</summary>
        public static void TurnStart()
        {
            if (On)
            {
                _turnStart = Stopwatch.GetTimestamp();
            }
        }

        public static void UpdateEnd()
        {
            if (On)
            {
                _updateMax = Math.Max(_updateMax, Stopwatch.GetTimestamp() - _turnStart);
            }
        }

        /// <param name="drawn">When the picture was ready to be presented.</param>
        /// <param name="windowWait">Ticks of the drawing that belong to the present.</param>
        public static void Presented(long drawn, long windowWait, Uo.Render.WorldRenderer gpu)
        {
            if (!On || _turnStart == 0)
            {
                return;
            }

            long now = Stopwatch.GetTimestamp();
            long work = Math.Max(0, drawn - _turnStart - windowWait);
            long present = now - drawn + windowWait;
            _work.Add(work);
            _present.Add(present);

            if (work + present >= SLOW_FRAME_MS * Stopwatch.Frequency / 1000 && _slowLines < SLOW_LINES)
            {
                _slowLines++;
                Log.Info($"[perf] slow frame: work {Ms(work):0.0} ms, present {Ms(present):0.0} ms");
            }

            if (now - _windowStart >= LINE_SECONDS * Stopwatch.Frequency)
            {
                Write(now, gpu);
                Begin(now);
            }
        }

        /// <summary>The rest of the last minute.</summary>
        public static void Stop(Uo.Render.WorldRenderer gpu)
        {
            if (On)
            {
                Write(Stopwatch.GetTimestamp(), gpu);
                On = false;
            }
        }

        private static void Begin(long now)
        {
            _work.Clear();
            _present.Clear();
            _windowStart = now;
            _updateMax = 0;
            _slowLines = 0;
            (_gen0, _gen1, _gen2) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            _pause = GC.GetTotalPauseDuration();
            _cpu = Cpu;
            _allocated = GC.GetTotalAllocatedBytes();
        }

        private static void Write(long now, Uo.Render.WorldRenderer gpu)
        {
            const double MB = 1024 * 1024;
            double seconds = Math.Max(0.001, (now - _windowStart) / (double) Stopwatch.Frequency);
            string pages = gpu == null ? "none" : $"art {gpu.Pages.ResidentCount}/{gpu.Pages.Layers}, creatures {gpu.AnimPages?.ResidentCount ?? 0}/{gpu.AnimPages?.Layers ?? 0}, " +
                $"{(gpu.Pages.VramBytes + (gpu.AnimPages?.VramBytes ?? 0)) / MB:0} MB, evicted {gpu.Pages.Evictions + (gpu.AnimPages?.Evictions ?? 0)}";

            Log.Info(
                $"[perf] {seconds:0} s, {_work.Count} frames; work ms {_work.Text()}; present ms {_present.Text()}; longest update {Ms(_updateMax):0.0} ms; " +
                $"cpu {(Cpu - _cpu).TotalSeconds * 100 / seconds:0} % of a core; memory {Environment.WorkingSet / MB:0} MB, managed {GC.GetTotalMemory(false) / MB:0} MB, " +
                $"allocated {(GC.GetTotalAllocatedBytes() - _allocated) / MB:0.0} MB; collections {GC.CollectionCount(0) - _gen0}/{GC.CollectionCount(1) - _gen1}/{GC.CollectionCount(2) - _gen2}, " +
                $"paused {(GC.GetTotalPauseDuration() - _pause).TotalMilliseconds:0.0} ms; gpu pages {pages}");
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static TimeSpan Cpu => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? Environment.CpuUsage.TotalTime : default;

        // Only switches, numbers and these texts: every other text can name a person, a server or a folder.
        private static readonly HashSet<string> _texts = ["graphics_backend", "world_renderer", "pack_signature"];
        private static readonly HashSet<string> _private = ["port", "lastservernum", "last_character_name", "last_server_name"];

        internal static string ChangedSettings(Settings settings)
        {
            using JsonDocument now = JsonSerializer.SerializeToDocument(settings, SettingsJsonContext.RealDefault.Settings);
            using JsonDocument defaults = JsonSerializer.SerializeToDocument(new Settings(), SettingsJsonContext.RealDefault.Settings);
            var changed = new List<string>();

            foreach (JsonProperty p in now.RootElement.EnumerateObject())
            {
                bool told = p.Value.ValueKind switch
                {
                    JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number => !_private.Contains(p.Name),
                    JsonValueKind.String => _texts.Contains(p.Name),
                    _ => false
                };

                if (told && !(defaults.RootElement.TryGetProperty(p.Name, out JsonElement old) && old.GetRawText() == p.Value.GetRawText()))
                {
                    changed.Add($"{p.Name}={p.Value.GetRawText()}");
                }
            }

            return changed.Count == 0 ? "none" : string.Join(", ", changed);
        }

        /// <summary>Times in steps of a quarter millisecond up to 128 ms; the longest is kept exactly.</summary>
        internal sealed class FrameTimes
        {
            private const int STEPS_PER_MS = 4;
            private readonly int[] _steps = new int[128 * STEPS_PER_MS + 1];
            private long _max;

            public int Count { get; private set; }

            public void Add(long ticks)
            {
                _steps[Math.Clamp(ticks * (1000 * STEPS_PER_MS) / Stopwatch.Frequency, 0, _steps.Length - 1)]++;
                _max = Math.Max(_max, ticks);
                Count++;
            }

            public void Clear()
            {
                Array.Clear(_steps);
                _max = 0;
                Count = 0;
            }

            /// <summary>The time that this share of the frames did not exceed, rounded up to a step.</summary>
            public double Percentile(double share)
            {
                long wanted = Math.Max(1, (long) Math.Ceiling(Count * share)), seen = 0;

                for (int i = 0; i < _steps.Length - 1; i++)
                {
                    seen += _steps[i];

                    if (seen >= wanted)
                    {
                        return Math.Min((i + 1) / (double) STEPS_PER_MS, Ms(_max));
                    }
                }

                return Ms(_max);
            }

            public string Text() => Count == 0 ? "none" : $"p50 {Percentile(0.5):0.00} p95 {Percentile(0.95):0.00} p99 {Percentile(0.99):0.00} max {Ms(_max):0.0}";
        }
    }
}
