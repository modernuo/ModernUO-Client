// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ClassicUO.UnitTests.TestSupport
{
    /// <summary>Runs a static method of this assembly in a process of its own, on that process's main thread, for state that
    /// belongs to a process.</summary>
    internal static class ChildProcess
    {
        private const string Program = """
            using System;
            using System.Reflection;
            public static class Entry
            {
                public static int Main(string[] args)
                {
                    try
                    {
                        Assembly.LoadFrom(args[0]).GetType(args[1], true).GetMethod(args[2], BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, null);
                        return 0;
                    }
                    catch (Exception e)
                    {
                        Console.Error.WriteLine(e);
                        return 1;
                    }
                }
            }
            """;

        /// <summary>Fails the test, with what the child wrote, when the method throws or does not end in time.</summary>
        /// <returns>What the child wrote.</returns>
        public static string Run(Type type, string method, IReadOnlyDictionary<string, string> environment, TimeSpan limit, int exitCode = 0)
        {
            string folder = Directory.CreateTempSubdirectory("cuo-child-").FullName;

            try
            {
                string entry = Path.Combine(folder, "ChildEntry.dll");
                var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
                    .Select(file => MetadataReference.CreateFromFile(file));
                var emitted = CSharpCompilation.Create("ChildEntry", [CSharpSyntaxTree.ParseText(Program)], references,
                    new CSharpCompilationOptions(OutputKind.ConsoleApplication)).Emit(entry);
                Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
                File.Copy(Path.Combine(AppContext.BaseDirectory, "ClassicUO.UnitTests.runtimeconfig.json"),
                    Path.Combine(folder, "ChildEntry.runtimeconfig.json"));

                var start = new ProcessStartInfo("dotnet", [entry, type.Assembly.Location, type.FullName, method])
                {
                    WorkingDirectory = folder, CreateNoWindow = true, UseShellExecute = false,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };

                foreach (var (name, value) in environment)
                {
                    start.Environment[name] = value;
                }

                using Process process = Process.Start(start);
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                bool ended = process.WaitForExit(limit);

                if (!ended)
                {
                    process.Kill(true);
                    process.WaitForExit();
                }

                string text = output.GetAwaiter().GetResult() + errors.GetAwaiter().GetResult();
                Assert.True(ended, $"{method} did not end within {limit.TotalSeconds} s: {text}");
                Assert.True(process.ExitCode == (OperatingSystem.IsWindows() ? exitCode : exitCode & 0xFF), $"{method} ended with {process.ExitCode}: {text}");

                return text;
            }
            finally
            {
                // a folder that cannot go, say with a file still held, stays: an error from here would replace the test's own
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"{folder} was not deleted: {e.Message}");
                }
            }
        }
    }
}
