using Uo.Pack;

namespace Uo.Converter;

/// <summary>Finite legacy visual classifications, bound to the explicitly selected converted bodies.</summary>
internal static class RenderPoseVisualDefaults
{
    internal static RenderPoses Create(IRenderPoseSource source)
    {
        ushort[] humans = [0x190,0x191,0x192,0x193,0xb7,0xb8,0xb9,0xba,0x25d,0x25e,0x25f,0x260,0x29a,0x29b,0x2b6,0x2b7,0x3db,0x3df,0x3e2,0x2e8,0x2e9,0x4e5];
        ushort[] idle = [0x263,0x264,0x265,0x266,0x267,0x268,0x269,0x26d,0x270,0x272,0x274,0x27a,0x27c,0x27f,0x281,0x286,0x288,0x289,0x28b];
        ushort[] walk = [0x240,0x241,0x242,0x243,0x244,0x245,0x246,0x3e0,0x3e1];
        var profiles = new RenderProfiles(new[] {
            new RenderProfile(1, name: "weapon-idle", weaponClass: WeaponActionClass.IdleTwoHanded),
            new RenderProfile(2, name: "weapon-walk", weaponClass: WeaponActionClass.WalkTwoHanded)
        });
        var rows = new List<RenderPoseRecord>();
        foreach (ushort body in source.Keys.Select(k => k.Body).Distinct().Order())
        {
            PoseVisualFacts facts = default;
            if (humans.Contains(body)) facts = facts with { Fields = PoseVisualFields.VisualBodyKind,
                VisualBodyKind = body is 666 or 667 or 694 or 695 ? VisualBodyKind.Gargoyle : VisualBodyKind.Human };
            ushort target = body switch { 402 => 400, 403 => 401, 694 => 667, 695 => 666, _ => body };
            if (target != body && source.BodyHash(target) != null)
                facts = facts with { Fields = facts.Fields | PoseVisualFields.GhostTarget, GhostTarget = target };
            uint action = idle.Contains(body) ? 1U : walk.Contains(body) ? 2U : 0;
            if (action != 0) facts = facts with { Fields = facts.Fields | PoseVisualFields.ActionProfile, ActionProfile = action };
            if (facts.Fields != 0) rows.Add(new(body, PoseKind.Live, null, null, null, 0, null, facts));
        }
        // Generic range fallbacks stay code: never expand them into a dense derived table.
        var used = rows.Select(r => r.Facts.ActionProfile).ToHashSet();
        return new(rows, new RenderProfiles(profiles.Entries.ToArray().Where(p => used.Contains(p.Id))));
    }
}
