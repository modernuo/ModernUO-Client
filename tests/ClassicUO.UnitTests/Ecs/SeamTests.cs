// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // The seam: the client reaches the record store through Records and RecordQueries only (Records.cs), so that the store can
    // change without it. The compiler does not refuse the store's own members, which are public.
    public class SeamTests
    {
        [Fact]
        public void The_Client_Does_Not_Reach_Past_Records_To_The_Store()
        {
            string root = WriteSiteScanner.FindRepoRoot();
            string[] found = Directory.EnumerateFiles(Path.Combine(root, "src", "ClassicUO.Client"), "*.cs", SearchOption.AllDirectories)
                .Select(path => (Path: path, File: Path.GetRelativePath(root, path).Replace('\\', '/')))
                .Where(f => !f.File.Contains("/obj/") && !f.File.Contains("/bin/"))
                .SelectMany(f => Find(File.ReadAllText(f.Path)).Select(line => $"{f.File}:{line}")).ToArray();

            Assert.True(found.Length == 0, string.Join(Environment.NewLine, found));
        }

        [Theory]
        [InlineData("ushort Hue(Record r) => RecordStore.Get<Hue>(r).Value;", true)]
        [InlineData("void Make() { var s = new RecordStore(); }", true)]
        [InlineData("bool Gone(ClassicUO.Ecs.Own.Record r) => false;", true)]
        [InlineData("RecordStore _store; ushort Hue(Record r) => Records.Get<Hue>(r).Value; // RecordStore.Get", false)]
        public void The_Scan_Finds_The_Ways_Past_It(string member, bool past) => Assert.Equal(past, Find($"class C {{ {member} }}").Any());

        // the lines that name the store's namespace, make a store or use a static member of it; both sides of the devtools blocks
        private static IEnumerable<string> Find(string text)
        {
            if (!text.Contains("RecordStore", StringComparison.Ordinal) && !text.Contains("Own", StringComparison.Ordinal))
            {
                return Array.Empty<string>();
            }

            return new[] { new[] { "CUO_DEVTOOLS", "CUO_REPLAY_POOL_AUDIT", "DEBUG" }, Array.Empty<string>() }
                .SelectMany(symbols => CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: symbols)).GetRoot().DescendantTokens())
                .Where(t => t.ValueText == "RecordStore" && (t.GetNextToken().IsKind(SyntaxKind.DotToken) || t.GetPreviousToken().IsKind(SyntaxKind.NewKeyword))
                    || t.ValueText == "Own" && t.GetPreviousToken().IsKind(SyntaxKind.DotToken) && t.GetPreviousToken().GetPreviousToken().ValueText == "Ecs")
                .Select(t => $"{t.GetLocation().GetLineSpan().StartLinePosition.Line + 1} {t.Parent}").Distinct();
        }
    }
}
