using System.Diagnostics;
using System.Security.Cryptography;
using MUOC.Assets;
using MUOC.IO;
using MUOC.Utility;
using Uo.Converter;
using Uo.Pack;

string uoPath = @"C:\Ultima Online Classic";
string outDir = ""; // required: published packs (C:\Repositories\uo-packs\*) are immutable, so there is no default under them
string? debugDir = null;
// One pass over the arguments, before anything is loaded or changed: every later reader sees options that are whole.
List<CommandLine.Option> options;
try
{
    options = CommandLine.Parse(args);
}
catch (ArgumentException e)
{
    Console.Error.WriteLine(e.Message);
    Console.WriteLine(CommandLine.Usage);
    return 1;
}
// One root configuration for every command: all --packs-root arguments, wherever they appear.
PublishedPacks.ConfigureFromArgs(args); // the pass above made sure that each has its folder
options.RemoveAll(o => o.Name == PublishedPacks.RootsOption);
// Signing is optional and the same for every command that writes a pack: keys load here, the signature is written last.
if (!PackSigningRun.TryStart(options, out args, out var signingRun, out int signingExit)) return signingExit;
using var signing = signingRun;
if (RenderClipCommands.TryRun(args, out int renderClipExit)) return signing.Complete(renderClipExit);
if (RenderPoseCommands.TryRun(args, out int renderPoseExit)) return signing.Complete(renderPoseExit);
bool maps = true, convert = true, anims = true, gumps = true, fonts = true, cliloc = true, speech = true, sounds = true, music = true, formatGiven = false, gumpReport = false;
string? gumpDef = null;
string? audioReport = null;
string? clientVersionArg = null, cuoSettingsArg = null, bodyChoicesArg = null, layerRulesArg = null, lightClassesArg = null;
string? renderMetadataArg = null;
string? previousArg = null; // --previous: the last published pack, whose sprite and frame places are kept
DateTime? created = null;
HashSet<string>? only = null; // --only: convert just these stages into an existing pack, keeping everything else
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--uo": uoPath = args[++i]; break;
        case "--out": outDir = args[++i]; break;
        case "--client-version": clientVersionArg = args[++i]; break;
        case "--cuo-settings": cuoSettingsArg = args[++i]; break;
        case "--debug": debugDir = args[++i]; break;
        case "--no-maps": maps = false; break;
        case "--no-map-diffs": ClientLoad.MapDiffs = false; break;
        case "--verify-only": convert = false; break;
        case "--only": only = args[++i].Split(',').Select(s => s.Trim().ToLowerInvariant()).ToHashSet(); break;
        case "--anims-only": only = ["anims"]; break;
        case "--no-anims": anims = false; break;
        case "--no-gumps": gumps = false; break;
        case "--no-fonts": fonts = false; break;
        case "--no-cliloc": cliloc = false; break;
        case "--no-speech": speech = false; break;
        case "--no-sounds": sounds = false; break;
        case "--no-music": music = false; break;
        case "--raw-text": TextConvert.Raw = true; break;
        case "--text-small": TextConvert.SmallRaw = int.Parse(args[++i]); break;
        case "--cliloc-compress": TextConvert.ClilocCompress = true; break;
        case "--zstd-level": PackCodec.WriteLevel = int.Parse(args[++i]); break;
        case "--zstd-checksum": PackCodec.WriteChecksum = true; break;
        case "--cliloc-skip": foreach (var s in args[++i].Split(',')) TextConvert.ClilocSkip.Add(s.Trim()); break;
        case "--no-cliloc-overrides": TextConvert.ClilocOverridesOff = true; break;
        case "--cliloc-overrides": TextConvert.ClilocOverridesPath = args[++i]; break;
        case "--gump-def": gumpDef = args[++i]; break;
        case "--gump-report": gumpReport = true; convert = false; break; // read-only report: writes nothing, --out is not cleared
        case "--audio-report": audioReport = args[++i]; convert = false; break; // writes nothing: --out is not cleared
        case "--raw-gumps": GumpConvert.Raw = true; break;
        case "--gump-small": GumpConvert.SmallRle = int.Parse(args[++i]); break;
        case "--body-choices": bodyChoicesArg = args[++i]; break;
        case "--layer-rules": layerRulesArg = args[++i]; break;
        // T3b: the built-in layering rules as JSON (a shard's starting point for --layer-rules); writes only that file
        case "--export-layer-rules": return ExportLayerRules(args[++i]);
        // light_alpha_fade: the light shape classes as JSON (a shard's own shapes); --export-light-classes writes the seed
        case "--light-classes": lightClassesArg = args[++i]; break;
        case "--previous": previousArg = args[++i]; break;
        case "--created":
            if (!DateTime.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var createdAt))
            {
                Console.Error.WriteLine($"--created {args[i]}: not a time (use for example 2026-12-23T00:00:00Z)");
                return 1;
            }
            created = createdAt;
            break;
        case "--render-metadata": renderMetadataArg = args[++i]; break;
        case "--export-render-metadata":
            try { string directory = args[++i]; RenderSemanticConvert.ExportDefaults(directory); RenderPlacementConvert.ExportDefaults(directory); RenderPlacementPatchConvert.ExportDefaults(directory); return 0; }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
            { Console.Error.WriteLine(e.Message); return 1; }
        case "--export-light-classes": return ExportLightClasses(args[++i]);
        case "--bodies":
            // BodyChoices.ParseId trims ("0x190, 0x191" has a space before the second id) and checks the range
            AnimConvert.Bodies = args[++i].Split(',').Select(s => BodyChoices.ParseId(s, "--bodies")).ToHashSet();
            break;
        case "--format":
            formatGiven = true;
            ConvertOptions.Format = args[++i].ToLowerInvariant() switch
            {
                "rgba8" => Uo.Pack.PixelFormat.Rgba8,
                "bc7" => Uo.Pack.PixelFormat.Bc7,
                "b5g5r5a1" => Uo.Pack.PixelFormat.B5G5R5A1,
                var f => throw new ArgumentException($"unknown format {f}"),
            };
            break;
        case "--bc7-quality": ConvertOptions.Bc7Quality = Enum.Parse<BCnEncoder.Encoder.CompressionQuality>(args[++i], ignoreCase: true); break;
        case "--compress-regions": ConvertOptions.CompressRegions = true; break;
        case "--raw-regions": ConvertOptions.CompressRegions = false; break;
        case "--compress-pages": ConvertOptions.ChunkedPages = true; break;
        case "--raw-pages": ConvertOptions.ChunkedPages = false; break;
        case "--chunk-bytes": ConvertOptions.ChunkBytes = int.Parse(args[++i]); break;
        case "--page-size": ConvertOptions.PageSize = PageSide(args[++i]); break;
        case "--anim-page-size": ConvertOptions.AnimPageSizeOverride = PageSide(args[++i]); break;
        case "--anim-format":
            ConvertOptions.AnimIndexed = args[++i].ToLowerInvariant() switch { "indexed8" => true, "page" => false, var f => throw new ArgumentException($"unknown anim format {f}") };
            break;
        case "--indexed-mips": ConvertOptions.IndexedMips = args[++i].ToLowerInvariant() != "none"; break;
        case "--bench-chunked": return Guarded(() => AnimExperiments.BenchChunked(args[++i], args.Length > i + 1 && !args[i + 1].StartsWith("--") ? args[++i] : null));
        case "--anim-report": return AnimExperiments.Report(args[++i]);
        case "--compare-bodies": return AnimExperiments.CompareBodies(args[++i], args[++i]);
        case "--compare-indexed": return AnimExperiments.CompareIndexed(args[++i], args[++i]);
        case "--filter-ref": return Guarded(() => AnimExperiments.FilterRef(args[++i], args[++i], args[++i]));
        case "--bc7-refine-db": ConvertOptions.Bc7RefineDb = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--threads": ConvertOptions.Threads = Math.Max(1, int.Parse(args[++i])); break;
        case "--pages":
        {
            var pr = args[++i].Split('-');
            ConvertOptions.Pages = (int.Parse(pr[0]), int.Parse(pr.Length > 1 ? pr[1] : pr[0]));
            break;
        }
        case "--facets": ConvertOptions.Facets = args[++i].Split(',').Select(int.Parse).ToHashSet(); break;
        case "--regions": ConvertOptions.MaxRegions = int.Parse(args[++i]); break;
        case "--facet-base":
        {
            var spec = args[++i];
            ConvertOptions.FacetBases = spec == "none" ? new() : spec.Split(',').Select(p => p.Split('=')).ToDictionary(p => int.Parse(p[0]), p => int.Parse(p[1]));
            break;
        }
        case "--bench-bc7": Bench.Bc7(args[++i]); return 0;
        default:
            Console.WriteLine(CommandLine.Usage); // CommandLine knows an option that has no case here
            return 1;
    }
}

// Absolute: the frozen loaders' case-insensitive lookup (non-Windows) compares directory entries, which are absolute,
// with the requested path, so a relative --uo would miss a differently cased file (Skills.idx as skills.idx).
uoPath = Path.GetFullPath(uoPath);

// Read-only reports (--gump-report, --audio-report) load the client files, print and return before anything is created,
// cleared or written: no debug folder, no ClearPreviousOutput, no body plan (docs/dev/bodies.md, entry paths).
bool readOnlyReport = gumpReport || audioReport != null;
if (outDir.Length == 0)
{
    Console.Error.WriteLine("--out <pack dir> is required");
    return 1;
}

// Metadata-only commands neither load an install nor create/clear debug output. Preflight the whole input first.
if (!readOnlyReport && only != null && only.Contains("render-placement-patches"))
{
    try
    {
        if (only.Count != 1) throw new InvalidDataException("render placement patches: run after map conversion in a dedicated stage");
        RenderPlacementPatchConvert.Run(outDir, renderMetadataArg, convert);
        return signing.Complete(0);
    }
    catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
    { Console.Error.WriteLine(e.Message); return 1; }
}
if (!readOnlyReport && only != null && (only.Contains("render-groups") || only.Contains("render-placements")))
{
    try
    {
        if (only.Any(stage => stage is not "render-groups" and not "render-placements"))
            throw new InvalidDataException("render groups/placements: run these stages together after map conversion");
        RenderPlacementConvert.Run(outDir, renderMetadataArg, only.Contains("render-groups"), only.Contains("render-placements"), convert);
        Console.WriteLine("render groups/placements: verified");
        return signing.Complete(0);
    }
    catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
    { Console.Error.WriteLine(e.Message); return 1; }
}

if (!readOnlyReport && only is { Count: > 0 } && only.All(s => s is "render-items" or "render-statics" or "render-seasons"))
{
    try
    {
        var tables = convert || renderMetadataArg != null
            ? only.Order(StringComparer.Ordinal).Select(stage => RenderSemanticConvert.Prepare(stage, renderMetadataArg)).ToArray()
            : Array.Empty<RenderMetadataTable>();
        foreach (var table in tables) RenderSemanticConvert.Validate(table);
        AdmitSeasonArt(tables, outDir);
        if (convert) RenderSemanticConvert.Build(outDir, tables);
        foreach (var stage in only)
        {
            var family = stage switch { "render-items" => RenderMetadataFamily.Items, "render-statics" => RenderMetadataFamily.Statics, _ => RenderMetadataFamily.Seasons };
            RenderSemanticConvert.Verify(outDir, family, tables.FirstOrDefault(t => t.Family == family));
            Console.WriteLine($"{stage}: verified");
        }
        return signing.Complete(0);
    }
    catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
    { Console.Error.WriteLine(e.Message); return 1; }
}

debugDir ??= Path.Combine(Path.GetTempPath(), "uo-converter-debug", Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(outDir))));
string animDebugDir = Path.Combine(debugDir, "anim");
try
{
    // Published packs are immutable: never convert into one (a folder under a packs root, also through a junction or
    // symlink). --verify-only only reads the pack, so it may verify a published one; debug PNGs still go elsewhere.
    if (convert) PublishedPacks.EnsureOutputDir(outDir);
    foreach (string dir in new[] { debugDir, animDebugDir })
    {
        PublishedPacks.EnsureOutputDir(dir);
        // Debug PNGs in the pack would be files that its manifest does not list. The read-only reports write none.
        if (!readOnlyReport && PublishedPacks.IsSameOrUnder(PublishedPacks.Canonical(dir), PublishedPacks.Canonical(outDir)))
            throw new InvalidOperationException($"the debug folder {dir} is in the pack {outDir}; give a folder outside it with --debug");
    }
}
catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

// bodies.json: the shard's body set, chosen once at import (docs/dev/bodies.md). It is read and resolved
// before any output is cleared or written, so a missing file or a bad choice leaves the previous pack untouched.
BodyChoices? bodyChoices = null;
if (convert && bodyChoicesArg != null && (only == null ? anims : only.Contains("anims")))
{
    try { bodyChoices = BodyChoices.Load(bodyChoicesArg); }
    catch (BodyChoicesException e) { Console.Error.WriteLine($"body choices: {e.Message}"); return 1; }
}

bool Want(string stage) => only != null ? only.Contains(stage) : stage switch { "maps" => maps, "anims" => anims, "gumps" => gumps, "fonts" => fonts, "cliloc" => cliloc, "speech" => speech, "sounds" => sounds, "music" => music, _ => true };

RenderMetadataTable? renderItems = null;
if (!readOnlyReport && Want("render-items") && (convert || renderMetadataArg != null))
{
    try
    {
        renderItems = RenderMetadataConvert.PrepareItems(renderMetadataArg);
        RenderMetadataFile.ReadItems(renderItems);
    }
    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
    { Console.Error.WriteLine(e.Message); return 1; }
}

var renderSemantics = new List<RenderMetadataTable>();
try
{
    if (!readOnlyReport)
        foreach (string stage in new[] { "render-statics", "render-seasons" })
            if (Want(stage) && (convert || renderMetadataArg != null))
            {
                var table = RenderSemanticConvert.Prepare(stage, renderMetadataArg);
                RenderSemanticConvert.Validate(table);
                renderSemantics.Add(table);
            }
}
catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
{ Console.Error.WriteLine(e.Message); return 1; }

// T3b: the layering rules from JSON (docs/dev/layer-rules.md), read and checked before anything is cleared or
// written, so a typo leaves the previous pack as it was. Also read for --verify-only (verify compares the pack's
// layerrules.bin with it instead of the built-in rules).
LayerRules? layerRules = null;
if (layerRulesArg != null && Want("layers"))
{
    try { layerRules = LayerRulesJson.Load(layerRulesArg); }
    catch (LayerRulesJsonException e) { Console.Error.WriteLine($"layer rules: {e.Message}"); return 1; }
}

// light_alpha_fade: the light shape classes from JSON, read and checked before anything is written (verify compares with it)
byte[]? lightClasses = null;
if (lightClassesArg != null && Want("lightclass"))
{
    try { lightClasses = LightClassJson.Load(lightClassesArg); }
    catch (LightClassJsonException e) { Console.Error.WriteLine($"light classes: {e.Message}"); return 1; }
}

// The bodies record a pack keeps: a run that does not rebuild the anims carries the previous manifest's record forward
// (--only without anims, --no-anims) and --verify-only checks the pack against it. Validate it before anything is
// written (output, manifest or debug files); only a run that rebuilds the anims may replace an unsupported record.
if (!readOnlyReport && File.Exists(Path.Combine(outDir, "manifest.json")))
{
    try
    {
        var existingManifest = ManifestFileIo.Read(Path.Combine(outDir, "manifest.json"));
        if (!(convert && Want("anims"))) BodyChoices.FromRecord(existingManifest.Bodies);
        RenderMetadataConvert.ValidateManifest(existingManifest, validateBodies: false);
    }
    catch (BodyChoicesException e)
    {
        Console.Error.WriteLine($"body choices: {e.Message}. Nothing was written; a run that rebuilds the anims (--only anims, with or without --body-choices) replaces the record.");
        return 1;
    }
    catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"{e.Message.TrimEnd('.')}. Nothing was changed; repair the pack or download it again, or convert into another folder.");
        return 1;
    }
}
if (only != null && !formatGiven && File.Exists(PackConst.PagePath(Path.Combine(outDir, "art"), 0)))
{
    // Match the pack being extended: page format and compression come from its first art page.
    var p0 = PackConst.PagePath(Path.Combine(outDir, "art"), 0);
    using (var ps = AtlasPage.OpenChain(p0, out var ph)) ConvertOptions.Format = ph.Format;
    using var hs = File.OpenRead(p0);
    var kind = StructIo.ReadHeaderFull(hs, PackConst.MagicPage).Kind;
    // a Brotli pack (revision 1.5 or older) cannot be extended: OfFileKind refuses it with the convert-again message
    ConvertOptions.ChunkedPages = PackCodec.OfFileKind(kind, p0) != PackCodec.Raw;
}

// The previous pack is read and checked before anything is cleared or written.
PreviousPack? previous = null;
if (convert && !readOnlyReport)
{
    var placed = new[] { "art", "tex", "anims" }.Where(Want).ToHashSet();
    if (previousArg != null && placed.Count == 0) Console.WriteLine("  warning: --previous is ignored: neither art, tex nor anims are converted in this run");
    else if (previousArg != null)
    {
        try { previous = PreviousPack.Open(previousArg, outDir, placed); }
        catch (PreviousPackException e) { Console.Error.WriteLine($"previous pack: {e.Message}"); return 1; }
    }
    else if (placed.Count > 0)
        Console.WriteLine("  new layout: players of an earlier pack download these pages again; pass --previous <last published pack> to avoid that");
}

var total = Stopwatch.StartNew();
if (!readOnlyReport) Directory.CreateDirectory(debugDir); // the read-only reports write nothing, not even this folder
ConvertOptions.DebugDir = debugDir;
Console.WriteLine($"format {ConvertOptions.Format} (bc7 quality {ConvertOptions.Bc7Quality}), compress regions {ConvertOptions.CompressRegions}, compress pages {(ConvertOptions.ChunkedPages ? $"chunked zstd ({ConvertOptions.ChunkBytes} B)" : "raw")}, zstd level {PackCodec.WriteLevel}, page size {ConvertOptions.PageSize} (anims {ConvertOptions.AnimPageSize}{(ConvertOptions.AnimIndexed ? ", indexed8" + (ConvertOptions.IndexedMips ? " + b16 mips" : ", no mips") : "")}), threads {ConvertOptions.Threads}" +
                  (ConvertOptions.PartialPages ? $", pages {ConvertOptions.Pages.Lo}-{ConvertOptions.Pages.Hi}" : "") +
                  (ConvertOptions.Facets != null ? $", facets {string.Join(",", ConvertOptions.Facets)}" : "") +
                  (ConvertOptions.MaxRegions != int.MaxValue ? $", first {ConvertOptions.MaxRegions} regions" : "") +
                  (only != null ? $", only {string.Join(",", only)}" : "") +
                  (AnimConvert.Bodies != null ? $", bodies {string.Join(",", AnimConvert.Bodies)}" : ""));
string currentStage = "";
int Stopped(Exception e)
{
    var all = e is AggregateException many ? many.Flatten().InnerExceptions.ToArray() : [e];
    var first = all.FirstOrDefault(x => !Expected(x)) ?? all[0];
    Console.Error.WriteLine($"conversion stopped at \"{currentStage}\": {first.Message}");
    // Anything else is a case no check foresaw, most likely damaged client files: the trace says which one to add.
    if (!Expected(first)) Console.Error.WriteLine($"This is an unexpected error; one of the client files that \"{currentStage}\" reads is probably damaged. Details for a bug report:{Environment.NewLine}{first}");
    ReportProblems("Also found up to here:");
    return 1;
}
static bool Expected(Exception e) => e is IOException and not EndOfStreamException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException;
void ReportProblems(string heading)
{
    const int perFile = 10;
    var problems = DataProblems.All();
    if (problems.Length == 0) return;
    Console.WriteLine($"DAMAGED CLIENT FILES, {problems.Length} found. {heading}");
    static string Line((string File, string Item, string Reason) p) => p.Item.Length > 0 ? $"{p.Item}: {p.Reason}" : p.Reason;
    foreach (var file in problems.GroupBy(p => p.File))
    {
        Console.WriteLine($"  {file.Key}");
        foreach (var p in file.Take(perFile)) Console.WriteLine($"    {Line(p)}");
        if (file.Count() > perFile) Console.WriteLine($"    and {file.Count() - perFile} more");
    }
    if (problems.GroupBy(p => p.File).All(f => f.Count() <= perFile)) return;
    var list = Path.Combine(debugDir!, "damaged-files.txt");
    try
    {
        ReplacingFile.WriteAllBytes(list, System.Text.Encoding.UTF8.GetBytes(string.Concat(problems.Select(p => $"{p.File}\t{Line(p)}{Environment.NewLine}"))));
        Console.WriteLine($"  the whole list: {list}");
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Console.WriteLine($"  the whole list could not be written: {e.Message}"); }
}
T Stage<T>(string name, Func<T> f)
{
    currentStage = name;
    var sw = Stopwatch.StartNew();
    var r = f();
    using (var self = Process.GetCurrentProcess())
        Console.WriteLine($"[{sw.Elapsed.TotalSeconds,7:F2}s] {name}: {r} (process peak working set {self.PeakWorkingSet64 >> 20} MiB)");
    return r;
}

// Client version: ModernUO's order (setting, ClassicUO settings.json, client.exe VS_VERSION_INFO), then the
// pre-resource exe format call (LegacyClientVersion, ported from ModernUO PR #2735, 61d0651af). 4.0.11c is the oldest supported. Below 7.0.9 the loaders use the old tiledata and the 12-byte multi layouts.
if (!LegacyClientVersion.TryResolve(uoPath, clientVersionArg, cuoSettingsArg, out var versionText, out var clientVersion, out var versionSource))
{
    Console.Error.WriteLine(versionSource.Length > 0
        ? $"invalid client version \"{versionText}\" from {versionSource}: {LegacyClientVersion.FlagHelp}"
        : $"cannot determine the client version of {Path.Combine(uoPath, "client.exe")} (no VS_VERSION_INFO, no version format call): {LegacyClientVersion.FlagHelp}");
    return 1;
}
if (clientVersion < LegacyClientVersion.MinSupported)
{
    Console.Error.WriteLine($"client version {versionText} (from {versionSource}) is not supported: the converter imports 4.0.11c and later");
    return 1;
}
Console.WriteLine($"client {uoPath}  version {versionText} ({clientVersion}, 0x{(uint)clientVersion:X8}, from {versionSource})  out {outDir}");

// verdata.mul: ClassicUO's VerdataLoader opens it but nothing applies its patches, and neither does the converter.
if (File.Exists(FileSystemHelper.GetPathIgnoreCase(uoPath, "verdata.mul")) && new FileInfo(FileSystemHelper.GetPathIgnoreCase(uoPath, "verdata.mul")).Length > 4)
    Console.WriteLine("  warning: verdata.mul is present and is NOT applied (ClassicUO does not apply it either); merge it into the base files first if the shard relies on it");

bool versionExplicit = versionSource == "--client-version";
if (ClientLoad.CheckTileDataLayout(FileSystemHelper.GetPathIgnoreCase(uoPath, "tiledata.mul"), clientVersion, versionExplicit) is { } tileDataError)
{
    Console.Error.WriteLine(tileDataError);
    return 1;
}
if (ClientLoad.TileDataSizeIsAmbiguous(new FileInfo(FileSystemHelper.GetPathIgnoreCase(uoPath, "tiledata.mul")).Length))
    Console.WriteLine($"  warning: tiledata.mul's size fits both record layouts; using the one --client-version {versionText} selects, unconfirmed by the size");

UOFileManager fm;
try { fm = Stage("load client files", () => ClientLoad.Open(clientVersion, uoPath)); }
catch (Exception e) { return Stopped(e); }
if (!readOnlyReport)
    // Statics are left to the map stage: a map without any has an empty file.
    foreach (var file in new DirectoryInfo(uoPath).EnumerateFiles())
        if (file.Length == 0 && file.Extension.ToLowerInvariant() is ".mul" or ".idx" or ".uop" or ".enu" && !file.Name.StartsWith("sta", StringComparison.OrdinalIgnoreCase))
            DataProblems.Report(file.FullName, null!, "the file is empty (0 bytes)");
Console.WriteLine($"  uop={fm.IsUOPInstallation} artEntries={fm.Arts.File.Entries.Length} texEntries={fm.Texmaps.File.Entries.Length} " +
                  $"land={fm.TileData.LandData.Length} statics={fm.TileData.StaticData.Length} hues={fm.Hues.HuesCount}");

// Read-only reports return here, before the body plan and before any clear or write.
fm.Gumps.DefPath = gumpDef;
if (gumpReport) return GumpExperiments.Report(fm);
if (audioReport != null) return AudioReport.Run(fm, audioReport);

// Loose files are copied into the pack as they are: a key or password among them would be handed out with it.
if (convert && Want("loose") && signing.FindSecret(MiscConst.LooseFiles.Select(name => MiscConvert.LooseSource(fm, name))) is { } secretInput)
{
    Console.Error.WriteLine($"{secretInput} is one of the keys or password files of this command; a loose file is copied into the pack, so nothing was changed");
    return 1;
}

BodyPlan? bodyPlan = null;
if (convert && Want("anims"))
{
    try { bodyPlan = BodyPlan.Build(fm, bodyChoices ??= BodyChoices.Default); }
    catch (BodyChoicesException e) { Console.Error.WriteLine($"body choices: {e.Message}"); return 1; }
}
// Refused map options are found before the signature is removed and before anything is cleared. A full conversion
// clears the facets of the previous output, so only a partial one is checked against them here.
List<int> mapFacets = [];
Dictionary<int, int> mapBases = [];
if (convert && Want("maps"))
{
    mapFacets = MapConvert.AvailableFacets(fm).ToList();
    try
    {
        mapBases = MapConvert.Bases(fm, mapFacets);
        if (only != null) MapConvert.CheckOnDiskOverlays(outDir, mapFacets);
    }
    catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); return 1; }
}
if (convert && only == null)
{
    // No recursive deletes. A full conversion removes only the files the previous output's manifest lists (and
    // refuses a non-empty folder that is not a converter output); --only keeps everything it does not rewrite.
    // Stale debug PNGs (the only files written there) are removed one by one. Each delete checks its folder.
    try
    {
        PackOutputFiles.ClearPreviousOutput(outDir);
        PackOutputFiles.DeleteFiles(debugDir, "*.png");
    }
    // A file that another program holds, or that is read-only: the signature is gone by then, and the run says why it ends.
    catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"the previous output could not be cleared: {e.Message}");
        return 1;
    }
}

var stats = new Dictionary<string, object>();
if (convert)
try
{
    PackOutputFiles.DeleteSignature(outDir); // before the first file changes
    var oldManifest = Path.Combine(outDir, "manifest.json");
    var facets = only != null && !Want("maps") && File.Exists(oldManifest) ? ManifestFileIo.Read(oldManifest).Facets : new List<FacetInfo>();
    var previousMetadata = only != null && File.Exists(oldManifest) ? ManifestFileIo.Read(oldManifest).RenderMetadata : null;
    Directory.CreateDirectory(outDir);

    if (Want("render-items")) Stage("render-items", () =>
    {
        RenderMetadataConvert.WriteItems(outDir, renderItems!);
        return $"{renderItems!.Rows.Length / renderItems.Stride} semantic rows";
    });

    if (Want("art")) stats["art"] = Stage("art", () => ArtConvert.Art(fm, outDir, previous?.Art));
    if (Want("tex")) stats["tex"] = Stage("tex", () => ArtConvert.Tex(fm, outDir, previous?.Tex));
    if (bodyPlan != null)
    {
        // full tables or page numbers show only while packing; the output is then incomplete
        try { stats["anims"] = Stage("anims", () => AnimConvert.Run(fm, outDir, bodyPlan, previous?.Anims)); }
        catch (PreviousPackException e) { Console.Error.WriteLine(e.Message); return 1; }
    }
    else if (bodyChoicesArg != null) Console.WriteLine("  warning: --body-choices is ignored: anims are not converted in this run");
    if (ConvertOptions.Format == Uo.Pack.PixelFormat.Bc7)
        Console.WriteLine($"  bc7: {PageCodec.RefineStats.Encoded} non-trivial blocks encoded, {PageCodec.RefineStats.Refined} re-encoded at Balanced (refine below {ConvertOptions.Bc7RefineDb} dB)");
    if (Want("tiledata"))
    {
        stats["tiledata"] = Stage("tiledata", () => TableConvert.TileData(fm, outDir));
    }
    // after art and tile data: the season table keeps only the alternate art that they have
    AdmitSeasonArt(renderSemantics, outDir);
    foreach (var table in renderSemantics)
        Stage(RenderSemanticConvert.PathOf(table.Family), () =>
        {
            RenderSemanticConvert.Write(outDir, table);
            return $"{table.Rows.Length / table.Stride} semantic rows";
        });
    if (Want("hues"))
    {
        stats["hues"] = Stage("hues (raw)", () => TableConvert.HuesRaw(fm, outDir));
        Stage("radarcol", () => TableConvert.RadarCol(fm, outDir));
    }
    if (Want("data"))
    {
        Stage("multis", () => TableConvert.Multis(fm, outDir));
        Stage("lights", () => TableConvert.Lights(fm, outDir));
        Stage("tileart", () => TableConvert.TileArt(fm, outDir));
        Stage("equipconv", () => TableConvert.EquipConv(fm, outDir));
    }
    // T3b: the layering rules (no install data: ClassicUO's hard-coded rules, LayerRulesDefault, the one source; or the
    // shard's --layer-rules JSON)
    if (Want("layers"))
        Stage("layerrules", () =>
        {
            var path = Path.Combine(outDir, Uo.Pack.LayerRulesConst.FileName);
            (layerRules ?? Uo.Pack.LayerRulesDefault.Create()).Write(path);
            return $"{path} ({(layerRules != null ? Path.GetFullPath(layerRulesArg!) : "built-in rules")})";
        });
    else if (layerRulesArg != null) Console.WriteLine("  warning: --layer-rules is ignored: layers are not converted in this run");
    // light_alpha_fade: which light shapes are surface glows (no install data: the standard shapes' seed, or the shard's
    // --light-classes JSON)
    if (Want("lightclass"))
        Stage("lightclass", () =>
        {
            var path = Path.Combine(outDir, LightClassFile.FileName);
            LightClassFile.Write(path, lightClasses ?? LightClassFile.Seed());
            return $"{path} ({(lightClasses != null ? Path.GetFullPath(lightClassesArg!) : "standard shapes")})";
        });
    else if (lightClassesArg != null) Console.WriteLine("  warning: --light-classes is ignored: lightclass is not converted in this run");
    if (Want("gumps")) stats["gumps"] = Stage("gumps", () => GumpConvert.Run(fm, outDir));
    if (Want("fonts")) stats["fonts"] = Stage("fonts", () => TextConvert.Fonts(fm, outDir));
    if (Want("cliloc")) stats["cliloc"] = Stage("cliloc", () => TextConvert.Cliloc(fm, outDir));
    if (Want("speech")) stats["speech"] = Stage("speech", () => TextConvert.Speech(fm, outDir));
    if (Want("sounds")) stats["sounds"] = Stage("sounds", () => AudioConvert.Sounds(fm, outDir));
    if (Want("music")) stats["music"] = Stage("music", () => AudioConvert.Music(fm, outDir));
    if (Want("skills")) Stage("skills", () => MiscConvert.Skills(fm, outDir));
    if (Want("multimap")) Stage("multimap", () => MiscConvert.MultiMap(fm, outDir));
    if (Want("stringdict")) Stage("stringdict", () => MiscConvert.StringDict(fm, outDir));
    if (Want("loose")) Stage("loose", () => MiscConvert.Loose(fm, outDir));

    if (Want("maps"))
    {
        if (only == null) // what the clearing left: facets no manifest listed
        {
            try { MapConvert.CheckOnDiskOverlays(outDir, mapFacets); }
            catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); return 1; }
        }
        foreach (var f in MapConvert.InWriteOrder(mapFacets, mapBases))
        {
            int? b = mapBases.TryGetValue(f, out var bf) ? bf : null;
            var s = Stage($"map facet {f}", () => MapConvert.Facet(fm, f, outDir, b));
            stats[$"map{f}"] = s;
            facets.Add(FacetFileIo.Read(Path.Combine(outDir, "map", f.ToString())));
        }
        facets.Sort((a, c) => a.Index.CompareTo(c.Index));
    }

    Stage("manifest", () =>
    {
        var files = Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories)
            .Where(p => !PackOutputFiles.IsNoPartOfAPack(Path.GetRelativePath(outDir, p).Replace('\\', '/'))).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var entries = new ManifestFile[files.Length];
        Parallel.For(0, files.Length, ConvertOptions.Par, i =>
        {
            using var fs = File.OpenRead(files[i]);
            entries[i] = new ManifestFile
            {
                Path = Path.GetRelativePath(outDir, files[i]).Replace('\\', '/'),
                Size = fs.Length,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(fs)),
            };
        });
        var m = new Manifest
        {
            SourceClientVersion = versionText, Created = created, Facets = facets, Files = entries.ToList(),
            // anim/ keeps the choices it was built with when this run did not rebuild it
            Bodies = bodyChoices?.ToRecord() ?? (File.Exists(oldManifest) ? ManifestFileIo.Read(oldManifest).Bodies : null),
            RenderMetadata = previousMetadata,
        };
        if (renderItems != null)
        {
            m.RenderMetadata ??= [];
            m.RenderMetadata.RemoveAll(d => d.Path == RenderMetadataFile.ItemsFileName);
            m.RenderMetadata.Add(RenderMetadataConvert.Describe(renderItems, RenderMetadataFile.Encode(renderItems)));
            m.RenderMetadata.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        }
        RenderSemanticConvert.AddDescriptors(m, renderSemantics);
        ManifestFileIo.Write(Path.Combine(outDir, "manifest.json"), m);
        return $"{entries.Length} files, {entries.Sum(e => e.Size) / 1048576.0:F1} MiB";
    });
}
// An output that cannot be written, or a damaged client file, is something for the person who runs the command.
catch (Exception e)
{
    return Stopped(e);
}

if (!convert)
    try { AdmitSeasonArt(renderSemantics, outDir); }
    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
    { Console.Error.WriteLine(e.Message); return 1; }
Verify.Only = only;
Verify.Maps = Want("maps");
Verify.LayerRules = layerRules;
Verify.LayerRulesSource = layerRulesArg;
Verify.LightClasses = lightClasses;
Verify.LightClassesSource = lightClassesArg;
Verify.RenderItems = renderItems;
Verify.RenderSemantics = renderSemantics;
if (only == null && !sounds) Verify.Off.Add("sounds");
if (only == null && !music) Verify.Off.Add("music");
bool ok = Stage("verify (round-trip)", () => Verify.Run(fm, outDir, stats));
if (only == null || only.Contains("art")) Stage("debug PNGs", () => DebugOut.Run(fm, outDir, debugDir));
if (Directory.Exists(Path.Combine(outDir, "anim")) && (only == null || only.Contains("anims")))
{
    if (Verify.AnimFailed) Console.WriteLine("  anim debug PNGs skipped: the anim checks failed");
    else Stage("anim debug PNGs", () => AnimDebug.Run(outDir, animDebugDir));
}

ReportProblems("The pack was made without these parts:");
Console.WriteLine($"[{total.Elapsed.TotalSeconds,7:F2}s] total — {(!ok ? "VERIFY FAILED" : DataProblems.Count == 0 ? "OK" : "CONVERTED, WITHOUT THE DAMAGED PARTS LISTED ABOVE")}");
return signing.Complete(ok ? 0 : 2);

static void AdmitSeasonArt(IList<RenderMetadataTable> tables, string pack)
{
    for (int i = 0; i < tables.Count; i++)
        if (tables[i].Family == RenderMetadataFamily.Seasons)
        {
            tables[i] = RenderSeasonAdmit.AdmitForPack(tables[i], pack, out string report);
            Console.WriteLine($"  render-seasons: {report}");
        }
}

static int PageSide(string v)
{
    int s = int.Parse(v);
    if (s < 256 || s > 8192 || (s & (s - 1)) != 0) throw new ArgumentException($"page size {s}: power of two in 256..8192");
    return s;
}

// --export-layer-rules: the built-in rules (LayerRulesDefault) as JSON
static int ExportLayerRules(string path)
{
    try
    {
        LayerRulesJson.Save(LayerRulesDefault.Create(), path);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or LayerRulesJsonException)
    {
        Console.Error.WriteLine($"export layer rules: {e.Message}");
        return 1;
    }

    Console.WriteLine($"layer rules: the built-in rules written to {Path.GetFullPath(path)}");
    return 0;
}

// --export-light-classes: the standard shapes' classes (LightClassFile.Seed) as JSON
static int ExportLightClasses(string path)
{
    try
    {
        LightClassJson.Save(LightClassFile.Seed(), path);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
    {
        Console.Error.WriteLine($"export light classes: {e.Message}");
        return 1;
    }

    Console.WriteLine($"light classes: the standard shapes' classes written to {Path.GetFullPath(path)}");
    return 0;
}

static int Guarded(Func<int> command)
{
    try
    {
        return command();
    }
    catch (InvalidOperationException e) when (e.Message.StartsWith("refusing", StringComparison.Ordinal))
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}
