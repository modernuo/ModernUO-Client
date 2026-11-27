using System.Buffers.Binary;

namespace Uo.Converter;

/// <summary>Bounds metadata install probes and raw directions before the legacy importer allocates frame pixels.</summary>
public static class RenderPoseDecodeBudget
{
    [ThreadStatic] private static Limits? _current;
    private const long MaxBytes = 64L * 1024 * 1024;
    private sealed class Limits(RenderPoseReadBudget budget)
    {
        public readonly RenderPoseReadBudget Budget = budget;
        public long Pixels;
        public int Body, Action, Direction;
    }
    private sealed class Scope : IDisposable
    {
        private readonly Limits? _previous = _current;
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private bool _disposed;
        public Scope(RenderPoseReadBudget budget) => _current = new(budget);
        public void Dispose()
        {
            if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("metadata decode scope changed thread");
            if (_disposed) return;
            _current = _previous; _disposed = true;
        }
    }
    public static IDisposable Enter(RenderPoseReadBudget budget)
    {
        budget.Check(0, 0);
        return new Scope(budget);
    }
    private static void Refuse(string reason)
    {
        var l = _current!;
        // This is intentionally not InvalidDataException: ReadFrames treats ordinary malformed blocks as absent.
        throw new InvalidOperationException($"raw animation decode budget: body={l.Body} action={l.Action} direction={l.Direction}: {reason}");
    }
    public static void Begin(long encodedBytes, long decodedBytes, int body, int action, int direction)
    {
        if (_current is not { } l) return;
        l.Body = body; l.Action = action; l.Direction = direction; l.Pixels = 0;
        if (encodedBytes < 0 || decodedBytes < 0 || encodedBytes > MaxBytes || decodedBytes > MaxBytes) Refuse("encoded/decompressed byte cap");
    }
    public static void Count(long count, bool allDirections = false)
    {
        if (_current is { } l && (count < 0 || count > l.Budget.MaxFrames * (allDirections ? 5L : 1L))) Refuse("frame count cap");
    }
    public static void Frame(int width, int height)
    {
        if (_current is not { } l || width <= 0 || height <= 0) return;
        long pixels = (long)width * height;
        if (width > 4096 || height > 4096 || pixels > l.Budget.MaxPixels - l.Pixels) Refuse("frame dimension/pixel cap");
        l.Pixels += pixels;
    }
    public static void Bwt(ReadOnlySpan<byte> data)
    {
        if (_current == null) return;
        if (data.Length < 1028) Refuse("short BWT frequency header");
        // The legacy BWT decoder sorts all ushort values, then only indexes the first 256 move-to-front entries.
        // Decode just its frequency header so a hostile expansion count cannot reach its output allocation.
        Span<byte> table = stackalloc byte[256];
        Span<byte> frequencies = stackalloc byte[1024]; frequencies.Clear();
        for (int i = 0; i < table.Length; i++) table[i] = (byte)i;
        int count = Math.Min(1024, data.Length - 5);
        for (int i = 0; i < count; i++)
        {
            int at = data[i + 4]; byte value = table[at];
            for (int j = at; j > 0; j--) table[j] = table[j - 1];
            table[0] = value; frequencies[i] = value;
        }
        long total = 0;
        for (int i = 0; i < 256; i++)
        {
            int frequency = BinaryPrimitives.ReadInt32LittleEndian(frequencies[(i * 4)..]);
            if (frequency < 0 || (total += frequency) > MaxBytes) Refuse("BWT expansion cap");
        }
    }
}
