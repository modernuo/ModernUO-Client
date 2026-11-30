#if MUOC_DEVTOOLS
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

namespace MUOC.Replay;

internal static class ReplaySemanticCoverage
{
    internal const ushort InventoryVersion = 1;
    // Cold admission only. Every stored field must have a reviewed codec or an explicit derived/ownership disposition.
    internal static void RequireFields(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type owner,
        string inventory)
    {
        // the inventories leave out the version of this assembly
        string own = ", muoc, Version=" + typeof(ReplaySemanticCoverage).Assembly.GetName().Version;
        var names = owner.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(f => f.Name + ":" + f.FieldType.FullName.Replace(own, ", muoc")).OrderBy(n => n, StringComparer.Ordinal);
        ReplayAdmission.Require(string.Join("|", names) == inventory, "unclassified semantic field in " + owner.FullName);
    }
}
#endif
