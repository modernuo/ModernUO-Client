#if MUOC_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace MUOC.DevTools;

// File handshakes yield the render/driver step; gameplay updates continue while the coordinator inspects the pause.
internal sealed class DevicePauseGate
{
    private readonly string _directory;
    private readonly HashSet<string> _selected;
    private readonly Dictionary<string, (int Sequence, long Since, bool Active)> _stages = new(StringComparer.Ordinal);
    private readonly int _timeoutMs;

    internal DevicePauseGate(string directory, string selected, int timeoutMs)
    {
        if (timeoutMs is < 1 or > 30000) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
        _selected = new HashSet<string>((selected ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);
        foreach (string stage in _selected)
            foreach (char ch in stage)
                if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')) throw new ArgumentException("Unsafe device pause stage");
        if (_selected.Count != 0 && string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Device pauses require MUOC_DEVICE_CONTROL_DIR");
        _directory = directory;
        _timeoutMs = timeoutMs;
    }

    internal int Cancel(string stage, long nowMs, string reason)
    {
        if (!_stages.TryGetValue(stage, out var state) || !state.Active) return 0;
        _stages[stage] = (state.Sequence, state.Since, false);
        string prefix = Path.Combine(_directory, $"{stage}.{state.Sequence}");
        File.WriteAllText(prefix + ".cancelled", reason);
        File.WriteAllText(prefix + ".done-ticks", Stopwatch.GetTimestamp().ToString(CultureInfo.InvariantCulture));
        File.WriteAllText(prefix + ".done", nowMs.ToString(CultureInfo.InvariantCulture));
        return state.Sequence;
    }

    internal bool Poll(string stage, long nowMs)
    {
        if (!_selected.Contains(stage)) return true;
        _stages.TryGetValue(stage, out var state);
        if (!state.Active)
        {
            state = (state.Sequence + 1, nowMs, true);
            _stages[stage] = state;
            Directory.CreateDirectory(_directory);
            string ready = Path.Combine(_directory, $"{stage}.{state.Sequence}.ready");
            // A reused directory must not turn an earlier release into an admission.
            if (File.Exists(ready) || File.Exists(Path.Combine(_directory, $"{stage}.{state.Sequence}.release")))
                throw new InvalidOperationException("Stale device control directory");
            File.WriteAllText(ready + ".tmp", $"{Environment.ProcessId},{nowMs.ToString(CultureInfo.InvariantCulture)},{Stopwatch.GetTimestamp()},{Stopwatch.Frequency}");
            File.Move(ready + ".tmp", ready);
        }
        string prefix = Path.Combine(_directory, $"{stage}.{state.Sequence}");
        if (nowMs - state.Since >= _timeoutMs)
        {
            File.WriteAllText(prefix + ".timeout", "deadline");
            throw new TimeoutException($"Device pause {stage} exceeded {_timeoutMs} ms");
        }
        if (!File.Exists(prefix + ".release")) return false;
        _stages[stage] = (state.Sequence, state.Since, false);
        File.WriteAllText(prefix + ".done", nowMs.ToString(CultureInfo.InvariantCulture));
        File.WriteAllText(prefix + ".done-ticks", Stopwatch.GetTimestamp().ToString(CultureInfo.InvariantCulture));
        return true;
    }
}

internal static class DeviceAdapterControl
{
    private static readonly string PauseStages = Environment.GetEnvironmentVariable("MUOC_DEVICE_PAUSE");
    private static readonly DevicePauseGate Gate = string.IsNullOrWhiteSpace(PauseStages) ? null : new(
        Environment.GetEnvironmentVariable("MUOC_DEVICE_CONTROL_DIR"),
        PauseStages,
        int.TryParse(Environment.GetEnvironmentVariable("MUOC_DEVICE_PAUSE_TIMEOUT_MS"), out int ms) ? ms : 10000);
    internal static readonly bool NoPrevious = Environment.GetEnvironmentVariable("MUOC_DEVICE_NO_PREVIOUS") == "1";
    internal static readonly bool Incomplete = Environment.GetEnvironmentVariable("MUOC_DEVICE_INCOMPLETE") == "1";
    internal static bool Poll(string stage) => Gate?.Poll(stage, (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency))) ?? true;
    internal static void Cancel(string stage, string reason)
    {
        int sequence = Gate?.Cancel(stage, (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency)), reason) ?? 0;
        if (sequence != 0) Event(stage + "-cancelled", sequence);
    }
    private static readonly string EventsPath = Environment.GetEnvironmentVariable("MUOC_DEVICE_EVENTS");
    private static StreamWriter _events;
    internal static void Event(string name, long count = 0, long value = 0)
    {
        if (string.IsNullOrWhiteSpace(EventsPath)) return;
        if (_events == null)
        {
            string path = Path.GetFullPath(EventsPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            _events = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            _events.WriteLine("monotonic_ticks,event,count,value");
        }
        _events.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Stopwatch.GetTimestamp()},{name},{count},{value}"));
        _events.Flush();
    }
}
#endif
