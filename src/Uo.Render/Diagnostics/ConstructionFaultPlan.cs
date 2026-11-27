#if MUOC_DEVTOOLS
using System.Globalization;

namespace Uo.Render.Diagnostics;

/// <summary>Warms construction/disposal, then exercises each injected failure before returning the normal construction.</summary>
public sealed class ConstructionFaultPlan
{
    readonly int _count;
    int _consumed;
    internal bool WarmingUp { get; private set; }

    ConstructionFaultPlan(int count) => _count = count;
    public int Remaining => _count - Volatile.Read(ref _consumed);

    public static ConstructionFaultPlan Parse(string text)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 1 || count > 10)
            throw new ArgumentException("MUOC_GPU_CONSTRUCTION_FAILS must be 1..10");
        return new(count);
    }

    public bool TryConsume(out int attempt)
    {
        int consumed;
        do
        {
            consumed = Volatile.Read(ref _consumed);
            if (consumed >= _count) { attempt = 0; return false; }
        } while (Interlocked.CompareExchange(ref _consumed, consumed + 1, consumed) != consumed);
        attempt = consumed + 1;
        return true;
    }

    public void Checkpoint()
    {
        if (WarmingUp) return;
        if (TryConsume(out int attempt)) throw new InjectedFailure(this, attempt);
    }

    public T Exercise<T>(Func<T> create, Action<int, bool> observe) where T : IDisposable
    {
        int remaining = Remaining;
        if (remaining > 0)
        {
            // The borrowed device and runtime can retain first-use handles after all world resources are released.
            // Warm the same construction and teardown before measuring any of the configured failed attempts.
            observe(0, true);
            WarmingUp = true;
            try { using T warm = create(); }
            finally { WarmingUp = false; }
            observe(0, false);
        }
        for (int i = 0; i < remaining; i++)
        {
            int expected = _count - Remaining + 1;
            observe(expected, true);
            try
            {
                using T unexpected = create();
                throw new InvalidOperationException("Injected constructor checkpoint was not reached");
            }
            catch (InjectedFailure failure) when (ReferenceEquals(failure.Plan, this) && failure.Attempt == expected)
            {
                observe(expected, false);
            }
        }
        return create();
    }

    sealed class InjectedFailure(ConstructionFaultPlan plan, int attempt)
        : InvalidOperationException("MUOC_GPU_CONSTRUCTION_FAILS after native page allocations")
    {
        internal readonly ConstructionFaultPlan Plan = plan;
        internal readonly int Attempt = attempt;
    }
}
#endif
