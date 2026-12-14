using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

// FrameStats' session timeline ([gcs] per collection, summaries, [bufpools]/[objpools] every 60 s) is dev tooling: the
// nodev client staged by the release guard must not contain it.
public class ReleaseSessionTelemetryTests
{
    private static readonly string[] SessionMethods = { "SessionTick", "SessionBaseline", "PoolTeleportTick" };

    private static readonly string[] SessionLinePrefixes = { "[gcs] in game", "[gcs] +", "[gcs] summary", "[gcs] pools", "[gcs] session ended", "[bufpools] +", "[bufpools] teleport", "[objpools] +" };

    private static (List<string> Methods, List<string> Strings) Inspect(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var methods = new List<string>();

        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);

            if (metadata.GetString(type.Namespace) != "ClassicUO" || metadata.GetString(type.Name) != "FrameStats")
            {
                continue;
            }

            foreach (var method in type.GetMethods())
            {
                methods.Add(metadata.GetString(metadata.GetMethodDefinition(method).Name));
            }
        }

        var strings = new List<string>();
        int offset = 1;
        int size = metadata.GetHeapSize(HeapIndex.UserString);

        while (offset < size)
        {
            var handle = MetadataTokens.UserStringHandle(offset);
            strings.Add(metadata.GetUserString(handle));
            var next = metadata.GetNextHandle(handle);

            if (next.IsNil)
            {
                break;
            }

            offset = MetadataTokens.GetHeapOffset(next);
        }

        return (methods, strings);
    }

    [Fact]
    public void Release_Client_Has_No_Session_Telemetry()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "release-guard", "cuo.dll");
        Assert.True(File.Exists(path), "The normal test build must prepare the nodev client.");
        var (methods, strings) = Inspect(path);

        Assert.Contains("AfterEndDraw", methods);
        Assert.Empty(methods.Intersect(SessionMethods));
        Assert.Empty(strings.Where(value => SessionLinePrefixes.Any(prefix => value.StartsWith(prefix, StringComparison.Ordinal))));
    }

#if CUO_DEVTOOLS
    [Fact]
    public void Dev_Client_Keeps_Session_Telemetry()
    {
        var (methods, strings) = Inspect(typeof(ClassicUO.FrameStats).Assembly.Location);

        Assert.Equal(SessionMethods.OrderBy(x => x), methods.Intersect(SessionMethods).OrderBy(x => x));

        foreach (string prefix in SessionLinePrefixes)
        {
            Assert.Contains(strings, value => value.StartsWith(prefix, StringComparison.Ordinal));
        }
    }
#endif
}
