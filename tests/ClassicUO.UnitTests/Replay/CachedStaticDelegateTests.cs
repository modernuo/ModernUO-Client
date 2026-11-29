#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class CachedStaticDelegateTests
{
    [Fact]
    public void ReviewedCacheSurvivesUnrelatedMethodEditsAndRejectsWrongDelegate()
    {
        string previousName = null;
        foreach (string extra in new[] { "", "public static Func<int> Earlier() => static () => 0;" })
        {
            var owner = Compile(extra + "public static Func<int> Reviewed() => static () => 42; public static Func<int> Unclassified() => static () => 43;");
            var cache = Assert.Single(CachedStaticDelegate.Find(owner, "Reviewed", 1));
            if (previousName != null) Assert.NotEqual(previousName, cache.Field.Name);
            previousName = cache.Field.Name;
            var rule = new AllowedStaticChange(cache.Field, cache.Target, "reviewed stateless cache");
            Assert.Null(cache.Field.GetValue(null)); // Resolution must not warm up the lambda.
            var check = rule.Capture();
            var good = (Func<int>)owner.GetMethod("Reviewed").Invoke(null, null);
            Assert.Equal(42, good());
            check();
            var replacement = Delegate.CreateDelegate(typeof(Func<int>), good.Target, good.Method);
            var wrong = owner.GetMethod("Unclassified").Invoke(null, null);
            Assert.NotEqual(cache.Field, Assert.Single(CachedStaticDelegate.Find(owner, "Unclassified", 1)).Field);
            var initialized = rule.Capture();
            initialized();
            cache.Field.SetValue(null, replacement);
            Assert.ThrowsAny<Exception>(initialized); // Same method, different initialized identity.
            cache.Field.SetValue(null, good);
            cache.Field.SetValue(null, wrong);
            Assert.ThrowsAny<Exception>(check); // Cold caches cannot retain a different callback.
            cache.Field.SetValue(null, good);
            check();
        }
    }

    [Fact]
    public void NewCacheInReviewedMethodRequiresClassification()
    {
        var owner = Compile("public static Func<int> Reviewed(bool choice) => choice ? static () => 42 : static () => 43;");
        var error = Assert.Throws<InvalidOperationException>(() => CachedStaticDelegate.Find(owner, "Reviewed", 1));
        Assert.Contains("CacheOwner.Reviewed: expected 1, found 2", error.Message);
    }

    private static Type Compile(string methods)
    {
        string root = Path.Combine(Environment.GetEnvironmentVariable("CUO_REPLAY_TEST_OUTPUT") ?? Path.GetTempPath(), "cache-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string name = "CacheProbe" + Guid.NewGuid().ToString("N");
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create(name,
            new[] { CSharpSyntaxTree.ParseText("using System; public static class CacheOwner { " + methods + " }") }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        string path = Path.Combine(root, name + ".dll");
        var emit = compilation.Emit(path);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return Assembly.LoadFrom(path).GetType("CacheOwner", true);
    }
}
#endif
