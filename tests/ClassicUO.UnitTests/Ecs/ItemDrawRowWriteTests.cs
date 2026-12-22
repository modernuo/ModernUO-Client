// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // In the own store's build an ItemDrawRow of a record is a view of its slot: a whole row assigned through a ref, or a write
    // to its Bits, would overwrite the record's tags, serial and stamp without an error (Components.cs). Records.Set is the way
    // to write a row. This reads the sources as that build compiles them.
    public class ItemDrawRowWriteTests
    {
        private const string ROW = "ItemDrawRow";

        // a member of the store in every build, and the variants of the client
        private static readonly string[][] _symbols = { new[] { "CUO_OWN_" + "RECORDS", "CUO_DEVTOOLS" }, new[] { "CUO_OWN_" + "RECORDS" } };

        [Fact]
        public void No_Source_Writes_A_Whole_Row_Or_Its_Bits_Through_A_Ref()
        {
            string root = WriteSiteScanner.FindRepoRoot();
            string[] found = new[] { "src", "tests" }
                .SelectMany(top => Directory.EnumerateFiles(Path.Combine(root, top), "*.cs", SearchOption.AllDirectories))
                .Select(path => (Path: path, File: Path.GetRelativePath(root, path).Replace('\\', '/')))
                .Where(f => !f.File.Contains("/obj/") && !f.File.Contains("/bin/"))
                .Select(f => (f.File, Text: File.ReadAllText(f.Path)))
                .Where(f => f.Text.Contains(ROW, StringComparison.Ordinal))
                .SelectMany(f => _symbols.SelectMany(s => Find(f.Text, s)).Distinct().Select(line => $"{f.File}:{line}")).ToArray();

            Assert.True(found.Length == 0, string.Join(Environment.NewLine, found));
        }

        [Theory]
        [InlineData("Records.Get<ItemDrawRow>(e) = row;", true)]
        [InlineData("Records.GetCold<ClassicUO.Ecs.ItemDrawRow>(e) = row;", true)]
        [InlineData("data.Get<ItemDrawRow>() = default;", true)]
        [InlineData("Records.Get<ItemDrawRow>(e).Bits |= 1;", true)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); r = row;", true)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); r.Bits = 1;", true)]
        [InlineData("ref var r = ref data.Get<ItemDrawRow>(); r.Bits++;", true)]
        [InlineData("ref var r = ref data.Get<ItemDrawRow>(); Records.TryGet(e, out r);", true)]
        [InlineData("Records.TryGet(e, out Records.Get<ItemDrawRow>(e));", true)]
        [InlineData("Interlocked.Or(ref Records.Get<ItemDrawRow>(e).Bits, 1);", true)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); Set(ref r.Bits);", true)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); ref byte b = ref r.Bits; b = 1;", true)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); (r, n) = (row, 1);", true)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); (n, (r.Bits, m)) = (1, (2, 3));", true)]
        [InlineData("(Records.Get<ItemDrawRow>(e), n) = (row, 1);", true)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); (r.Hue, n) = (1, 2); Set(ref r.Hue); Use(in r.Bits); Set(ref r);", false)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); (n, m) = (r.Bits, 1);", false)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); r.Hue = 1;", false)]
        [InlineData("ref ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); r = ref Records.Get<ItemDrawRow>(f);", false)]
        [InlineData("Records.Get<ItemDrawRow>(e).Graphic = 1;", false)]
        [InlineData("var r = new ItemDrawRow { Bits = 1 }; r.Bits = 2; r = default; Records.Set(e, r);", false)]
        [InlineData("ref readonly ItemDrawRow r = ref Records.Get<ItemDrawRow>(e); if (r.Bits == 1) { }", false)]
        public void The_Scan_Sees_The_Writes(string code, bool bad)
        {
            Assert.Equal(bad, Find("class C { void M() { " + code + " } }", Array.Empty<string>()).Any());
        }

        [Theory]
        [InlineData("void M(ref ItemDrawRow r) { r = default; }", true)]
        [InlineData("void M(ref ItemDrawRow r) { r.Bits = 1; }", true)]
        [InlineData("void M(ref ItemDrawRow r) { r.X = 1; }", false)]
        [InlineData("void M(ItemDrawRow r) { r = default; }", false)]
        public void The_Scan_Sees_Ref_Parameters(string method, bool bad)
        {
            Assert.Equal(bad, Find("class C { " + method + " }", Array.Empty<string>()).Any());
        }

        private static IEnumerable<string> Find(string text, string[] symbols)
        {
            SyntaxNode root = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: symbols)).GetRoot();

            foreach (SyntaxNode node in root.DescendantNodes())
            {
                if (Written(node).Any(IsRowOrBits))
                {
                    yield return $"{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1} {node}";
                }
            }
        }

        // what the node writes, or hands out by a ref that can write; a whole row passed by ref is looked at where the
        // parameter is
        private static IEnumerable<ExpressionSyntax> Written(SyntaxNode node) => node switch
        {
            AssignmentExpressionSyntax a when a.Right is not RefExpressionSyntax => Targets(a.Left),
            PrefixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.PreIncrementExpression) || p.IsKind(SyntaxKind.PreDecrementExpression) => new[] { p.Operand },
            PostfixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.PostIncrementExpression) || p.IsKind(SyntaxKind.PostDecrementExpression) => new[] { p.Operand },
            ArgumentSyntax g when g.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) || g.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) && IsBits(g.Expression) => new[] { g.Expression },
            RefExpressionSyntax r when IsBits(r.Expression) => new[] { r.Expression },
            _ => Array.Empty<ExpressionSyntax>()
        };

        private static IEnumerable<ExpressionSyntax> Targets(ExpressionSyntax left) =>
            left is TupleExpressionSyntax tuple ? tuple.Arguments.SelectMany(a => Targets(a.Expression)) : new[] { left };

        private static bool IsBits(ExpressionSyntax expression) => expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Bits" };

        private static bool IsRowOrBits(ExpressionSyntax written) => IsRowRef(IsBits(written) ? ((MemberAccessExpressionSyntax)written).Expression : written);

        // a Get<ItemDrawRow>(...), or the name of a ref local or a ref parameter of the type in the same member
        private static bool IsRowRef(ExpressionSyntax expression)
        {
            if (expression is InvocationExpressionSyntax call)
            {
                return NamesRowGet(call);
            }

            if (expression is not IdentifierNameSyntax name)
            {
                return false;
            }

            SyntaxNode member = name.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault();

            return member != null && member.DescendantNodes().Any(n => n switch
            {
                ParameterSyntax p => p.Identifier.ValueText == name.Identifier.ValueText && p.Modifiers.Any(SyntaxKind.RefKeyword) && IsRow(p.Type),
                VariableDeclaratorSyntax v => v.Identifier.ValueText == name.Identifier.ValueText && v.Parent is VariableDeclarationSyntax { Type: RefTypeSyntax type }
                    && (IsRow(type.Type) || v.Initializer?.Value is RefExpressionSyntax { Expression: InvocationExpressionSyntax get } && NamesRowGet(get)),
                _ => false
            });
        }

        private static bool NamesRowGet(InvocationExpressionSyntax call) =>
            call.Expression.DescendantNodesAndSelf().OfType<GenericNameSyntax>().Any(g => g.Identifier.ValueText.StartsWith("Get", StringComparison.Ordinal) && g.TypeArgumentList.Arguments.Any(IsRow));

        private static bool IsRow(TypeSyntax type) => type is IdentifierNameSyntax { Identifier.ValueText: ROW } or QualifiedNameSyntax { Right.Identifier.ValueText: ROW };
    }
}
