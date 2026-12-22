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
    // The seam: only ClassicUO.Ecs knows which library stores the records. Everything else uses Records and RecordQueries.
    // The scans read tokens, so comments may speak of the library.
    public class SeamTests
    {
        private const string LIBRARY = "Friflo";

        private static readonly string[] _allowed =
        {
            "src/ClassicUO.Ecs/",
            "tests/ClassicUO.UnitTests/Ecs/RecordStoreModelTests.cs", // the own store against the library as the reference
        };

        // the library's members on a handle, a store or a query. The handle is an alias of the library's type, so these
        // compile without naming the library; the own store's handle has none of them. Query, Revision, Chunks and Components
        // are left out: other code has members of those names.
        private static readonly HashSet<string> _members = new HashSet<string>
        {
            "GetComponent", "TryGetComponent", "HasComponent", "AddComponent", "RemoveComponent", "AddTag", "RemoveTag",
            "CreateEntity", "DeleteEntity", "GetEntityById", "AllTags", "AllComponents", "ComponentIndex", "EntityStore",
            "ArchetypeQuery", "Archetype",
        };

        private static IEnumerable<(string File, SyntaxToken Token)> Tokens(Func<string, bool> mayHold)
        {
            string root = WriteSiteScanner.FindRepoRoot();

            foreach (string top in new[] { "src", "tests" })
            {
                foreach (string path in Directory.EnumerateFiles(Path.Combine(root, top), "*.cs", SearchOption.AllDirectories))
                {
                    string file = Path.GetRelativePath(root, path).Replace('\\', '/');

                    if (file.Contains("/obj/") || file.Contains("/bin/") || _allowed.Any(a => file.StartsWith(a, StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    string text = File.ReadAllText(path);

                    if (!mayHold(text))
                    {
                        continue;
                    }

                    // both sides of the devtools and replay audit blocks
                    foreach (string[] symbols in new[] { new[] { "CUO_DEVTOOLS", "CUO_REPLAY_POOL_AUDIT", "DEBUG" }, Array.Empty<string>() })
                    {
                        SyntaxTree tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: symbols));

                        foreach (SyntaxToken token in tree.GetRoot().DescendantTokens())
                        {
                            yield return (file, token);
                        }
                    }
                }
            }
        }

        private static string Where(string file, SyntaxToken token) =>
            $"{file}:{token.GetLocation().GetLineSpan().StartLinePosition.Line + 1} {token.Text}";

        [Fact]
        public void No_File_Outside_ClassicUO_Ecs_Names_Friflo()
        {
            string[] found = Tokens(text => text.Contains(LIBRARY, StringComparison.Ordinal))
                .Where(t => t.Token.Text == LIBRARY || t.Token.Text.Contains(LIBRARY + ".", StringComparison.Ordinal))
                .Select(t => Where(t.File, t.Token)).Distinct().ToArray();

            Assert.True(found.Length == 0, string.Join(Environment.NewLine, found));
        }

        [Fact]
        public void No_File_Outside_ClassicUO_Ecs_Uses_The_Librarys_Members()
        {
            // the seam has AddTag and RemoveTag of its own
            string[] found = Tokens(text => _members.Any(m => text.Contains(m, StringComparison.Ordinal)))
                .Where(t => t.Token.IsKind(SyntaxKind.IdentifierToken) && _members.Contains(t.Token.ValueText)
                    && !(t.Token.GetPreviousToken().IsKind(SyntaxKind.DotToken) && t.Token.GetPreviousToken().GetPreviousToken().ValueText == "Records"))
                .Select(t => Where(t.File, t.Token)).Distinct().ToArray();

            Assert.True(found.Length == 0, string.Join(Environment.NewLine, found));
        }

        [Fact]
        public void Only_ClassicUO_Ecs_Knows_Which_Store_Runs()
        {
            const string SYMBOL = "CUO_OWN_" + "RECORDS";
            string root = WriteSiteScanner.FindRepoRoot();
            string[] found = new[] { "src", "tests" }
                .SelectMany(top => Directory.EnumerateFiles(Path.Combine(root, top), "*.cs", SearchOption.AllDirectories))
                .Select(path => (Path: path, File: Path.GetRelativePath(root, path).Replace('\\', '/')))
                .Where(f => !f.File.Contains("/obj/") && !f.File.Contains("/bin/") && !f.File.StartsWith("src/ClassicUO.Ecs/", StringComparison.Ordinal))
                .Where(f => File.ReadAllText(f.Path).Contains(SYMBOL, StringComparison.Ordinal))
                .Select(f => f.File).ToArray();

            Assert.True(found.Length == 0, string.Join(Environment.NewLine, found));
        }
    }
}
