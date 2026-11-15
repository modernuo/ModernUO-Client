// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Utility;
using MUOC.Utility.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using Uo.Pack;

namespace MUOC.Assets
{
    public sealed class SpeechesLoader : UOFileLoader
    {
        private SpeechEntry[] _speech;

        public SpeechesLoader(UOFileManager fileManager) : base(fileManager)
        {
        }

        /// <summary>The keyword entries, in file order (tests).</summary>
        public SpeechEntry[] Entries => _speech;

        /// <summary>
        /// The keyword table, from the pack's text/speech.bin. A pack without it throws; an invalid one is logged and
        /// leaves the table empty (speech is then sent without keywords).
        /// </summary>
        public override void Load()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            string path = FileManager.RequirePackFile(TextConst.SpeechFile);
            (ushort Id, string Text)[] texts;

            try
            {
                texts = SpeechFile.Read(path);
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
            {
                Log.Error($"Speech: '{path}' is invalid ({e.Message})");
                _speech = Array.Empty<SpeechEntry>();

                return;
            }

            var entries = new SpeechEntry[texts.Length];

            for (int i = 0; i < texts.Length; i++)
            {
                entries[i] = new SpeechEntry(texts[i].Id, texts[i].Text);
            }

            _speech = entries;
            Log.Trace($"Speech: pack, {entries.Length} entries in {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms");
        }

        public bool IsMatch(string input, in SpeechEntry entry)
        {
            string[] split = entry.Keywords;
            //string[] words = input.Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < split.Length; i++)
            {
                if (split[i].Length > input.Length || split[i].Length == 0)
                {
                    continue;
                }

                if (!entry.CheckStart)
                {
                    if (input.IndexOf(split[i], 0, split[i].Length, StringComparison.InvariantCultureIgnoreCase) == -1)
                    {
                        continue;
                    }
                }

                if (!entry.CheckEnd)
                {
                    if (input.IndexOf(split[i], input.Length - split[i].Length, StringComparison.InvariantCultureIgnoreCase) == -1)
                    {
                        continue;
                    }
                }

                int idx = input.IndexOf(split[i], StringComparison.InvariantCultureIgnoreCase);
                while (idx >= 0)
                {
                    // "bank" or " bank" or "bank " or " bank " or "!bank" or "bank!"
                    if ((idx - 1 < 0 || char.IsWhiteSpace(input[idx - 1]) || !char.IsLetter(input[idx - 1])) &&
                        (idx + split[i].Length >= input.Length || char.IsWhiteSpace(input[idx + split[i].Length]) || !char.IsLetter(input[idx + split[i].Length]) ))
                    {
                        return true;
                    }

                    idx = input.IndexOf(split[i], idx + 1, StringComparison.InvariantCultureIgnoreCase);
                }
            }

            return false;
        }

        public List<SpeechEntry> GetKeywords(string text)
        {
            List<SpeechEntry> list = new List<SpeechEntry>();

            if (FileManager.Version < ClientVersion.CV_305D)
            {
                return list;
            }

            text = text.TrimStart(' ').TrimEnd(' ');

            for (int i = 0; i < _speech.Length; i++)
            {
                SpeechEntry entry = _speech[i];

                if (IsMatch(text, in entry))
                {
                    list.Add(entry);
                }
            }

            list.Sort();

            return list;
        }
    }

    public readonly struct SpeechEntry : IComparable<SpeechEntry>
    {
        public SpeechEntry(int id, string keyword)
        {
            KeywordID = (short) id;

            Keywords = keyword.Split
            (
                new[]
                {
                    '*'
                },
                StringSplitOptions.RemoveEmptyEntries
            );

            CheckStart = keyword.Length > 0 && keyword[0] == '*';
            CheckEnd = keyword.Length > 0 && keyword[keyword.Length - 1] == '*';
        }

        public string[] Keywords { get; }

        public short KeywordID { get; }

        public bool CheckStart { get; }

        public bool CheckEnd { get; }

        public int CompareTo(SpeechEntry obj)
        {
            if (KeywordID < obj.KeywordID)
            {
                return -1;
            }

            return KeywordID > obj.KeywordID ? 1 : 0;
        }
    }
}