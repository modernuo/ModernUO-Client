using Uo.Pack;

namespace Uo.Converter;

public static class RenderClipCommands
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode=0;
        int at=System.Array.IndexOf(args,"--only");
        if (at<0 || at+1>=args.Length || !args[at+1].Split(',').Contains("render-clips")) return false;
        try
        {
            var options=new Dictionary<string,string>(); bool verify=false;
            for (int i=0;i<args.Length;i++)
            {
                if (args[i]=="--verify-only" && !verify) { verify=true; continue; }
                if (args[i] is not ("--only" or "--out" or "--render-metadata") || i+1>=args.Length ||
                    args[i+1].StartsWith("--",StringComparison.Ordinal) || !options.TryAdd(args[i],args[i+1]))
                    throw new InvalidDataException("render clips: unknown/repeated/missing argument");
                i++;
            }
            if (options["--only"]!="render-clips" || !options.TryGetValue("--out",out var pack))
                throw new InvalidDataException("render clips: select render-clips alone with --out <pack>");
            RenderMetadataTable? expected=null;
            if (!verify || options.ContainsKey("--render-metadata"))
            {
                string json=options.TryGetValue("--render-metadata",out var input)
                    ? RenderPoseConvert.ReadJson(input,"clips.json") : RenderClipJson.Export(RenderClips.Empty);
                var manifestPath=Path.Combine(pack,"manifest.json");
                var manifest=File.Exists(manifestPath)?ManifestFileIo.Read(manifestPath):new Manifest();
                expected=RenderClipJson.Parse(json,RenderClipJson.ReferencesProfiles(json) ? RenderClipConvert.ReadProfiles(pack,manifest) : null);
            }
            if (!verify) RenderClipConvert.Build(pack,expected!);
            RenderClipConvert.Verify(pack,expected);
            Console.WriteLine("render clips: verified");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or OverflowException or System.Text.Json.JsonException)
        { Console.Error.WriteLine(e.Message); exitCode=1; }
        return true;
    }
}
