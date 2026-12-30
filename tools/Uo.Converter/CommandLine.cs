namespace Uo.Converter;

/// <summary>
/// The one pass over the arguments. What it accepts is what every command then reads: each option is known, has all its
/// values, no value is itself an option, and --only names known stages. Anything else is refused before anything is
/// loaded or changed, so no later reader can take an option for a value or drop one.
/// </summary>
public static class CommandLine
{
    public sealed record Option(string Name, string[] Values);

    public const string Usage = "usage: Uo.Converter [--uo <client dir>] --out <pack dir> [--previous <last published pack>] [--created <UTC time>] [--client-version x.y.z.w | --cuo-settings <settings.json>] [--debug <png dir>] [--packs-root <published packs root>] [--format b5g5r5a1|rgba8|bc7] [--bc7-quality fast|balanced|bestquality] [--bc7-refine-db 28] [--raw-regions] [--raw-pages|--compress-pages] [--zstd-level 19] [--zstd-checksum] [--chunk-bytes n] [--page-size 2048] [--anim-page-size 1024] [--anim-format indexed8|page] [--indexed-mips none|b16] [--threads n] [--pages a-b] [--facets 0,1] [--facet-base 1=0|none] [--regions n] [--no-maps] [--no-map-diffs] [--no-anims] [--no-gumps] [--no-fonts] [--no-cliloc] [--no-speech] [--no-sounds] [--no-music] [--raw-gumps] [--raw-text] [--text-small n] [--cliloc-compress] [--cliloc-skip ext,ext] [--no-cliloc-overrides] [--cliloc-overrides <Clilocs.txt>] [--gump-small n] [--gump-def <file>] [--gump-report] [--audio-report <pack>] [--only art,tex,hues,tiledata,data,gumps,fonts,cliloc,speech,sounds,music,skills,multimap,stringdict,loose,lightclass,maps,anims,render-items,render-statics,render-seasons,render-groups,render-placements,render-placement-patches,render-poses,render-profiles,render-clips] [--render-metadata <directory>] [--export-render-metadata <directory>] [--draft-render-metadata <new-directory> --bodies <ids> --pack <pack>] [--export-render-visual-defaults <directory> --pack <pack> --bodies <ids>] [--anims-only] [--body-choices bodies.json] [--layer-rules rules.json] [--export-layer-rules rules.json] [--light-classes classes.json] [--export-light-classes classes.json] [--bodies 400,0xC8] [--verify-only] [--create-pack-key <key.pem>] [--sign-key <key.pem> (at most twice)] [--sign-key-password-file <file>] [--no-key-password] [--sign-only --out <pack> --sign-key <key.pem>] [--verify-files --out <pack> [--expect-key p256:<hex>]] [--verify-only --expect-key p256:<hex>]";

    private static readonly HashSet<string> Flags =
    [
        "--no-maps", "--no-map-diffs", "--verify-only", "--anims-only", "--no-anims", "--no-gumps", "--no-fonts", "--no-cliloc",
        "--no-speech", "--no-sounds", "--no-music", "--raw-text", "--cliloc-compress", "--zstd-checksum", "--no-cliloc-overrides",
        "--gump-report", "--raw-gumps", "--compress-regions", "--raw-regions", "--compress-pages", "--raw-pages",
        "--no-key-password", "--sign-only", "--verify-files",
    ];

    private static readonly HashSet<string> WithValue =
    [
        "--uo", "--out", "--client-version", "--cuo-settings", "--debug", "--only", "--text-small", "--zstd-level", "--cliloc-skip",
        "--cliloc-overrides", "--gump-def", "--audio-report", "--gump-small", "--body-choices", "--layer-rules",
        "--export-layer-rules", "--light-classes", "--previous", "--created", "--render-metadata", "--export-render-metadata",
        "--export-light-classes", "--bodies", "--format", "--bc7-quality", "--chunk-bytes", "--page-size", "--anim-page-size",
        "--anim-format", "--indexed-mips", "--anim-report", "--bc7-refine-db", "--threads", "--pages", "--facets", "--regions",
        "--facet-base", "--bench-bc7", "--bench-chunked", "--pack", "--draft-render-metadata", "--export-render-visual-defaults",
        "--packs-root", "--create-pack-key", "--sign-key", "--sign-key-password-file", "--expect-key",
    ];

    // A second one would leave the first to be ignored, or two readers of the arguments to pick different ones.
    private static readonly HashSet<string> Once =
        ["--out", "--only", "--create-pack-key", "--sign-key-password-file", "--expect-key"];

    private static readonly HashSet<string> Stages =
    [
        "art", "tex", "hues", "tiledata", "data", "layers", "gumps", "fonts", "cliloc", "speech", "sounds", "music", "skills",
        "multimap", "stringdict", "loose", "lightclass", "maps", "anims", "render-items", "render-statics", "render-seasons",
        "render-groups", "render-placements", "render-placement-patches", "render-poses", "render-profiles", "render-clips",
    ];

    /// <summary>The arguments as options. The value of --only comes back trimmed and in lower case.</summary>
    /// <exception cref="ArgumentException">An argument that cannot be read as it stands.</exception>
    public static List<Option> Parse(string[] args)
    {
        var options = new List<Option>();
        var seen = new HashSet<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string name = args[i];
            int count = name switch
            {
                "--compare-bodies" or "--compare-indexed" => 2,
                "--filter-ref" => 3,
                _ when WithValue.Contains(name) => 1,
                _ when Flags.Contains(name) => 0,
                _ => throw new ArgumentException($"unknown argument {name}"),
            };
            if (Once.Contains(name) && !seen.Add(name)) throw new ArgumentException($"{name} is given twice");
            var values = new List<string>(count);
            for (int v = 0; v < count; v++)
            {
                if (i + 1 >= args.Length || IsOption(args[i + 1])) throw new ArgumentException($"{name} needs {(count == 1 ? "a value" : $"{count} values")}");
                values.Add(args[++i]);
            }
            // its second value is optional
            if (name == "--bench-chunked" && i + 1 < args.Length && !IsOption(args[i + 1])) values.Add(args[++i]);
            if (name == "--only") values[0] = StageList(values[0]);
            options.Add(new(name, values.ToArray()));
        }
        return options;
    }

    private static bool IsOption(string value) => value.StartsWith("--", StringComparison.Ordinal);

    private static string StageList(string value)
    {
        var stages = value.Split(',').Select(s => s.Trim().ToLowerInvariant()).ToArray();
        foreach (string stage in stages)
            if (!Stages.Contains(stage)) throw new ArgumentException($"--only: unknown stage '{stage}' (stages: {string.Join(",", Stages)})");
        return string.Join(",", stages);
    }
}
