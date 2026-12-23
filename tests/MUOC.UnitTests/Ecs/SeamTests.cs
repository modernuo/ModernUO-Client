using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace MUOC.UnitTests.Ecs
{
    // The seam: the client reaches the record store through Records and RecordQueries only (Records.cs), so that the store can
    // change without it, and so that WorldMirror's tables stay in step with the records. The store's members are internal, so
    // the compiler refuses the rest.
    public class SeamTests
    {
        [Fact]
        public void The_Store_Has_No_Public_Member()
        {
            const BindingFlags ALL = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

            Assert.Empty(typeof(MUOC.Ecs.Own.RecordStore).GetMembers(ALL).Select(m => m.ToString()));
        }

        [Fact]
        public void Only_The_Tests_See_The_Internals() =>
            Assert.Equal(new[] { "MUOC.UnitTests" }, typeof(Records).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Select(a => a.AssemblyName));

        // each compiled as an assembly of its own, as the client is
        [Theory]
        [InlineData("static void M(WorldMirror mirror) => mirror.Store.Clear();", false)]
        [InlineData("static object M(WorldMirror mirror) => mirror.Store.Count;", false)]
        [InlineData("static object M(RecordStore store) => store.Create();", false)]
        [InlineData("static object M() => new RecordStore();", false)]
        [InlineData("static ushort M(Record r) => RecordStore.Get<Hue>(r).Value;", false)]
        [InlineData("static void M(Record r) => RecordStore.Delete(r);", false)]
        [InlineData("static object M(WorldMirror mirror) => Records.Create(mirror.Store);", true)]
        [InlineData("static ushort M(Record r) => Records.Get<Hue>(r).Value;", true)]
        public void The_Compiler_Refuses_The_Ways_Past_It(string member, bool allowed)
        {
            string source = "using MUOC.Ecs; using Record = MUOC.Ecs.Own.Record; using RecordStore = MUOC.Ecs.Own.RecordStore; " +
                $"static class C {{ {member} }}";
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
            Diagnostic[] errors = CSharpCompilation.Create("Caller", new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)) }, references,
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                .GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();

            if (allowed)
            {
                Assert.Empty(errors);
            }
            else
            {
                // not a member, not accessible, or no such constructor: nothing else may be wrong with the line
                Assert.NotEmpty(errors);
                Assert.All(errors, e => Assert.Contains(e.Id, new[] { "CS0117", "CS0122", "CS1061", "CS1729" }));
            }
        }
    }
}
