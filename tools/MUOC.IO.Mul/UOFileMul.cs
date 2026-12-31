// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System.IO;

namespace MUOC.IO
{
    public class UOFileMul : UOFile
    {
        private readonly UOFile _idxFile;

        public UOFileMul(string file, string idxfile) : this(file)
        {
            _idxFile = new UOFile(idxfile);
        }

        public UOFileMul(string file) : base(file)
        {

        }

        public UOFile IdxFile => _idxFile;


        public override void FillEntries()
        {
            UOFile f = _idxFile ?? this;
            int count = (int)f.Length / 12;

            if (_idxFile != null && count == 0)
            {
                throw new InvalidDataException($"{_idxFile.FilePath} holds no entries ({_idxFile.Length} bytes)");
            }

            if (_idxFile != null && Length == 0)
            {
                throw new InvalidDataException($"{FilePath} is empty (0 bytes)");
            }

            Entries = new UOFileIndex[count];

            for (int i = 0; i < Entries.Length; i++)
            {
                ref var e = ref Entries[i];
                e.File = this;   // .mul mmf address
                e.Offset = f.ReadUInt32(); // .idx offset
                e.Length = f.ReadInt32();  // .idx length
                e.DecompressedLength = 0;   // UNUSED HERE --> .UOP

                int size = f.ReadInt32();

                if (size > 0)
                {
                    e.Width = (short) (size >> 16);
                    e.Height = (short) (size & 0xFFFF);
                }

                if (_idxFile != null && e.Length > 0 && e.Offset != uint.MaxValue && e.Offset + e.Length > Length)
                {
                    DataProblems.ReportEntry(FilePath, i, $"the index points past the end of the file (byte {e.Offset} + {e.Length} of {Length})");
                    e = default;
                }
            }
        }

        public override void Dispose()
        {
            _idxFile?.Dispose();
            base.Dispose();
        }
    }
}