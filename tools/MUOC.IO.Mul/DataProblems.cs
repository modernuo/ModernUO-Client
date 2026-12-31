using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;

namespace MUOC.IO
{
    /// <summary>
    /// What the readers left out because the client files are damaged. The readers run on many threads and more than once
    /// per entry (convert, then verify), so an entry is listed once, whoever finds it.
    /// </summary>
    public static class DataProblems
    {
        private static readonly ConcurrentDictionary<(string File, string Item), (long Order, string Reason)> _found = new();

        public static int Count => _found.Count;

        public static void Clear() => _found.Clear();

        /// <param name="item">What was left out; null for the file as a whole.</param>
        /// <param name="order">Position in the list of the file's problems.</param>
        public static void Report(string path, string item, string reason, long order = -1) =>
            _found.TryAdd((Path.GetFileName(path), item ?? ""), (order, reason));

        /// <summary>An entry of an indexed file, named as shard owners know it: statics by item id.</summary>
        public static void ReportEntry(string path, int index, string reason)
        {
            bool art = Path.GetFileName(path).StartsWith("art", StringComparison.OrdinalIgnoreCase);
            string item = !art ? $"entry {index} (0x{index:X4})"
                : index < 0x4000 ? $"land tile 0x{index:X4}"
                : $"static 0x{index - 0x4000:X4}";
            Report(path, item, reason, index);
        }

        public static (string File, string Item, string Reason)[] All() =>
            _found.OrderBy(p => p.Key.File, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Value.Order).ThenBy(p => p.Key.Item, StringComparer.Ordinal)
                .Select(p => (p.Key.File, p.Key.Item, p.Value.Reason)).ToArray();
    }
}
