using System.Text.Json;
using Uo.Pack;

namespace Uo.Converter;

public static class RenderPlacementPatchJson
{
    public static RenderPlacementPatchSet Parse(string text, Func<RenderMapBlockKey, BlockData> source)
        => RenderGroupJsonInput.Parse(text, root =>
    {
        var fields = RenderGroupJsonInput.Object(root, "renderMetadata", "kind", "facet", "records");
        RenderGroupJsonInput.Header(fields, "placementPatches");
        ushort facet = (ushort)RenderGroupJsonInput.Int(fields, "facet", 0, 63);
        var rows = new List<RenderPlacementPatch>();
        var blocks = new Dictionary<RenderMapBlockKey, (BlockData Block, string Hash)>();
        foreach (var value in RenderGroupJsonInput.Array(fields, "records", RenderMetadataFile.MaxRows))
        {
            var row = RenderGroupJsonInput.Object(value, "x", "y", "z", "graphic", "occurrence", "blockSha256", "facts");
            var key = new PlacementKey(facet, (ushort)RenderGroupJsonInput.Int(row, "x", 0, 65535), (ushort)RenderGroupJsonInput.Int(row, "y", 0, 65535),
                (sbyte)RenderGroupJsonInput.Int(row, "z", -128, 127), (ushort)RenderGroupJsonInput.Int(row, "graphic", 1, 65534),
                (uint)RenderGroupJsonInput.Int(row, "occurrence", 0, 65534));
            string hash = RenderGroupJsonInput.Required(row, "blockSha256").GetString() ?? "";
            RenderMetadataFile.ValidateHash(hash);
            if (!blocks.TryGetValue(key.Block, out var block))
            {
                var b = source(key.Block); block = (b, RenderPlacementSource.Hash(b)); blocks.Add(key.Block, block);
            }
            if (!string.Equals(hash, block.Hash, StringComparison.OrdinalIgnoreCase) || !RenderPlacementSource.Contains(block.Block, key))
                throw new InvalidDataException("render placement patches: missing target/source mismatch");
            // A nested static record uses the established strict field/clear grammar and context rules.
            string json = "{\"renderMetadata\":1,\"kind\":\"statics\",\"records\":[" + RenderGroupJsonInput.Required(row, "facts").GetRawText() + "]}";
            var facts = RenderStaticFile.Read(RenderStaticJson.Parse(json)).Rows;
            if (facts.Length != 1 || facts[0].Graphic != key.OriginalGraphic)
                throw new InvalidDataException("render placement patches: facts graphic mismatch/empty patch");
            rows.Add(new(key, facts[0].Context, facts[0].Facts, hash));
        }
        return new RenderPlacementPatchSet(facet, rows);
    });

    public static string Export(RenderPlacementPatchSet set) => RenderGroupJsonInput.Write(w =>
    {
        w.WriteStartObject(); w.WriteNumber("renderMetadata", 1); w.WriteString("kind", "placementPatches"); w.WriteNumber("facet", set.Facet); w.WriteStartArray("records");
        foreach (var r in set.Rows)
        {
            w.WriteStartObject(); w.WriteNumber("x", r.Key.X); w.WriteNumber("y", r.Key.Y); w.WriteNumber("z", r.Key.Z);
            w.WriteNumber("graphic", r.Key.OriginalGraphic); w.WriteNumber("occurrence", r.Key.Occurrence); w.WriteString("blockSha256", r.BlockSha256);
            using var doc = JsonDocument.Parse(RenderStaticJson.Export(new([new(r.Key.OriginalGraphic, r.Context, r.Facts)])));
            w.WritePropertyName("facts"); doc.RootElement.GetProperty("records")[0].WriteTo(w); w.WriteEndObject();
        }
        w.WriteEndArray(); w.WriteEndObject();
    });
}
