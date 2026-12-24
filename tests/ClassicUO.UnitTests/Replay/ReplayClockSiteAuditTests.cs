#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class ReplayClockSiteAuditTests
{
    [Fact]
    public void InventoryCoversEveryAmbientClockAndRngRead()
    {
        string root = Ecs.WriteSiteScanner.FindRepoRoot();
        var sites = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Split(Path.DirectorySeparatorChar).Any(v => v is "obj" or "bin"))
            .SelectMany(p => Scan(File.ReadAllText(p)).Select(s => Path.GetRelativePath(root, p).Replace((char)92, '/') + "|" + s))
            .Order(StringComparer.Ordinal).ToArray();
        string inventory = Path.Combine(root, "tests/ClassicUO.UnitTests/Replay/ReplayClockSites.txt");
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "replay-clock-sites-actual.txt"), sites);
        Assert.True(File.Exists(inventory), "Every clock/RNG call site needs a reviewed semantic, resource, telemetry or excluded-path classification");
        var rows = File.ReadAllLines(inventory).Where(s => s.Length != 0 && !s.StartsWith('#')).Select(s => s.Split('|', 3)).ToArray();
        Assert.All(rows, r => { Assert.Equal(3, r.Length); Assert.Contains(r[0], new[] { "semantic", "resource", "telemetry", "excluded" }); Assert.True(r[1].Length >= 30); });
        Assert.Equal(sites, rows.Select(r => r[2]).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void UnregisteredAmbientReadRejectedAndAllConditionalBranchesAreScanned()
    {
        const string source = "class C { void F() {\n#if CUO_DEVTOOLS\nvar a = Environment.TickCount64;\n#else\nvar b = System.Diagnostics.Stopwatch.GetTimestamp();\n#endif\n// DateTime.UtcNow\nvar e = time.Total; var f = time.Elapsed;\nvar c = RandomHelper.GetValue(); var d = SDL_GetTicksNS(); } }";
        var sites = Scan(source).ToArray();
        Assert.Equal(6, sites.Length);
        Assert.Contains(sites, s => s.Contains("TickCount64")); Assert.Contains(sites, s => s.Contains("GetTimestamp"));
        Assert.Contains(sites, s => s.Contains("RandomHelper.GetValue"));
        Assert.Contains("F|time.Total", sites); Assert.Contains("F|time.Elapsed", sites);
        Assert.DoesNotContain(sites, s => s.Contains("UtcNow"));
    }

    internal static IEnumerable<string> Scan(string source)
    {
        // Audit both sides of every conditional, including nodev/platform fallbacks. Comments and literal text stay trivia.
        string allBranches = Regex.Replace(source, @"(?m)^\s*#.*$", m => new string(' ', m.Length));
        var tree = CSharpSyntaxTree.ParseText(allBranches);
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            if (node is MemberAccessExpressionSyntax member)
            {
                string receiver = member.Expression.ToString(), name = member.Name.Identifier.ValueText;
                bool clock = name is "GetTimestamp" or "GetElapsedTime" or "StartNew" or "Elapsed" or "ElapsedTicks" or "ElapsedMilliseconds" or
                    "TickCount" or "TickCount64" or "SDL_GetTicks" or "SDL_GetTicks64" or "SDL_GetTicksNS" or "SDL_GetPerformanceCounter" or "TotalGameTime" or "ElapsedGameTime" ||
                    name == "Total" && receiver != "ResGumps"; // FrameTime; the other is a text
                bool date = name is "Now" or "UtcNow" or "Today" && (receiver.EndsWith("DateTime") || receiver.EndsWith("DateTimeOffset"));
                bool rng = receiver.EndsWith("RandomHelper") || receiver.Contains("Random.Shared") || receiver.EndsWith("Random") && name == "Shared";
                if (!clock && !date && !rng) continue;
            }
            else if (node is InvocationExpressionSyntax { Expression: IdentifierNameSyntax native } && native.Identifier.ValueText is
                "SDL_GetTicks" or "SDL_GetTicks64" or "SDL_GetTicksNS" or "SDL_GetPerformanceCounter" or "GetTimestamp") { }
            else if (node is ObjectCreationExpressionSyntax creation && creation.Type.ToString() is "Random" or "System.Random") { }
            else continue;
            string owner = node.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault(m => m is BaseMethodDeclarationSyntax or PropertyDeclarationSyntax or FieldDeclarationSyntax) switch
            {
                MethodDeclarationSyntax m => m.Identifier.ValueText,
                ConstructorDeclarationSyntax c => c.Identifier.ValueText + ".ctor",
                PropertyDeclarationSyntax p => p.Identifier.ValueText,
                FieldDeclarationSyntax f => string.Join(",", f.Declaration.Variables.Select(v => v.Identifier.ValueText)),
                _ => "<initializer>"
            };
            yield return owner + "|" + string.Concat(node.DescendantTokens().Select(t => t.Text));
        }
    }
}
#endif
