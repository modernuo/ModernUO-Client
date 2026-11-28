using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using Mono.Cecil;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

public class HotPathEnumApiTests
{
    [Fact]
    public void RepeatedLookupAndPacketMethodsAvoidEnumMetadataCaches()
    {
        // Constructors may validate loaded data once. Repeated methods must not depend on
        // runtime enum metadata caches, which can be reclaimed after their warmup.
        var targets = new[]
        {
            (typeof(RenderPoses).Assembly.Location, "Uo.Pack.RenderPoses"),
            (typeof(AnimationsLoader).Assembly.Location, "ClassicUO.Assets.AnimationsLoader"),
            (typeof(Settings).Assembly.Location, "ClassicUO.Game.Managers.NameOverHeadManager"),
            (typeof(Settings).Assembly.Location, "ClassicUO.Network.PacketHandlers"),
            (typeof(Settings).Assembly.Location, "ClassicUO.Network.NetClientExt")
        };
        var violations = new List<string>();
        foreach (var (path, name) in targets)
        {
            using var module = ModuleDefinition.ReadModule(path);
            var type = Assert.Single(module.Types.Where(t => t.FullName == name));
            foreach (var method in Methods(type).Where(m => m.HasBody && !m.IsConstructor))
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is not MethodReference call) continue;
                if (call.DeclaringType.FullName == "System.Enum" &&
                    call.Name is "IsDefined" or "GetValues" or "GetNames" or "GetName" or "Parse" or "TryParse" or "GetUnderlyingType" or "HasFlag" ||
                    call.DeclaringType.FullName == "System.Type" && call.Name == "IsEnumDefined")
                    violations.Add($"{method.FullName}: {call.FullName}");
            }
        }
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    private static IEnumerable<MethodDefinition> Methods(TypeDefinition type)
    {
        foreach (var method in type.Methods) yield return method;
        foreach (var nested in type.NestedTypes)
        foreach (var method in Methods(nested)) yield return method;
    }
}
