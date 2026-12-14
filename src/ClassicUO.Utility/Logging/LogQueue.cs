// SPDX-License-Identifier: BSD-2-Clause

using System.Threading;

namespace ClassicUO.Utility.Logging
{
    internal enum LogEntryKind : byte
    {
        Line,
        NewLine,
        Clear
    }

    // One queued log call. The text is the caller's string (no copy); the timestamp is formatted by the writer.
    internal struct LogEntry
    {
        public long UtcTicks;
        public string Text;
        public LogTypes Type;
        public LogEntryKind Kind;
        public int Indent;
    }

    // Bounded multi-producer, single-consumer ring (Vyukov's bounded queue): an enqueue is a CAS on the tail and never
    // waits for the consumer, so a game thread that logs while the console is stalled (QuickEdit selection) drops the
    // line instead of blocking. Positions only grow, so Flush can wait for the consumer to pass a tail it has read.
    internal sealed class LogQueue
    {
        private struct Cell
        {
            public long Sequence;
            public LogEntry Entry;
        }

        private readonly Cell[] _cells;
        private readonly long _mask;
        private long _tail;
        private long _head;

        public LogQueue(int capacity)
        {
            int size = 2;

            while (size < capacity)
            {
                size <<= 1;
            }

            _cells = new Cell[size];
            _mask = size - 1;

            for (int i = 0; i < size; i++)
            {
                _cells[i].Sequence = i;
            }
        }

        public int Capacity => _cells.Length;

        /// <summary>Slots claimed by producers so far (written or about to be).</summary>
        public long Tail => Volatile.Read(ref _tail);

        /// <summary>Entries taken by the consumer so far.</summary>
        public long Head => Volatile.Read(ref _head);

        public bool IsEmpty
        {
            get
            {
                long pos = Volatile.Read(ref _head);

                return Volatile.Read(ref _cells[pos & _mask].Sequence) - (pos + 1) < 0;
            }
        }

        public bool TryEnqueue(in LogEntry entry)
        {
            long pos = Volatile.Read(ref _tail);

            while (true)
            {
                ref Cell cell = ref _cells[pos & _mask];
                long dif = Volatile.Read(ref cell.Sequence) - pos;

                if (dif == 0)
                {
                    long seen = Interlocked.CompareExchange(ref _tail, pos + 1, pos);

                    if (seen == pos)
                    {
                        cell.Entry = entry;
                        Volatile.Write(ref cell.Sequence, pos + 1);

                        return true;
                    }

                    pos = seen;
                }
                else if (dif < 0)
                {
                    return false;
                }
                else
                {
                    pos = Volatile.Read(ref _tail);
                }
            }
        }

        // One consumer at a time: the writer thread, or after it has stopped the caller holding the logger's sync lock.
        public bool TryDequeue(out LogEntry entry)
        {
            long pos = _head;
            ref Cell cell = ref _cells[pos & _mask];

            if (Volatile.Read(ref cell.Sequence) - (pos + 1) < 0)
            {
                entry = default;

                return false;
            }

            entry = cell.Entry;
            cell.Entry = default;
            Volatile.Write(ref cell.Sequence, pos + _mask + 1);
            Volatile.Write(ref _head, pos + 1);

            return true;
        }
    }
}
