using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using ClassicUO.Utility;
using ClassicUO.Utility.Logging;
using FluentAssertions;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace ClassicUO.UnitTests.Utility
{
    // Several client instances share profile, settings and cache files: writes replace the target in one rename,
    // readers and the writer wait for each other, and per-process names keep logs apart.
    [Collection(nameof(WallClockCollection))]
    public sealed class AtomicFileTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "cuo-atomic-" + Guid.NewGuid().ToString("N"));

        public AtomicFileTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
        }

        // dedicated threads: a pool starved by the other test classes would delay the reader that the writer waits for
        private static Task Bg(Action a) => Task.Factory.StartNew(a, TaskCreationOptions.LongRunning);

        private string P(string name) => Path.Combine(_dir, name);

        // the wait-out cases check that the replace waits for the reader, not the default budget (its own cases below): a
        // long budget keeps a helper thread scheduled late on a loaded machine from failing them
        private const int WaitOutBudgetMs = 5000;

        [Fact]
        public void Replace_retry_machinery_allocates_nothing()
        {
            for (int i = 0; i < 100; i++) NoOpReplace();
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) NoOpReplace();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            allocated.Should().Be(0);
        }

        private static void NoOpReplace()
        {
            AtomicFile.Replace("unused", 200, new AtomicFile.RetryClock(), new AtomicFile.RetrySleeper(), new NoOpMove());
        }

        [Fact]
        public void Windows_replace_allocates_nothing_for_absolute_paths()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            string target = P("allocation.json"), temp = P("allocation.tmp");
            byte[] data = { 42 };
            File.WriteAllBytes(target, new byte[] { 1 });
            long allocated = 0;
            for (int i = 0; i < 74; i++)
            {
                File.WriteAllBytes(temp, data);
                long before = GC.GetAllocatedBytesForCurrentThread();
                AtomicFile.Replace(temp, target, 0);
                long delta = GC.GetAllocatedBytesForCurrentThread() - before;
                if (i >= 10)
                {
                    allocated += delta;
                }
            }

            allocated.Should().Be(0);
            File.ReadAllBytes(target).Should().Equal(data);
            File.Exists(temp).Should().BeFalse();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_shared_reader_keeps_its_old_file_and_new_readers_open_the_replacement(bool longPath)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            string name = longPath
                ? string.Join("/", Enumerable.Repeat(new string('d', 80), 4)) + "/\u03bb-profile.json"
                : "profile.json";
            string path = P(name);
            AtomicFile.WriteAllText(path, "old");
            using var old = new StreamReader(AtomicFile.OpenRead(path));

            AtomicFile.WriteAllText(path, "new", 0);

            old.ReadToEnd().Should().Be("old");
            AtomicFile.ReadAllText(path).Should().Be("new");
            Directory.GetFiles(Path.GetDirectoryName(path)).Should().ContainSingle();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OpenRead_retries_a_known_file_during_replacement_even_when_the_name_probe_fails(bool denied)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            string path = P("replacing.json");
            File.WriteAllText(path, "old");
            var time = new RetryTime();
            Exception transient = denied ? new UnauthorizedAccessException("replacing") : new FileNotFoundException("replacing");
            using var stream = OpenRead(path, 45, () => time.Elapsed, time.Sleep, () =>
            {
                time.Attempts.Add(time.Elapsed);
                if (time.Elapsed == 0)
                {
                    File.Delete(path);
                }
                if (time.Elapsed < 20)
                {
                    throw transient;
                }
                File.WriteAllText(path, "published");
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            });
            using var reader = new StreamReader(stream);

            reader.ReadToEnd().Should().Be("published");
            time.Sleeps.Should().Equal(10, 10);
            time.Attempts.Should().Equal(0L, 10L, 20L);
        }

        [Fact]
        public void OpenRead_stops_if_the_budget_expires_while_classifying_an_error()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            var time = new RetryTime();
            var error = new IOException("sharing", unchecked((int)0x80070020));
            int clockReads = 0, attempts = 0;
            Action act = () => OpenRead(P("expired"), 45, () => ++clockReads == 1 ? 0 : 80, time.Sleep, () =>
            {
                attempts++;
                throw error;
            });

            act.Should().Throw<IOException>().Which.Should().BeSameAs(error);
            time.Sleeps.Should().BeEmpty();
            attempts.Should().Be(1);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void OpenRead_makes_one_immediate_reopen_after_expiry_with_existence_evidence(bool directoryWitness, bool denied)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            string path = P("expired-existing.json");
            File.WriteAllText(path, "complete");
            var time = new RetryTime();
            Exception error = denied ? new UnauthorizedAccessException("replacing") : new FileNotFoundException("replacing");
            using var stream = AtomicFile.OpenRead(path, 70, new TestClock(() => time.Elapsed), new TestSleeper(time.Sleep),
                new TestOpen(path, () =>
                {
                    time.Attempts.Add(time.Elapsed);
                    if (time.Attempts.Count == 1)
                    {
                        time.Elapsed = 106;
                        throw error;
                    }
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                }, directoryWitness));
            using var reader = new StreamReader(stream);

            reader.ReadToEnd().Should().Be("complete");
            time.Attempts.Should().Equal(0L, 106L);
            time.Sleeps.Should().BeEmpty();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OpenRead_does_not_retry_again_if_the_final_immediate_reopen_fails(bool denied)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            string path = P("expired-still-replacing.json");
            File.WriteAllText(path, "complete");
            var time = new RetryTime();
            Exception error = denied ? new UnauthorizedAccessException("replacing") : new FileNotFoundException("replacing");
            Action act = () => OpenRead(path, 70, () => time.Elapsed, time.Sleep, () =>
            {
                time.Attempts.Add(time.Elapsed);
                time.Elapsed = 106;
                throw error;
            });

            act.Should().Throw<Exception>().Which.Should().BeSameAs(error);
            time.Attempts.Should().Equal(0L, 106L);
            time.Sleeps.Should().BeEmpty();
        }

        [Theory]
        [InlineData(70, false)]
        [InlineData(0, true)]
        public void OpenRead_has_no_extra_attempt_without_evidence_or_with_a_zero_budget(int budgetMs, bool exists)
        {
            string path = P("expired-missing.json");
            if (exists)
            {
                File.WriteAllText(path, "complete");
            }
            var time = new RetryTime();
            var error = new FileNotFoundException("missing");
            Action act = () => OpenRead(path, budgetMs, () => time.Elapsed, time.Sleep, () =>
            {
                time.Attempts.Add(time.Elapsed);
                time.Elapsed = 106;
                throw error;
            });

            act.Should().Throw<FileNotFoundException>().Which.Should().BeSameAs(error);
            time.Attempts.Should().Equal(0L);
            time.Sleeps.Should().BeEmpty();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OpenRead_counts_a_reopen_after_an_oversleep_as_the_final_attempt(bool denied)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            string path = P("overslept-existing.json");
            File.WriteAllText(path, "complete");
            var time = new RetryTime { Oversleep = 250 };
            Exception error = denied ? new UnauthorizedAccessException("replacing") : new FileNotFoundException("replacing");
            Action act = () => OpenRead(path, 5, () => time.Elapsed, time.Sleep, () =>
            {
                time.Attempts.Add(time.Elapsed);
                throw error;
            });

            act.Should().Throw<Exception>().Which.Should().BeSameAs(error);
            time.Attempts.Should().Equal(0L, 255L);
            time.Sleeps.Should().Equal(5);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OpenRead_uses_a_directory_entry_when_attribute_queries_miss_an_existing_file(bool differentCase)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            string path = P("directory-witness.json");
            File.WriteAllText(path, "complete");
            if (differentCase)
            {
                path = P("DIRECTORY-WITNESS.JSON");
            }
            var time = new RetryTime();
            using var stream = AtomicFile.OpenRead(path, 45, new TestClock(() => time.Elapsed), new TestSleeper(time.Sleep),
                new MissingAttributesOpen(path, time));
            using var reader = new StreamReader(stream);

            reader.ReadToEnd().Should().Be("complete");
            time.Sleeps.Should().Equal(10);
            time.Attempts.Should().Equal(0L, 10L);
        }

        [Fact]
        public void WriteAllText_creates_the_directory_and_leaves_no_temp_file()
        {
            string path = P("a/b/profile.json");

            AtomicFile.WriteAllText(path, "{\"x\":1}");

            File.ReadAllText(path).Should().Be("{\"x\":1}");
            Directory.GetFiles(Path.GetDirectoryName(path)).Should().ContainSingle();
        }

        [Fact]
        public void WriteAllText_has_no_byte_order_mark_and_replaces_existing_content()
        {
            string path = P("settings.json");
            File.WriteAllText(path, new string('x', 5000));

            AtomicFile.WriteAllText(path, "{}");

            File.ReadAllBytes(path).Should().Equal((byte)'{', (byte)'}');
        }

        [Fact]
        public void Writes_are_invisible_until_the_stream_is_disposed()
        {
            string path = P("macros.xml");
            AtomicFile.WriteAllText(path, "old");

            using (var stream = AtomicFile.OpenWrite(path))
            {
                stream.Write(new byte[] { (byte)'n', (byte)'e', (byte)'w' });
                stream.Flush();

                File.ReadAllText(path).Should().Be("old");
                stream.Commit();
            }

            File.ReadAllText(path).Should().Be("new");
        }

        [Fact]
        public void A_stream_disposed_without_Commit_leaves_the_target_untouched_and_removes_the_temp()
        {
            string path = P("skillsgroups.xml");
            AtomicFile.WriteAllText(path, "valid");

            using (var stream = AtomicFile.OpenWrite(path))
            {
                stream.Write(new byte[] { (byte)'x' });
            }

            File.ReadAllText(path).Should().Be("valid");
            Directory.GetFiles(_dir).Should().ContainSingle();
        }

        [Fact]
        public void An_exception_while_writing_does_not_publish_the_prefix()
        {
            string path = P("macros.xml");
            AtomicFile.WriteAllText(path, "<macros><m/></macros>");

            Action act = () =>
            {
                var atomic = AtomicFile.OpenWrite(path);

                using (var xml = new XmlTextWriter(atomic, System.Text.Encoding.UTF8))
                {
                    xml.WriteStartDocument(true);
                    xml.WriteStartElement("macros");
                    throw new InvalidOperationException("serialization failed");
                }
            };

            act.Should().Throw<InvalidOperationException>();
            File.ReadAllText(path).Should().Be("<macros><m/></macros>");
            Directory.GetFiles(_dir).Should().ContainSingle();
        }

        [Fact]
        public void A_missing_target_stays_missing_when_the_write_is_not_committed()
        {
            string path = P("new.txt");

            using (var stream = AtomicFile.OpenWrite(path))
            {
                stream.Write(new byte[] { 1 });
            }

            File.Exists(path).Should().BeFalse();
            Directory.GetFiles(_dir).Should().BeEmpty();
        }

        [Fact]
        public void A_reader_still_holding_the_old_file_keeps_a_consistent_view_while_the_replace_waits()
        {
            string path = P("gumps.xml");
            AtomicFile.WriteAllText(path, new string('a', 20000));

            var reader = AtomicFile.OpenRead(path);
            var sr = new StreamReader(reader);
            string seen = null;
            var read = Bg(() =>
            {
                Thread.Sleep(60);
                seen = sr.ReadToEnd();
                sr.Dispose();
            });

            AtomicFile.WriteAllText(path, new string('b', 20000), WaitOutBudgetMs);
            read.Wait();

            seen.Should().Be(new string('a', 20000));
            AtomicFile.ReadAllText(path).Should().Be(new string('b', 20000));
        }

        [Fact]
        public void A_reader_that_blocks_the_rename_is_waited_out()
        {
            string path = P("globalprofile.json");
            AtomicFile.WriteAllText(path, "one");

            // File.ReadAllText-style open: FileShare.Read, so on Windows the rename fails until it is closed
            var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var release = Bg(() =>
            {
                Thread.Sleep(60);
                blocker.Dispose();
            });

            AtomicFile.WriteAllText(path, "two", WaitOutBudgetMs);
            release.Wait();

            File.ReadAllText(path).Should().Be("two");
            Directory.GetFiles(_dir).Should().ContainSingle();
        }

        [Fact]
        public void A_failed_replace_throws_and_removes_its_temp_file()
        {
            string path = P("target");
            Directory.CreateDirectory(path);

            Action act = () => AtomicFile.WriteAllText(path, "x");

            act.Should().Throw<Exception>().Which.Should().Match<Exception>(e => e is IOException || e is UnauthorizedAccessException);
            Directory.GetFiles(_dir).Should().BeEmpty();
        }

        [Fact]
        public void A_contested_replace_gives_up_within_the_small_game_thread_budget()
        {
            if (!OperatingSystem.IsWindows())
            {
                return; // only Windows refuses a rename over an open file
            }

            string path = P("profile.json");
            AtomicFile.WriteAllText(path, "one");

            using var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            string temp = P("contested.tmp");
            File.WriteAllText(temp, "two");
            var time = new RetryTime();
            Action replace = () => time.Replace(temp, path, AtomicFile.DefaultReplaceBudgetMs);

            replace.Should().Throw<Exception>();
            time.Sleeps.Sum().Should().BeInRange(1, AtomicFile.DefaultReplaceBudgetMs);
            time.Attempts.Should().OnlyContain(t => t <= AtomicFile.DefaultReplaceBudgetMs);
            File.ReadAllText(path).Should().Be("one");
            File.Delete(temp);

            Action act = () => AtomicFile.WriteAllText(path, "two");

            act.Should().Throw<Exception>();
            Directory.GetFiles(_dir).Should().ContainSingle("the temp is removed");
            File.ReadAllText(path).Should().Be("one");
        }

        [Theory]
        [InlineData(30, new[] { 20, 10 }, new long[] { 0, 20, 30 })]
        [InlineData(75, new[] { 20, 40, 15 }, new long[] { 0, 20, 60, 75 })]
        [InlineData(200, new[] { 20, 40, 60, 80 }, new long[] { 0, 20, 60, 120, 200 })]
        [InlineData(1000, new[] { 20, 40, 60, 80, 100, 100, 100, 100, 100, 100, 100, 100 },
            new long[] { 0, 20, 60, 120, 200, 300, 400, 500, 600, 700, 800, 900, 1000 })]
        public void The_retry_sleeps_never_run_past_the_wait_budget(int budgetMs, int[] sleeps, long[] attempts)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            var time = new RetryTime();
            var sharingViolation = new IOException("sharing violation", unchecked((int)0x80070020));
            Action act = () => Replace(P("profile.json"), budgetMs, () => time.Elapsed, time.Sleep, () =>
            {
                time.Attempts.Add(time.Elapsed);
                throw sharingViolation;
            });

            act.Should().Throw<IOException>().Which.Should().BeSameAs(sharingViolation);
            time.Sleeps.Should().Equal(sleeps);
            time.Attempts.Should().Equal(attempts);
            time.Sleeps.Sum().Should().Be(budgetMs);
            time.Attempts.Should().OnlyContain(t => t <= budgetMs);
        }

        [Fact]
        public void A_sleeper_that_overshoots_the_budget_gets_no_more_sleeps()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            var time = new RetryTime { Oversleep = 250 };
            var sharingViolation = new IOException("sharing violation", unchecked((int)0x80070020));
            Action act = () => Replace(P("profile.json"), 75, () => time.Elapsed, time.Sleep, () =>
            {
                time.Attempts.Add(time.Elapsed);
                throw sharingViolation;
            });

            act.Should().Throw<IOException>().Which.Should().BeSameAs(sharingViolation);
            time.Sleeps.Should().Equal(20);
            // A pending retry still gets its attempt after waking late, then stops.
            time.Attempts.Should().Equal(0L, 270L);
        }

        [Fact]
        public void Rename_attempt_time_counts_toward_the_sleep_budget()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            var time = new RetryTime();
            var sharingViolation = new IOException("sharing violation", unchecked((int)0x80070020));
            Action act = () => Replace(P("profile.json"), 75, () => time.Elapsed, time.Sleep, () =>
            {
                time.Attempts.Add(time.Elapsed);
                time.Elapsed += 17;
                throw sharingViolation;
            });

            act.Should().Throw<IOException>().Which.Should().BeSameAs(sharingViolation);
            time.Sleeps.Should().Equal(20, 21);
            time.Attempts.Should().Equal(0L, 37L, 75L);
        }

        private readonly struct NoOpMove : AtomicFile.IFileMove
        {
            public void Move() { }
        }

        // Delegate adapters belong to the fixtures; the production entry points use only value types.
        private readonly struct TestClock(Func<long> elapsed) : AtomicFile.IRetryClock
        {
            public long ElapsedMilliseconds => elapsed();
        }

        private readonly struct TestSleeper(Action<int> sleep) : AtomicFile.IRetrySleeper
        {
            public void Sleep(int milliseconds) => sleep(milliseconds);
        }

        private readonly struct TestMove(Action move) : AtomicFile.IFileMove
        {
            public void Move() => move();
        }

        private readonly struct TestOpen(string path, Func<FileStream> open, bool missingAttributes = false) : AtomicFile.IFileOpen
        {
            public FileStream Open() => open();
            public bool Exists() => !missingAttributes && File.Exists(path);
            public bool HasDirectoryEntry() => OperatingSystem.IsWindows() && WindowsAtomicRename.HasDirectoryEntry(path);
        }

        private readonly struct MissingAttributesOpen(string path, RetryTime time) : AtomicFile.IFileOpen
        {
            public bool Exists() => false;
            public bool HasDirectoryEntry() => OperatingSystem.IsWindows() && WindowsAtomicRename.HasDirectoryEntry(path);
            public FileStream Open()
            {
                time.Attempts.Add(time.Elapsed);
                if (time.Elapsed == 0)
                {
                    throw new FileNotFoundException("the name lookup resolved the replaced identity");
                }
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
        }

        private static void Replace(string target, int budgetMs, Func<long> elapsed, Action<int> sleep, Action move)
            => AtomicFile.Replace(target, budgetMs, new TestClock(elapsed), new TestSleeper(sleep), new TestMove(move));

        private static FileStream OpenRead(string path, int budgetMs, Func<long> elapsed, Action<int> sleep, Func<FileStream> open)
            => AtomicFile.OpenRead(path, budgetMs, new TestClock(elapsed), new TestSleeper(sleep), new TestOpen(path, open));

        private sealed class RetryTime
        {
            public long Elapsed;
            public int Oversleep;
            public readonly List<int> Sleeps = new();
            public readonly List<long> Attempts = new();

            public void Sleep(int milliseconds)
            {
                Sleeps.Add(milliseconds);
                Elapsed += milliseconds + Oversleep;
            }

            public void Replace(string temp, string target, int budgetMs)
                => AtomicFileTests.Replace(target, budgetMs, () => Elapsed, Sleep, () =>
                {
                    Attempts.Add(Elapsed);
                    AtomicFile.Replace(temp, target, 0);
                });

            public FileStream OpenRead(string path, int budgetMs = 70)
                => AtomicFileTests.OpenRead(path, budgetMs, () => Elapsed, Sleep, () =>
                {
                    Attempts.Add(Elapsed);
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                });
        }

        [Fact]
        public void A_zero_budget_tries_the_rename_once()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            string path = P("profile.json");
            AtomicFile.WriteAllText(path, "one");

            using var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            string temp = P("profile.tmp");
            File.WriteAllText(temp, "two");

            var time = new RetryTime();
            Action act = () => time.Replace(temp, path, 0);

            act.Should().Throw<Exception>();
            time.Sleeps.Should().BeEmpty();
            time.Attempts.Should().Equal(0L);
            File.ReadAllText(path).Should().Be("one");
        }

        [Fact]
        public void OpenRead_retries_a_sharing_violation_only_for_its_budget_and_a_missing_file_at_once()
        {
            if (!OperatingSystem.IsWindows())
            {
                return; // an exclusive lock only blocks readers on Windows
            }

            string path = P("locked.xml");
            File.WriteAllText(path, "x");

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {

                var time = new RetryTime();
                Action locked = () => time.OpenRead(path, 45).Dispose();

                locked.Should().Throw<IOException>();
                time.Sleeps.Should().Equal(10, 10, 10, 10, 5);
                time.Attempts.Should().Equal(0L, 10L, 20L, 30L, 40L, 45L);
            }

            var missing = new RetryTime();
            File.WriteAllText(P("nothing.xml.pending"), "not committed");

            Action act = () => missing.OpenRead(P("nothing.xml")).Dispose();

            act.Should().Throw<FileNotFoundException>();
            missing.Sleeps.Should().BeEmpty();
            missing.Attempts.Should().Equal(0L);
        }

        [Fact]
        public void A_read_only_target_fails_at_once_instead_of_retrying()
        {
            if (!OperatingSystem.IsWindows())
            {
                return; // elsewhere a rename over a read-only file succeeds
            }

            string path = P("settings.json");
            AtomicFile.WriteAllText(path, "one");
            File.SetAttributes(path, FileAttributes.ReadOnly);

            try
            {
                string temp = P("readonly.tmp");
                File.WriteAllText(temp, "two");
                var time = new RetryTime();
                Action replace = () => time.Replace(temp, path, 200);
                replace.Should().Throw<UnauthorizedAccessException>();
                time.Sleeps.Should().BeEmpty();
                time.Attempts.Should().Equal(0L);
                File.Delete(temp);
                Action act = () => AtomicFile.WriteAllText(path, "two");

                act.Should().Throw<Exception>();
                File.ReadAllText(path).Should().Be("one");
                Directory.GetFiles(_dir).Should().ContainSingle();
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }

        [Fact]
        public void A_missing_directory_is_a_permanent_error()
        {
            string temp = P("t.tmp");
            File.WriteAllText(temp, "x");

            var time = new RetryTime();
            Action act = () => time.Replace(temp, P("nodir/x.json"), 200);

            act.Should().Throw<Exception>();
            time.Sleeps.Should().BeEmpty();
            time.Attempts.Should().Equal(0L);
        }

        [Fact]
        public void A_stream_whose_replace_fails_logs_and_gives_up_without_throwing()
        {
            string path = P("target");
            Directory.CreateDirectory(path);

            using (var stream = AtomicFile.OpenWrite(path))
            {
                stream.Write(new byte[] { 1 });
                stream.Commit();
            }

            Directory.Exists(path).Should().BeTrue();
            Directory.GetFiles(_dir).Should().BeEmpty("the temp is removed");
        }

        [Fact]
        public void Concurrent_writers_and_a_reader_only_ever_see_whole_files()
        {
            string path = P("lastcharacter.json");
            AtomicFile.WriteAllText(path, new string('0', 30000));
            using var stop = new CancellationTokenSource();
            int torn = 0, reads = 0;

            var reader = Bg(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    string text = AtomicFile.ReadAllText(path);
                    Interlocked.Increment(ref reads);

                    if (text.Length != 30000 || text.Any(c => c != text[0]))
                    {
                        Interlocked.Increment(ref torn);
                    }

                }
            });

            var writers = Enumerable.Range(1, 4).Select(w => Bg(() =>
            {
                for (int i = 0; i < 40; i++)
                {
                    AtomicFile.WriteAllText(path, new string((char)('a' + w), 30000), 10000);
                }
            })).ToArray();

            Task.WaitAll(writers);
            stop.Cancel();
            reader.Wait();

            torn.Should().Be(0);
            reads.Should().BeGreaterThan(0);
            AtomicFile.ReadAllText(path).Should().MatchRegex("^[b-e]{30000}$");

            Directory.GetFiles(_dir).Should().ContainSingle();
        }

        [Fact]
        public void XmlTextWriter_over_OpenWrite_commits_on_dispose_and_LoadXml_reads_it()
        {
            string path = P("infobar.xml");

            var atomic = AtomicFile.OpenWrite(path);

            using (var xml = new XmlTextWriter(atomic, System.Text.Encoding.UTF8))
            {
                xml.WriteStartDocument(true);
                xml.WriteStartElement("infos");
                xml.WriteEndElement();
                xml.WriteEndDocument();
                xml.Flush();
                atomic.Commit();
            }

            var doc = new XmlDocument();
            AtomicFile.LoadXml(doc, path);

            doc.DocumentElement.Name.Should().Be("infos");
            Directory.GetFiles(_dir).Should().ContainSingle();
        }

        [Fact]
        public void CreateText_commits_on_dispose()
        {
            string path = P("chair.txt");

            using (var w = AtomicFile.CreateText(path, out var atomic))
            {
                w.WriteLine("1,2");
                w.Flush();
                atomic.Commit();
            }

            AtomicFile.ReadAllText(path).Should().Be("1,2" + Environment.NewLine);
        }

        [Fact]
        public void AppendAllText_creates_the_file_and_keeps_lines_apart_without_leaving_a_temp()
        {
            string path = P("user_markers.usr");

            AtomicFile.AppendAllText(path, "1,2,0,a,,blue,3\n");
            File.AppendAllText(path, "4,5,0,b,,blue,3"); // an old appender that left no line end
            AtomicFile.AppendAllText(path, "6,7,0,c,,blue,3\n");

            File.ReadAllLines(path).Should().Equal("1,2,0,a,,blue,3", "4,5,0,b,,blue,3", "6,7,0,c,,blue,3");
            Directory.GetFiles(_dir).Should().ContainSingle();
        }

        [Fact]
        public void Update_hands_the_transform_the_current_text_and_a_null_result_leaves_the_file_alone()
        {
            string path = P("list.txt");
            string seen = null;

            AtomicFile.Update(path, text => { seen = text; return "a\n"; });
            seen.Should().BeEmpty("a missing file reads as empty");

            AtomicFile.Update(path, text => { seen = text; return null; });
            seen.Should().Be("a\n");
            File.ReadAllText(path).Should().Be("a\n");
            Directory.GetFiles(_dir).Should().ContainSingle();
        }

        [Fact]
        public void Replacing_a_file_keeps_its_unix_permissions()
        {
            if (OperatingSystem.IsWindows())
            {
                return; // no unix modes
            }

            string path = P("settings.json");
            File.WriteAllText(path, "one");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            AtomicFile.WriteAllText(path, "two");

            File.ReadAllText(path).Should().Be("two");
            File.GetUnixFileMode(path).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        [Fact]
        public void OpenRead_shares_with_writers_and_deleters()
        {
            string path = P("shared.txt");
            File.WriteAllText(path, "x");

            using var reader = AtomicFile.OpenRead(path);
            using var second = AtomicFile.OpenRead(path);

            using (var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                writer.WriteByte((byte)'y');
            }

            File.Delete(path);

            File.Exists(path).Should().BeFalse();
        }

        [Fact]
        public void Pack_style_read_only_handles_coexist_and_refuse_writers()
        {
            // PackAssets opens pages with File.OpenHandle (read, FileShare.Read): any number of instances can read one pack
            string path = P("page0.bin");
            File.WriteAllBytes(path, new byte[64]);

            using SafeFileHandle a = File.OpenHandle(path);
            using SafeFileHandle b = File.OpenHandle(path);

            if (OperatingSystem.IsWindows())
            {
                Action write = () => new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose();
                write.Should().Throw<IOException>();
            }

            RandomAccess.GetLength(a).Should().Be(64);
            RandomAccess.GetLength(b).Should().Be(64);
        }

        [Fact]
        public void LogFile_names_carry_the_process_id_so_instances_started_together_do_not_share_a_file()
        {
            using var log = new LogFile(_dir, "packets.log");

            Path.GetFileName(log.ToString()).Should().EndWith($"_{Environment.ProcessId}_packets.log");

            log.Write("hello");
        }
    }
}
