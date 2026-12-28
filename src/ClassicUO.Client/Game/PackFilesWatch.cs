// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using ClassicUO.Network;
using Uo.Pack;

namespace ClassicUO.Game
{
    /// <summary>
    /// pack_signature and pack_report: after the start, the pack's files are compared with its manifest on one low-priority
    /// thread (<see cref="PackCheckNote"/>), which hands its one result to the main thread. A result is final only if the
    /// folder still is as the check listed it: the check runs once more, and a folder that changes again differs. Only the
    /// final result is kept, answered (<see cref="PackReport"/>) and told. With both switches off there is no thread and no
    /// file is opened.
    /// </summary>
    internal static class PackFilesWatch
    {
        private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(2);
        private static CancellationTokenSource _stop;
        private static string _root;
        private static Action _again;

        /// <summary>Of the manifest the client loaded; null when nothing is checked or reported.</summary>
        public static byte[] ManifestSha256 { get; private set; }

        /// <summary>The folder is listed again: a file is new, gone, or has another size or time than the check saw.</summary>
        public static bool ChangedSinceCheck() => Changed(State, Listing);

        private static bool Changed(PackFileState state, IReadOnlyList<PackFileStamp> listing)
        {
            try
            {
                return !SameFiles(PackFileCheck.List(_root), listing);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a folder that cannot be listed differs, which such a check has already found
                return state != PackFileState.Differ;
            }
        }

        /// <summary>The same files in any order: a file system may list them in another one each time.</summary>
        internal static bool SameFiles(IReadOnlyCollection<PackFileStamp> now, IReadOnlyCollection<PackFileStamp> then) =>
            now.Count == then.Count && new HashSet<PackFileStamp>(then).SetEquals(now);

        /// <summary>The same check once more, with the manifest of the start. Its result is the final one.</summary>
        public static void CheckAgain() => _again?.Invoke();

        // volatile: the worker writes it when its result cannot be handed over
        private static volatile PackFileState _state;

        /// <summary>Main thread, like <see cref="Listing"/>: for a later question by the shard.</summary>
        public static PackFileState State
        {
            get => _state;
            private set => _state = value;
        }

        /// <summary>The files of the pack folder as the check listed them.</summary>
        public static IReadOnlyList<PackFileStamp> Listing { get; private set; } = [];

        internal static Thread Worker { get; private set; }

        /// <summary>The pack is checked or reported, so what it cannot see must not be used (art_layout_cache).</summary>
        public static bool Wanted(Settings settings) =>
            settings != null && (PackTrust.ParseMode(settings.PackSignatureSetting, out _) != PackSignatureMode.Off || settings.PackReport);

        /// <param name="post">Runs an action on the main thread; called from the worker, once. False: it will not run, and
        /// the state ends as not checked.</param>
        /// <param name="arrived">The final result, on the main thread; and Running when a check starts again, which takes
        /// an earlier result back.</param>
        public static void Start(Settings settings, string packRoot, ManifestSnapshot snapshot, Func<Action, bool> post,
            Action<PackSignatureMode, PackFileReport> arrived, string noteFolder = null) =>
            Start(settings, packRoot, snapshot, post, arrived, noteFolder, again: false);

        private static void Start(Settings settings, string packRoot, ManifestSnapshot snapshot, Func<Action, bool> post,
            Action<PackSignatureMode, PackFileReport> arrived, string noteFolder, bool again)
        {
            Stop();

            if (!Wanted(settings))
            {
                return;
            }

            PackSignatureMode mode = PackTrust.ParseMode(settings.PackSignatureSetting, out _);
            var stop = _stop = new CancellationTokenSource();
            CancellationToken token = stop.Token;
            State = PackFileState.Running;
            _root = packRoot;
            ManifestSha256 = snapshot.Sha256;
            _again = () => Start(settings, packRoot, snapshot, post, arrived, noteFolder, again: true);

            if (again)
            {
                // what an earlier check found is out of date
                arrived(mode, new PackFileReport(PackFileState.Running, 0, null));
            }

            Worker = new Thread(() => Run(packRoot, snapshot, noteFolder, token, (report, listing) =>
            {
                bool posted = post(() =>
                {
                    // the client ended, or started over, while this was on its way
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    if (report.State is PackFileState.Match or PackFileState.Differ && Changed(report.State, listing))
                    {
                        if (!again)
                        {
                            CheckAgain();

                            return;
                        }

                        report = PackNotices.StillChanging;
                    }

                    Listing = listing;
                    State = report.State;
                    PackReport.Finished();
                    arrived(mode, report);
                });

                if (!posted && !token.IsCancellationRequested)
                {
                    State = PackFileState.NotChecked;
                }
            }))
            {
                Name = "CUO_PACK_FILES",
                IsBackground = true,
                Priority = ThreadPriority.Lowest
            };
            Worker.Start();
        }

        private static void Run(string packRoot, ManifestSnapshot snapshot, string noteFolder, CancellationToken token,
            Action<PackFileReport, IReadOnlyList<PackFileStamp>> done)
        {
            try
            {
                PackCheckNote note = null;
                PackFileReport report;

                try
                {
                    note = new PackCheckNote(noteFolder ?? PackCheckNote.DefaultFolder(), packRoot, snapshot.Sha256);
                    report = note.Run(snapshot.Manifest, token);
                    Log.Trace($"[pack] files: {report.State}, {report.Problems} problem(s), first '{report.FirstProblem}'; " +
                              $"{note.RestHashed} hashed and {note.RestSkipped} unchanged outside the always hashed ones");
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    Log.Warn($"[pack] the files could not be checked: {e.Message}");
                    report = new PackFileReport(PackFileState.NotChecked, 0, null);
                }

                token.ThrowIfCancellationRequested();
                done(report, note?.Listing ?? []);
            }
            catch (OperationCanceledException)
            {
            }
        }

        /// <summary>Main thread, at exit. The thread ends at its next block of a file.</summary>
        public static void Stop()
        {
            _stop?.Cancel();

            if (Worker != null && !Worker.Join(StopWait))
            {
                Log.Warn("[pack] the file check is still running; it ends with the process");
            }

            _stop = null;
            Worker = null;
            State = PackFileState.NotChecked;
            Listing = [];
            ManifestSha256 = null;
            _again = null;
        }
    }
}
