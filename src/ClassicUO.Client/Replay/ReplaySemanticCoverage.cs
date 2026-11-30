// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

namespace ClassicUO.Replay;

internal static class ReplaySemanticCoverage
{
    internal const ushort InventoryVersion = 1;
    // Cold admission only. Every stored field must have a reviewed codec or an explicit derived/ownership disposition.
    internal static void RequireFields(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type owner,
        string inventory)
    {
        var names = owner.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(f => f.Name + ":" + f.FieldType.FullName).OrderBy(n => n, StringComparer.Ordinal);
        ReplayAdmission.Require(string.Join("|", names) == inventory, "unclassified semantic field in " + owner.FullName);
    }
}
#endif
