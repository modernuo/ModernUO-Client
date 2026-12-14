// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MUOC.Utility.Logging
{
    // Where the logger's writer puts an entry. Called only from one thread at a time.
    internal interface ILogSink
    {
        void Write(in LogEntry entry);
    }

    // The console output the logger always had: "<utc time> | <type> | <indent><text>", the type in its color.
    internal sealed class ConsoleLogSink : ILogSink
    {
        private static readonly Dictionary<LogTypes, Tuple<ConsoleColor, string>> _logTypesInfo = new Dictionary<LogTypes, Tuple<ConsoleColor, string>>
        {
            {
                LogTypes.None, Tuple.Create(ConsoleColor.White, "")
            },
            {
                LogTypes.Info, Tuple.Create(ConsoleColor.Green, "  Info    ")
            },
            {
                LogTypes.Debug, Tuple.Create(ConsoleColor.DarkGreen, "  Debug   ")
            },
            {
                LogTypes.Trace, Tuple.Create(ConsoleColor.Green, "  Trace   ")
            },
            {
                LogTypes.Warning, Tuple.Create(ConsoleColor.Yellow, "  Warning ")
            },
            {
                LogTypes.Error, Tuple.Create(ConsoleColor.Red, "  Error   ")
            },
            {
                LogTypes.Panic, Tuple.Create(ConsoleColor.Red, "  Panic   ")
            }
        };

        private const string TABS = "\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t";

        private readonly char[] _time = new char[64];

        public void Write(in LogEntry entry)
        {
            if (entry.Kind == LogEntryKind.Clear)
            {
                Console.Clear();

                return;
            }

            TextWriter output = Console.Out;

            if (entry.Kind == LogEntryKind.Line && entry.Type != LogTypes.None)
            {
                // the game thread set the invariant culture before the first log line; this thread formats the same way
                if (new DateTime(entry.UtcTicks, DateTimeKind.Utc).TryFormat(_time, out int length, default, CultureInfo.InvariantCulture))
                {
                    output.Write(_time.AsSpan(0, length));
                }

                output.Write(" | ");
                ConsoleColor temp = Console.ForegroundColor;

                Console.ForegroundColor = _logTypesInfo[entry.Type].Item1;
                output.Write(_logTypesInfo[entry.Type].Item2);
                Console.ForegroundColor = temp;
                output.Write(" | ");
            }

            for (int tabs = entry.Indent * 2; tabs > 0; tabs -= TABS.Length)
            {
                output.Write(TABS.AsSpan(0, Math.Min(tabs, TABS.Length)));
            }

            output.WriteLine(entry.Text);
        }
    }
}
