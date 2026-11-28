namespace Uo.Pack;

internal static class RenderSemanticLoad
{
    internal delegate RenderMetadataTable DecodeTable(ReadOnlySpan<byte> bytes);
    internal static T Load<T>(string path, RenderMetadataFamily family, uint stride, T empty,
        Func<RenderMetadataTable, T> admit, out string? reason, DecodeTable? decode = null)
    {
        reason = null;
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render metadata: length cap");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            return admit(decode != null ? decode(bytes) : RenderMetadataFile.Decode(bytes, family, 1, stride));
        }
        catch (FileNotFoundException) { return empty; }
        catch (DirectoryNotFoundException) { return empty; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            reason = e.Message;
            return empty;
        }
    }
}
