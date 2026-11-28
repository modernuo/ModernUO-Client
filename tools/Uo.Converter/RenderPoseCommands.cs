using ClassicUO.Utility;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>Narrow early CLI route: pose/profile stages never clear a pack or require an install.</summary>
public static class RenderPoseCommands
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        int onlyAt = System.Array.IndexOf(args, "--only");
        string[] stages = onlyAt >= 0 && onlyAt + 1 < args.Length ? args[onlyAt + 1].Split(',').Select(s => s.Trim().ToLowerInvariant()).ToArray() : [];
        bool draft = args.Contains("--draft-render-metadata"), selected = stages.Any(s => s is "render-poses" or "render-profiles");
        bool exportVisual = args.Contains("--export-render-visual-defaults");
        if (!draft && !selected && !exportVisual) return false;
        try
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal); bool verify = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--verify-only") { verify = true; continue; }
                if (args[i] is not ("--only" or "--out" or "--pack" or "--uo" or "--client-version" or "--cuo-settings" or "--body-choices" or "--render-metadata" or "--draft-render-metadata" or "--bodies" or "--export-render-visual-defaults") ||
                    i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal) || !options.TryAdd(args[i], args[i + 1]))
                    throw new InvalidDataException("render poses: unknown, repeated or missing command argument");
                i++;
            }
            if (exportVisual)
            {
                if (draft || selected || verify || options.Count != 3 || !options.TryGetValue("--pack", out var pack) || !options.TryGetValue("--bodies", out var list))
                    throw new InvalidDataException("render visual defaults: require only --pack, --bodies and --export-render-visual-defaults <directory>");
                var bodies = list.Split(',').Select(s => checked((ushort)BodyChoices.ParseId(s, "render visual defaults --bodies"))).ToArray();
                var source = RenderPoseContent.FromPack(pack, bodies);
                var json = RenderPoseJson.ExportVisualDefaults(source);
                string directory = options["--export-render-visual-defaults"];
                Directory.CreateDirectory(directory);
                ReplacingFile.WriteAllText(Path.Combine(directory, "poses.json"), json.Poses);
                ReplacingFile.WriteAllText(Path.Combine(directory, "profiles.json"), json.Profiles);
                return true;
            }
            if (draft)
            {
                if (selected || verify) throw new InvalidDataException("render draft: cannot combine draft with conversion/verification stages");
                // Require an explicit finite body set; a default whole-install draft would be a costly surprise.
                if (!options.TryGetValue("--bodies", out string? list)) throw new InvalidDataException("render draft: --bodies <resolved drawn ids> is required");
                var bodies = list.Split(',').Select(s => checked((ushort)BodyChoices.ParseId(s, "render draft --bodies"))).ToArray();
                RenderPoseContent source;
                if (options.TryGetValue("--pack", out var pack))
                {
                    if (options.ContainsKey("--uo") || options.ContainsKey("--body-choices")) throw new InvalidDataException("render draft: a pack already owns its resolved body choices");
                    source = RenderPoseContent.FromPack(pack, bodies, RenderPoseReadBudget.Draft);
                }
                else
                {
                    if (!options.TryGetValue("--uo", out var install)) throw new InvalidDataException("render draft: --pack <pack> or --uo <install> is required");
                    if (!LegacyClientVersion.TryResolve(install, options.GetValueOrDefault("--client-version"), options.GetValueOrDefault("--cuo-settings"), out _, out var version, out var reason) ||
                        version < LegacyClientVersion.MinSupported) throw new InvalidDataException($"render draft: client version: {reason}");
                    var choices = options.TryGetValue("--body-choices", out var file) ? BodyChoices.Load(file) : BodyChoices.Default;
                    using var decodeBudget = RenderPoseDecodeBudget.Enter(RenderPoseReadBudget.Draft);
                    using var fm = new ClassicUO.Assets.UOFileManager(version, Path.GetFullPath(install));
                    source = RenderPoseContent.FromInstall(fm, BodyPlan.Build(fm, choices), bodies, RenderPoseReadBudget.Draft);
                }
                // Optional reviewed input is read/validated, never modified or copied into draft status silently.
                if (options.TryGetValue("--render-metadata", out var reviewed))
                    RenderPoseJson.Compile(RenderPoseConvert.ReadJson(reviewed, "poses.json"), RenderPoseConvert.ReadJson(reviewed, "profiles.json"), source);
                RenderPoseDraft.Write(options["--draft-render-metadata"], source);
                Console.WriteLine("render draft: unreviewed report written; no pack output"); return true;
            }
            if (stages.Any(s => s is not ("render-poses" or "render-profiles")))
                throw new InvalidDataException("render poses: build pose/profile dependency set with --only render-poses,render-profiles separately from other stages");
            if (!options.TryGetValue("--out", out string? output)) throw new InvalidDataException("render poses: --out <test/new pack> is required");
            RenderPoseBundle? expected = null; RenderPoseContent? content = null;
            if (!verify || options.ContainsKey("--render-metadata"))
            {
                string poses = options.TryGetValue("--render-metadata", out var input) ? RenderPoseConvert.ReadJson(input, "poses.json") : RenderPoseJson.EmptyPoses;
                string profiles = input != null ? RenderPoseConvert.ReadJson(input, "profiles.json") : RenderPoseJson.EmptyProfiles;
                content = RenderPoseContent.FromPack(output, RenderPoseJson.ReferencedBodies(poses));
                expected = RenderPoseJson.Compile(poses, profiles, content);
            }
            if (!verify) RenderPoseConvert.Build(output, expected!.Value, content!);
            RenderPoseConvert.Verify(output, content, expected);
            Console.WriteLine("render poses/profiles: verified");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or BodyChoicesException or ArgumentException or OverflowException or System.Text.Json.JsonException)
        { Console.Error.WriteLine(e.Message); exitCode = 1; }
        return true;
    }
}
