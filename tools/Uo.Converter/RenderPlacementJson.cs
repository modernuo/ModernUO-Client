using System.Text.Json;
using Uo.Pack;

namespace Uo.Converter;

public static class RenderPlacementJson
{
    public static RenderPlacementSet Parse(string text, RenderGroupCatalog groups, Func<RenderMapBlockKey, BlockData> source)
        => RenderGroupJsonInput.Parse(text, root =>
    {
        var fields = RenderGroupJsonInput.Object(root, "renderMetadata", "kind", "facet", "records");
        RenderGroupJsonInput.Header(fields, "placements");
        ushort facet = (ushort)RenderGroupJsonInput.Int(fields, "facet", 0, 63);
        var records = new List<RenderPlacementRecord>();
        var blocks = new Dictionary<RenderMapBlockKey, (BlockData Block, string Hash)>();
        foreach (var value in RenderGroupJsonInput.Array(fields, "records", RenderMetadataFile.MaxRows))
        {
            var row = RenderGroupJsonInput.Object(value, "x", "y", "z", "graphic", "occurrence", "blockSha256", "group", "template", "member");
            var key = new PlacementKey(facet, (ushort)RenderGroupJsonInput.Int(row, "x", 0, 65535), (ushort)RenderGroupJsonInput.Int(row, "y", 0, 65535),
                (sbyte)RenderGroupJsonInput.Int(row, "z", -128, 127), (ushort)RenderGroupJsonInput.Int(row, "graphic", 1, 65534),
                (uint)RenderGroupJsonInput.Int(row, "occurrence", 0, 65534));
            string hash = RenderGroupJsonInput.Required(row, "blockSha256").GetString() ?? "";
            RenderMetadataFile.ValidateHash(hash);
            if (!blocks.TryGetValue(key.Block, out var block))
            {
                var b = source(key.Block);
                block = (b, RenderPlacementSource.Hash(b)); blocks.Add(key.Block, block);
            }
            if (!string.Equals(hash, block.Hash, StringComparison.OrdinalIgnoreCase) || !RenderPlacementSource.Contains(block.Block, key))
                throw new InvalidDataException("render placements: missing target/source signature mismatch");
            records.Add(new(key, (uint)RenderGroupJsonInput.Int(row, "group", 1, uint.MaxValue),
                (uint)RenderGroupJsonInput.Int(row, "template", 1, uint.MaxValue), (ushort)RenderGroupJsonInput.Int(row, "member", 0, 1023), hash));
        }
        return new RenderPlacementSet(facet, groups, records);
    });

    public static string Export(RenderPlacementSet set) => RenderGroupJsonInput.Write(w =>
    {
        w.WriteStartObject(); w.WriteNumber("renderMetadata", 1); w.WriteString("kind", "placements"); w.WriteNumber("facet", set.Facet); w.WriteStartArray("records");
        foreach (var r in set.Records)
        {
            w.WriteStartObject(); w.WriteNumber("x", r.Key.X); w.WriteNumber("y", r.Key.Y); w.WriteNumber("z", r.Key.Z);
            w.WriteNumber("graphic", r.Key.OriginalGraphic); w.WriteNumber("occurrence", r.Key.Occurrence); w.WriteString("blockSha256", r.BlockSha256);
            w.WriteNumber("group", r.Group); w.WriteNumber("template", r.Template); w.WriteNumber("member", r.Member); w.WriteEndObject();
        }
        w.WriteEndArray(); w.WriteEndObject();
    });
}
