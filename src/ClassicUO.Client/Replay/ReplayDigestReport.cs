// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Uo.Replay;

namespace ClassicUO.Replay;

public readonly record struct ReplayDigestDifference(ReplayDigestKind Domain, bool Expected);

/// <summary>Setup/report-time annotation. Every computed difference remains a gate failure,
/// including an expected one; expectations never normalize or replace digest bytes.</summary>
public static class ReplayDigestReport
{
    public static IReadOnlyList<ReplayDigestDifference> Compare(ReplayArmSettings left, in ReplayInputDigest leftDigest,
        ReplayArmSettings right, in ReplayInputDigest rightDigest)
    {
        bool expected = ChangedSettings(left.Settings, right.Settings) || ChangedSettings(left.Policy.CommonFeatures, right.Policy.CommonFeatures) ||
            !left.Profile.OrderBy(s => s.Key, StringComparer.Ordinal).SequenceEqual(right.Profile.OrderBy(s => s.Key, StringComparer.Ordinal)) || ChangedRewrites(left.Policy.FeatureEvents, right.Policy.FeatureEvents);
        var differences = new List<ReplayDigestDifference>();
        for (int i = 0; i < 10; i++)
        {
            var domain = (ReplayDigestKind)i;
            if (leftDigest.Get(domain) != rightDigest.Get(domain)) differences.Add(new(domain, expected));
        }
        return differences.AsReadOnly();
    }
    private static bool ChangedSettings(IReadOnlyList<ReplaySetting> left, IReadOnlyList<ReplaySetting> right) =>
        left.Any(s => !right.Contains(s) && ReplaySettingClassifications.Classify(s.Key)) ||
        right.Any(s => !left.Contains(s) && ReplaySettingClassifications.Classify(s.Key));

    private static bool ChangedRewrites(IReadOnlyList<ReplayFeatureRewrite> left, IReadOnlyList<ReplayFeatureRewrite> right) =>
        left.Any(f => f.MayChangeSharedState && !right.Any(r => r.Sequence == f.Sequence && r.Mask == f.Mask && r.Enabled == f.Enabled)) ||
        right.Any(f => f.MayChangeSharedState && !left.Any(r => r.Sequence == f.Sequence && r.Mask == f.Mask && r.Enabled == f.Enabled));
}
#endif
