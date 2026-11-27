#if MUOC_DEVTOOLS
using System.Diagnostics;
using System.Globalization;

namespace Uo.Render.Diagnostics;

/// <summary>A bounded fault at the page worker's actual read/decode boundary.</summary>
public sealed class PageFaultPlan
{
    readonly int _page, _limit, _stallMs;
    int _injections;
    readonly string _output, _armFile, _source;
    readonly object _log = new();

    PageFaultPlan(int page, int limit, int stallMs, string output, string armFile = null, string source = "art")
        => (_page, _limit, _stallMs, _output, _armFile, _source) = (page, limit, stallMs, output, armFile, source);

    public int Injections => Volatile.Read(ref _injections);
    internal static PageFaultPlan Observations(string output) => string.IsNullOrEmpty(output) ? null : new(-1, 0, 0, output);

    public static PageFaultPlan Parse(string value, string output = null, string armFile = null, string source = "art")
    {
        if (source is not ("art" or "anim")) throw new ArgumentException("MUOC_GPU_PAGE_FAULT_SOURCE must be art or anim");
        if (armFile != null && !Path.IsPathRooted(armFile)) throw new ArgumentException("MUOC_GPU_PAGE_FAULT_ARM_FILE must be an absolute file path");
        var v = value?.Split(':');
        if (v == null || v.Length < 3 || v[0] != "decode" && v[0] != "stall"
            || !int.TryParse(v[1], NumberStyles.None, CultureInfo.InvariantCulture, out int page)
            || !int.TryParse(v[2], NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            || page < 0 || count < 1 || count > 100)
            throw new ArgumentException("MUOC_GPU_PAGE_FAULT requires decode:page:count or stall:page:count:milliseconds");
        int ms = 0;
        if (v[0] == "decode" ? v.Length != 3 : v.Length != 4 || !int.TryParse(v[3], out ms) || ms < 1 || ms > 30000)
            throw new ArgumentException("Page fault stall must be bounded to 1..30000 ms");
        return new PageFaultPlan(page, count, ms, output, armFile, source);
    }

    public bool Enter(int page) => Enter(page, null, "art");

    public bool Enter(int page, string sourceFile, string source)
    {
        if (page != _page || source != _source || _armFile != null && !File.Exists(_armFile)) return false;
        int n;
        do
        {
            n = Volatile.Read(ref _injections);
            if (n >= _limit) return false;
        } while (Interlocked.CompareExchange(ref _injections, n + 1, n) != n);
        Log(page, n + 1, _stallMs == 0 ? "decode-failed" : "stall-enter", -1, source: source, sourceFile: sourceFile);
        if (_stallMs == 0) throw new InvalidDataException("MUOC_GPU_PAGE_FAULT forced page decode failure");
        Thread.Sleep(_stallMs);
        Log(page, n + 1, "stall-release", -1, source: source, sourceFile: sourceFile);
        return true;
    }

    internal void Workers(string status, int live) => Log(-1, Injections, status, live);
    internal void Completed(int page, bool ok, string sourceFile, string source)
        => Log(page, Injections, ok ? "worker-completed" : "worker-failed", -1, source: source, sourceFile: sourceFile);
    internal void Evicted(int page, int replacement, int layer, string sourceFile, string source)
        => Log(page, Injections, "lru-evicted", -1, replacement, layer, source: source, sourceFile: sourceFile);

    internal PageProcessObservation Construction(string status, int attempt)
        => string.IsNullOrEmpty(_output) ? PageProcessObservation.Capture() : Log(-1, Injections, status, -1, attempt: attempt);

    PageProcessObservation Log(int page, int injection, string status, int live, int replacement = -1, int layer = -1, int attempt = -1,
        string source = null, string sourceFile = null)
    {
        if (string.IsNullOrEmpty(_output)) return default;
        lock (_log)
        {
            string path = Path.GetFullPath(_output);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (!File.Exists(path)) File.WriteAllText(path, "timestamp_ticks,page,injection,status,stall_ms,thread,live_workers,process_threads,handle_count,replacement_page,layer,attempt,process_id,private_bytes,source,source_file\n");
            var sample = PageProcessObservation.Capture();
            if (attempt < 0) attempt = DevicePageFault.ConstructionAttempt;
            string actualPath = string.IsNullOrEmpty(sourceFile) ? "" : Path.GetFullPath(sourceFile);
            File.AppendAllText(path, $"{Stopwatch.GetTimestamp()},{page},{injection},{status},{_stallMs},{Environment.CurrentManagedThreadId},{live},{sample.Threads},{sample.Handles},{replacement},{layer},{attempt},{Environment.ProcessId},{sample.PrivateBytes},{source},\"{actualPath.Replace("\"", "\"\"")}\"\n");
            return sample;
        }
    }
}

internal readonly record struct PageProcessObservation(int Handles, int Threads, long PrivateBytes)
{
    internal static PageProcessObservation Capture()
    {
        using var process = Process.GetCurrentProcess();
        return new(process.HandleCount, process.Threads.Count, process.PrivateMemorySize64);
    }
}

internal static class DevicePageFault
{
    static readonly string Text = Environment.GetEnvironmentVariable("MUOC_GPU_PAGE_FAULT");
    static readonly string Output = Environment.GetEnvironmentVariable("MUOC_GPU_PAGE_FAULT_OUT");
    static readonly PageFaultPlan Plan = string.IsNullOrEmpty(Text) ? PageFaultPlan.Observations(Output) : PageFaultPlan.Parse(Text, Output,
        Environment.GetEnvironmentVariable("MUOC_GPU_PAGE_FAULT_ARM_FILE"), Environment.GetEnvironmentVariable("MUOC_GPU_PAGE_FAULT_SOURCE") ?? "art");
    internal static readonly ConstructionFaultPlan Construction = ParseConstructionFailures();
    internal static int ConstructionAttempt { get; private set; }
    static PageProcessObservation _constructionBefore;

    static ConstructionFaultPlan ParseConstructionFailures()
    {
        string text = Environment.GetEnvironmentVariable("MUOC_GPU_CONSTRUCTION_FAILS");
        return string.IsNullOrEmpty(text) ? null : ConstructionFaultPlan.Parse(text);
    }

    internal static void Enter(PageJob job) => Plan?.Enter(job.Page, job.Path, job.Owner?.DiagnosticPageSource(job.Page));
    internal static void Workers(string status, int live) => Plan?.Workers(status, live);
    internal static void Completed(PageJob job) => Plan?.Completed(job.Page, job.Ok, job.Path, job.Owner?.DiagnosticPageSource(job.Page));
    internal static void Evicted(PageResidency pages, int page, int replacement, int layer)
        => Plan?.Evicted(page, replacement, layer, pages.DiagnosticPagePath(page), pages.DiagnosticPageSource(page));
    internal static void ConstructionCheckpoint()
    {
        if (Construction?.Remaining > 0 && !Construction.WarmingUp)
        {
            Plan?.Workers("construction-injected", 0);
            Construction.Checkpoint();
        }
    }

    internal static void ConstructionBoundary(int attempt, bool before)
    {
        ConstructionAttempt = attempt;
        string prefix = attempt == 0 ? "construction-warmup" : "construction";
        if (before) _constructionBefore = Plan?.Construction(prefix + "-before", attempt) ?? PageProcessObservation.Capture();
        else
        {
            Plan?.Construction(prefix + "-after-immediate", attempt);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false, compacting: false);
            long since = Stopwatch.GetTimestamp();
            PageProcessObservation sample;
            do
            {
                sample = PageProcessObservation.Capture();
                if (sample.Handles <= _constructionBefore.Handles && sample.Threads <= _constructionBefore.Threads) break;
                int sleep = (int)Math.Min(10, 2000 - Stopwatch.GetElapsedTime(since).TotalMilliseconds);
                if (sleep <= 0) break;
                Thread.Sleep(sleep);
            } while (Stopwatch.GetElapsedTime(since).TotalMilliseconds < 2000);
            sample = Plan?.Construction(prefix + "-after", attempt) ?? PageProcessObservation.Capture();
            ConstructionAttempt = 0;
            if (attempt != 0 && (sample.Handles > _constructionBefore.Handles || sample.Threads > _constructionBefore.Threads))
                throw new InvalidOperationException($"Constructor rollback leaked handles or threads: {_constructionBefore.Handles}/{_constructionBefore.Threads} -> {sample.Handles}/{sample.Threads}");
        }
    }
}
#endif
