// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ZeroLog;

namespace ClassicUO.Utility.Logging;

public interface ILogLevel
{
    static abstract LogTypes Type { get; }
}

public readonly struct TraceLevel : ILogLevel { public static LogTypes Type => LogTypes.Trace; }
public readonly struct InfoLevel : ILogLevel { public static LogTypes Type => LogTypes.Info; }
public readonly struct WarnLevel : ILogLevel { public static LogTypes Type => LogTypes.Warning; }
public readonly struct ErrorLevel : ILogLevel { public static LogTypes Type => LogTypes.Error; }

// Log.Info($"...") and the like. The compiler skips the values themselves when the level is filtered. Strings and the
// simple types go into the message as they are and are formatted by the writer thread, so the call allocates nothing;
// other types, alignments and lines with many values are formatted here, as they may change after the call.
[InterpolatedStringHandler]
public ref struct LogMessageHandler<TLevel> where TLevel : struct, ILogLevel
{
    private readonly Logger _logger;
    private readonly LogMessage _message;
    private readonly bool _formatHere;
    private DefaultInterpolatedStringHandler _text;

    public LogMessageHandler(int literalLength, int formattedCount, out bool shouldAppend)
    {
        Logger logger = Log.Current;

        if (logger == null || !logger.IsEnabled(TLevel.Type))
        {
            shouldAppend = false;

            return;
        }

        _formatHere = formattedCount > Logger.MaxDeferredValues;

        if (_formatHere)
        {
            _text = new DefaultInterpolatedStringHandler(literalLength, formattedCount);
        }
        else
        {
            _message = logger.Acquire(TLevel.Type);
        }

        shouldAppend = _formatHere || _message != null;
        _logger = shouldAppend ? logger : null;
    }

    internal void Submit()
    {
        if (_logger == null)
        {
            return;
        }

        if (_formatHere)
        {
            _logger.Message(TLevel.Type, _text.ToStringAndClear());
        }
        else
        {
            _logger.Submit(_message);
        }
    }

    public void AppendLiteral(string value) => AppendFormatted(value);

    public void AppendFormatted(string value)
    {
        if (_formatHere)
        {
            _text.AppendLiteral(value ?? "");
        }
        else
        {
            _ = _message.Append(value);
        }
    }

    public void AppendFormatted<T>(T value) => AppendFormatted(value, null);

    public void AppendFormatted<T>(T value, string format)
    {
        if (_formatHere)
        {
            _text.AppendFormatted(value, format);
        }
        // typeof(T) tests are constant for value types: one branch is left, and the casts do not box
        else if (typeof(T) == typeof(int)) _ = _message.Append((int)(object)value, format);
        else if (typeof(T) == typeof(uint)) _ = _message.Append((uint)(object)value, format);
        else if (typeof(T) == typeof(long)) _ = _message.Append((long)(object)value, format);
        else if (typeof(T) == typeof(ulong)) _ = _message.Append((ulong)(object)value, format);
        else if (typeof(T) == typeof(short)) _ = _message.Append((short)(object)value, format);
        else if (typeof(T) == typeof(ushort)) _ = _message.Append((ushort)(object)value, format);
        else if (typeof(T) == typeof(byte)) _ = _message.Append((byte)(object)value, format);
        else if (typeof(T) == typeof(sbyte)) _ = _message.Append((sbyte)(object)value, format);
        else if (typeof(T) == typeof(float)) _ = _message.Append((float)(object)value, format);
        else if (typeof(T) == typeof(double)) _ = _message.Append((double)(object)value, format);
        else if (typeof(T) == typeof(bool)) _ = _message.Append((bool)(object)value ? bool.TrueString : bool.FalseString);
        else if (typeof(T) == typeof(char)) _ = _message.Append((char)(object)value);
        else AppendFormatted(value, 0, format);
    }

    public void AppendFormatted<T>(T value, int alignment) => AppendFormatted(value, alignment, null);

    public void AppendFormatted<T>(T value, int alignment, string format)
    {
        if (_formatHere)
        {
            _text.AppendFormatted(value, alignment, format);

            return;
        }

        var text = new DefaultInterpolatedStringHandler(0, 1);
        text.AppendFormatted(value, alignment, format);
        _ = _message.Append(text.ToStringAndClear());
    }

    public void AppendFormatted(ReadOnlySpan<char> value) => AppendFormatted(value.ToString());

    public void AppendFormatted(ReadOnlySpan<char> value, int alignment = 0, string format = null) => AppendFormatted(value.ToString(), alignment, format);
}
