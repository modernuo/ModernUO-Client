using System.Net;
using System.Security.Cryptography;
using System.Text;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>Offline hypotheses and before/after previews. Never emits a reviewed row or a pack.</summary>
public static class RenderPoseDraft
{
    public const string Algorithm = "bottom-opaque-support-v2";
    private const string Recipe = "v2: scan bottommost alpha!=0 row; integer mean of support pixel X; reflect pixel-center X and preview for mirrored world direction; confidence=0.25; empty=no candidate";
    public static string AlgorithmSha256 => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Recipe)));

    public static void Write(string directory, RenderPoseContent source)
    {
        PublishedPacks.EnsureOutputDir(directory);
        if (Directory.Exists(directory) || File.Exists(directory)) throw new InvalidOperationException("refusing draft output: destination must not exist; reviewed input and packs are never replaced");
        // Bound report output before creating anything. Large sets must be split by --bodies.
        if (source.Frames.Count > 4096 || source.Frames.Sum(f => (long)f.Width * f.Height * 2) > 64L * 1024 * 1024)
            throw new InvalidDataException("render draft: report cap; select fewer bodies");
        Directory.CreateDirectory(directory);
        var html = new StringBuilder("<!doctype html><meta charset=\"utf-8\"><title>Pose metadata drafts</title><h1>Unreviewed pose hypotheses</h1><p>Left: source. Right: candidate contact (red). Independent semantic review required. No pack produced.</p>");
        html.Append("<p>Algorithm: ").Append(Algorithm).Append(" / ").Append(AlgorithmSha256).Append("</p>");
        string json = RenderPoseJson.Json(w =>
        {
            w.WriteStartObject(); w.WriteNumber("renderMetadata", 1); w.WriteString("kind", "poses");
            w.WriteString("algorithm", Algorithm); w.WriteString("algorithmSha256", AlgorithmSha256); w.WriteStartArray("records");
            foreach (var f in source.Frames)
            {
                if (f.Width == 0 || f.Height == 0) continue;
                RenderPoint? candidate = null;
                for (int y = f.Height - 1; y >= 0 && candidate == null; y--)
                {
                    long sum = 0; int count = 0;
                    for (int x = 0; x < f.Width; x++) if ((f.Pixels[y * f.Width + x] >> 24) != 0) { sum += x; count++; }
                    if (count > 0) candidate = new((int)(sum / count), y);
                }
                if (candidate is { } canonical && f.Mirrored) candidate = canonical.ReflectPixel(f.Width);
                var k = f.Key;
                string name = $"body_{k.Body:D5}_action_{k.Action:D5}_dir_{k.Direction}_frame_{k.Frame:D5}.png";
                var image = new uint[checked(f.Width * 2 * f.Height)];
                for (int y = 0; y < f.Height; y++)
                {
                    for (int x = 0; x < f.Width; x++)
                    {
                        uint pixel = f.Pixels[y * f.Width + (f.Mirrored ? f.Width - 1 - x : x)];
                        image[y * f.Width * 2 + x] = pixel;
                        image[y * f.Width * 2 + f.Width + x] = pixel;
                    }
                }
                if (candidate is { } p) image[p.Y * f.Width * 2 + f.Width + p.X] = 0xFF0000FF;
                Png.Write(Path.Combine(directory, name), f.Width * 2, f.Height, image);
                html.Append("<figure><figcaption>").Append(WebUtility.HtmlEncode(name)).Append("; source ").Append(source.BodyHash(k.Body))
                    .Append("; draft; confidence ").Append(candidate.HasValue ? "0.25" : "0").Append("</figcaption><img src=\"").Append(name).Append("\"></figure>");
                w.WriteStartObject(); w.WriteNumber("body", k.Body); w.WriteNumber("action", k.Action); w.WriteNumber("direction", k.Direction);
                w.WriteString("pose", "live"); w.WriteStartArray("frames"); w.WriteNumberValue(k.Frame); w.WriteNumberValue((uint)k.Frame + 1); w.WriteEndArray();
                w.WriteString("status", "draft"); w.WriteNumber("confidence", candidate.HasValue ? 0.25 : 0); w.WriteString("sourceSha256", source.BodyHash(k.Body));
                w.WriteString("preview", name); w.WriteStartObject("anchors");
                if (candidate is { } point) { w.WriteStartArray("contact"); w.WriteNumberValue(point.X); w.WriteNumberValue(point.Y); w.WriteEndArray(); }
                w.WriteEndObject(); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        });
        File.WriteAllText(Path.Combine(directory, "poses.draft.json"), json, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(directory, "index.html"), html.ToString(), new UTF8Encoding(false));
    }
}
