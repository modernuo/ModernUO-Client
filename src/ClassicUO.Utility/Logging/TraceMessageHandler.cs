// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;

namespace ClassicUO.Utility.Logging;

// The compiler skips the formatted expressions themselves when Trace is filtered.
[InterpolatedStringHandler]
public ref struct TraceMessageHandler
{
    private DefaultInterpolatedStringHandler _message;
    internal readonly bool Enabled;

    public TraceMessageHandler(int literalLength, int formattedCount, out bool shouldAppend)
    {
        shouldAppend = Enabled = Log.IsEnabled(LogTypes.Trace);
        _message = Enabled ? new DefaultInterpolatedStringHandler(literalLength, formattedCount) : default;
    }

    public void AppendLiteral(string value) => _message.AppendLiteral(value);
    public void AppendFormatted<T>(T value) => _message.AppendFormatted(value);
    public void AppendFormatted<T>(T value, string format) => _message.AppendFormatted(value, format);
    public void AppendFormatted<T>(T value, int alignment) => _message.AppendFormatted(value, alignment);
    public void AppendFormatted<T>(T value, int alignment, string format) => _message.AppendFormatted(value, alignment, format);
    public void AppendFormatted(ReadOnlySpan<char> value) => _message.AppendFormatted(value);
    public void AppendFormatted(ReadOnlySpan<char> value, int alignment = 0, string format = null) => _message.AppendFormatted(value, alignment, format);
    internal string ToStringAndClear() => _message.ToStringAndClear();
}
