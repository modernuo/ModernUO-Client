// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.IO;
using System.Threading;
using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.Utility;
using MUOC.Utility.Collections;
using MUOC.Utility.Logging;

namespace MUOC.Game.Managers
{
    internal sealed class JournalManager
    {
        private const int FlushDelayMs = 1000;

        private readonly object _writeLock = new object();
        private StreamWriter _fileWriter;
        private Timer _flushTimer;
        private bool _flushPending;
        private bool _writerHasException;

        public static Deque<JournalEntry> Entries { get; private set; } = new Deque<JournalEntry>(Constants.MAX_JOURNAL_HISTORY_COUNT);

#if MUOC_DEVTOOLS
        internal static Deque<JournalEntry> SwapReplayEntries(Deque<JournalEntry> entries)
        {
            var previous = Entries;
            Entries = entries;
            return previous;
        }
#endif

        public event EventHandler<JournalEntry> EntryAdded;


        public void Add(string text, ushort hue, string name, uint? serial, TextType type, bool isunicode = true, MessageType messageType = MessageType.Regular)
        {
            JournalEntry entry = Entries.Count >= Constants.MAX_JOURNAL_HISTORY_COUNT ? Entries.RemoveFromFront() : new JournalEntry();

            byte font = (byte) (isunicode ? 0 : 9);

            if (ProfileManager.CurrentProfile != null && ProfileManager.CurrentProfile.OverrideAllFonts)
            {
                font = ProfileManager.CurrentProfile.ChatFont;
                isunicode = ProfileManager.CurrentProfile.OverrideAllFontsIsUnicode;
            }

            DateTime timeNow =
#if MUOC_DEVTOOLS
                ReplayClockSource.Active ? ReplayClockSource.CalendarNow :
#endif
                DateTime.Now;

            entry.Text = text;
            entry.Font = font;
            entry.Hue = hue;
            entry.Name = name;
            entry.IsUnicode = isunicode;
            entry.Time = timeNow;
            entry.TextType = type;
            entry.MessageType = messageType;

            if (ProfileManager.CurrentProfile != null && ProfileManager.CurrentProfile.ForceUnicodeJournal)
            {
                entry.Font = 0;
                entry.IsUnicode = true;
            }

            Entries.AddToBack(entry);
            EntryAdded.Raise(entry);

#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline)
            {
                offline.Effects.Persist();
                return;
            }
#endif
            if (_fileWriter == null && !_writerHasException)
            {
                CreateWriter();
            }

            if (_fileWriter == null)
            {
                return;
            }

            bool saveSerial = ProfileManager.GlobalProfile != null && ProfileManager.GlobalProfile.JournalFileWithSerial;
            string serialText = saveSerial && serial.HasValue ? $"<0x{serial.Value:X8}> " : string.Empty;

            string output = $"[{timeNow:G}]  {serialText}{name}: {text}";

            if (string.IsNullOrWhiteSpace(name))
            {
                output = $"[{timeNow:G}]  {serialText}{text}";
            }

            lock (_writeLock)
            {
                if (_fileWriter == null)
                {
                    return;
                }

                _fileWriter.WriteLine(output);

                if (!_flushPending)
                {
                    _flushPending = true;
                    _flushTimer ??= new Timer(static state => ((JournalManager) state).FlushNow(), this, Timeout.Infinite, Timeout.Infinite);
                    _flushTimer.Change(FlushDelayMs, Timeout.Infinite);
                }
            }
        }

        private void FlushNow()
        {
            lock (_writeLock)
            {
                _flushPending = false;

                try
                {
                    _fileWriter?.Flush();
                }
                catch (Exception)
                {
                    // runs on a timer thread: nothing may escape it. Disk full or file gone: the next write reports it.
                    // Up to FlushDelayMs of lines are lost if the process is killed hard before the flush.
                }
            }
        }

        private void CreateWriter()
        {
            if (_fileWriter == null && ProfileManager.CurrentProfile != null && ProfileManager.CurrentProfile.SaveJournalToFile)
            {
                try
                {
                    string path = FileSystemHelper.CreateFolderIfNotExists(Path.Combine(CUOEnviroment.ExecutablePath, "Data"), "Client", "JournalLogs");

                    int maxJournalFiles = ProfileManager.GlobalProfile?.MaxJournalFiles ?? -1;

                    if (maxJournalFiles >= 0)
                    {
                        try
                        {
                            string[] files = Directory.GetFiles(path, "*_journal.txt");
                            Array.Sort(files);
                            Array.Reverse(files);

                            for (int i = files.Length - 1; i >= maxJournalFiles; --i)
                            {
                                try
                                {
                                    File.Delete(files[i]);
                                }
                                catch (IOException)
                                {
                                    // another running instance has this journal open; leave it
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Error($"Failed to delete old journal files. Original Error: {ex.Message}");
                        }
                    }

                    _fileWriter = new StreamWriter(File.Open(Path.Combine(path, $"{DateTime.Now:yyyy_MM_dd_HH_mm_ss}_{Environment.ProcessId}_journal.txt"), FileMode.Create, FileAccess.Write, FileShare.Read))
                    {
                        // flushed by a timer (FlushDelayMs after the first unflushed line) and on CloseWriter, not per message
                        AutoFlush = false
                    };
                }
                catch (Exception ex)
                {
                    Log.Error(ex.ToString());
                    // we don't want to wast time.
                    _writerHasException = true;
                }
            }
        }

        public void CloseWriter()
        {
            lock (_writeLock)
            {
                _flushTimer?.Dispose();
                _flushTimer = null;
                _flushPending = false;
                _fileWriter?.Flush();
                _fileWriter?.Dispose();
                _fileWriter = null;
            }
        }

        public void Clear()
        {
            //Entries.Clear();
            CloseWriter();
        }
    }

    internal class JournalEntry
    {
        public byte Font;
        public ushort Hue;

        public bool IsUnicode;
        public string Name;
        public string Text;

        public TextType TextType;
        public DateTime Time;

        public MessageType MessageType;
    }
}
