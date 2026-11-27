#if MUOC_DEVTOOLS
using System.Diagnostics;

namespace Uo.Render.Diagnostics;

/// <summary>Holds accounting after a real fence signals, until an external correctness driver releases it.</summary>
public sealed class RetirementFenceGate
{
    static int _nextId;
    readonly string _directory;
    readonly int _id = Interlocked.Increment(ref _nextId);
    long _serial, _bytes, _started;
    public int Id => _id;

    public RetirementFenceGate(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("A retirement gate needs a directory");
        _directory = Path.GetFullPath(directory);
    }

    public void Arm(long serial, long bytes)
    {
        if (_serial != 0) throw new InvalidOperationException("A GPU retirement gate is already armed");
        if (serial <= 0 || bytes <= 0) throw new ArgumentOutOfRangeException(nameof(serial));
        _serial = serial;
        _bytes = bytes;
        _started = 0;
    }

    // The caller must query the actual GPU fence first. This delays retirement, never authorizes it.
    public bool ShouldHold(long serial)
    {
        if (_serial == 0 || serial < _serial) return false;
        Directory.CreateDirectory(_directory);
        string stem = Path.Combine(_directory, $"retire-{_id}-{_serial}");
        if (_started == 0)
        {
            _started = Stopwatch.GetTimestamp();
            File.WriteAllText(stem + ".held.tmp", $"timestamp_ticks={_started}\nserial={_serial}\nbytes={_bytes}\nowner={_id}\nactual_signal=true\n");
            File.Move(stem + ".held.tmp", stem + ".held");
        }
        if (File.Exists(stem + ".release"))
        {
            File.WriteAllText(stem + ".retired", $"timestamp_ticks={Stopwatch.GetTimestamp()}\nserial={_serial}\nbytes={_bytes}\nowner={_id}\nactual_signal=true\n");
            _serial = 0;
            return false;
        }
        if (Stopwatch.GetElapsedTime(_started).TotalSeconds >= 10)
            throw new TimeoutException("GPU retirement gate was not released within 10 seconds of the actual fence signal");
        return true;
    }
}
#endif
