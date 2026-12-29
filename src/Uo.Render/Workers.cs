namespace Uo.Render;

public abstract class Job
{
    public long EnqueuedAt, RunTicks; // Stopwatch ticks, for latency stats
    public abstract void Run();
}

/// <summary>Dedicated worker threads with a high-priority queue (texture pages) and a normal queue (regions, chunk bakes).
/// Completed jobs come back on a completion queue drained by the main thread. Queues are preallocated; no steady-state allocation.</summary>
public sealed class WorkerPool : IDisposable
{
    readonly Queue<Job> _high = new(1024), _normal = new(8192), _done = new(8192);
    readonly object _lock = new();
    readonly Thread[] _threads;
    volatile bool _stop;
    int _inFlight;
    int _running;

    public WorkerPool(int count)
    {
        _threads = new Thread[count];
        try
        {
            for (int i = 0; i < count; i++)
            {
                _threads[i] = new Thread(Loop) { IsBackground = true, Name = $"uo-worker-{i}" }; // normal priority: streaming latency is visible (pop-in) when starved
                _threads[i].Start();
            }
#if MUOC_DEVTOOLS
            Diagnostics.DevicePageFault.Workers("workers-created", _threads.Length);
#endif
        }
        catch { Dispose(); throw; }
    }

    /// <summary>asset_ready_wake: called on the worker after each job is on the completion queue (the host wakes its
    /// event-loop wait so the frame that uses the result is drawn). Null: nobody listens.</summary>
    public static Action? JobCompleted;

    public int InFlight => Volatile.Read(ref _inFlight);

    public void Enqueue(Job job, bool high)
    {
        lock (_lock)
        {
            job.EnqueuedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            (high ? _high : _normal).Enqueue(job);
            _inFlight++;
            Monitor.Pulse(_lock);
        }
    }

    public bool TryDequeueDone(out Job job)
    {
        lock (_done)
            return _done.TryDequeue(out job);
    }

    void Loop()
    {
        while (true)
        {
            Job job;
            lock (_lock)
            {
                while (_high.Count == 0 && _normal.Count == 0 && !_stop) Monitor.Wait(_lock);
                if (_stop) return;
                job = _high.Count > 0 ? _high.Dequeue() : _normal.Dequeue();
                _running++;
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { job.Run(); }
            catch (Exception e)
            {
                if (job is RegionJob region) region.Error = e.Message;
                else Console.Error.WriteLine($"worker: {job.GetType().Name} failed: {e.Message}");
            }
#if MUOC_DEVTOOLS
            if (job is PageJob page) Diagnostics.DevicePageFault.Completed(page);
#endif
            job.RunTicks = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            lock (_done) _done.Enqueue(job);
            lock (_lock) { _inFlight--; _running--; Monitor.PulseAll(_lock); }
            Volatile.Read(ref JobCompleted)?.Invoke();
        }
    }

    public void Dispose()
    {
#if MUOC_DEVTOOLS
        Diagnostics.DevicePageFault.Workers("workers-dispose-enter", _threads.Count(t => t != null && t.IsAlive));
#endif
        lock (_lock) { _stop = true; Monitor.PulseAll(_lock); }
        // Page jobs write mapped staging memory. A timed-out join cannot authorize releasing that memory.
        foreach (var t in _threads) if (t != null && (t.ThreadState & ThreadState.Unstarted) == 0) t.Join();
#if MUOC_DEVTOOLS
        Diagnostics.DevicePageFault.Workers("workers-dispose-complete", _threads.Count(t => t != null && t.IsAlive));
#endif
    }

    public void WaitIdle()
    {
        lock (_lock) while (_stop ? _running != 0 : _inFlight != 0) Monitor.Wait(_lock);
    }
}
