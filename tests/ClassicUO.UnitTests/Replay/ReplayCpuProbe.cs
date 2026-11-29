#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

internal static class ReplayCpuProbe
{
    internal static void Run(Type type, string method, params (string Key, string Value)[] environment)
    {
        string output = Environment.GetEnvironmentVariable("CUO_REPLAY_TEST_OUTPUT") ?? Path.GetTempPath();
        string root = Path.Combine(output, "static-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "probe-method.txt"), type.FullName + "." + method);
        const string program = "using System; using System.Reflection; public static class Entry { public static int Main(string[] a) { try { Assembly.LoadFrom(a[0]).GetType(a[1]).GetMethod(a[2]).Invoke(null, null); return 0; } catch (Exception e) { Console.Error.WriteLine(e); return 1; } } }";
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
            .Select(f => MetadataReference.CreateFromFile(f));
        var compilation = CSharpCompilation.Create("ReplayStaticProbe", new[] { CSharpSyntaxTree.ParseText(program) }, refs,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication));
        string assembly = Path.Combine(root, "ReplayStaticProbe.dll");
        using (var stream = File.Create(assembly))
        {
            var emit = compilation.Emit(stream);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        }
        File.Copy(Path.Combine(AppContext.BaseDirectory, "ClassicUO.UnitTests.runtimeconfig.json"),
            Path.Combine(root, "ReplayStaticProbe.runtimeconfig.json"));
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment["DOTNET_GCHeapHardLimit"] = "0x200000000";
        start.Environment["CUO_FRAMESTATS"] = "1";
        start.Environment["CUO_FRAMESTATS_PHASES"] = "1";
        start.Environment["CUO_POOL_AUDIT"] = "1";
        start.Environment["CUO_REPLAY_PROBE_OUTPUT"] = root;
        foreach (var entry in environment) start.Environment[entry.Key] = entry.Value;
        start.ArgumentList.Add(assembly);
        start.ArgumentList.Add(type.Assembly.Location);
        start.ArgumentList.Add(type.FullName);
        start.ArgumentList.Add(method);
        using var process = Process.Start(start);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        bool done = process.WaitForExit(120000);
        if (!done) process.Kill(true);
        Assert.True(done, "CPU static-state probe timed out: " + root);
        string diagnostic = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(root, "probe.log"), diagnostic);
        Assert.True(process.ExitCode == 0, root + Environment.NewLine + diagnostic);
    }
}
#endif
