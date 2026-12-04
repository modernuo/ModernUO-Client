#if CUO_DEVTOOLS
using ClassicUO.OrderDiagnostics;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public class OrderLogicalTests
{
    [Fact]
    public void UnknownBakedTieAndAlphaPromotionCannotBecomeCleanParity()
    {
        var unknown = Part(201) with { PackedTieKnown = false };
        var tied = OrderLogicalRules.Evaluate([unknown], [Part(201)], 0, false, 0);
        Assert.True(tied.Incomplete);
        Assert.Equal(OrderVerdict.Uniform, tied.Cpu);
        Assert.False(OrderLogicalRules.Evaluate([unknown], [Part(202)], 0, false, 0).Incomplete);
        var alpha = Part(201, x: 1) with { Opaque = false };
        Assert.True(OrderLogicalRules.Evaluate([alpha], [Part(201, x: 15)], 0, false, 0).Incomplete);
        var effect = Part(201) with { Effect = true, GpuOrder = 2, GpuKey = TieDepth.Encode(20050, 0, 0, true) };
        var opaque = effect with { Effect = false, GpuOrder = 1 };
        Assert.True(OrderLogicalRules.Evaluate([effect], [opaque], 0x80000000, true, 0).Incomplete);
    }

    private static OrderPart Part(float depth, int sequence = 0, int x = 0,
        OrderAllowance rule = OrderAllowance.None, bool comparable = true) =>
        new(new Rectangle(0, 0, 30, 30), depth, TieDepth.Encode((int)(depth * 100) - 50, x, 7, false),
            new LegacyTieKey(4, 0, 0, sequence), sequence, comparable, Allowance: rule);

    // Each category feeds the same real evaluator; dropping either end of a logical unit loses the split.
    [Theory]
    [InlineData((int)OrderCategory.MultiTileStatics, false)]
    [InlineData((int)OrderCategory.MultiTileStatics, true)]
    [InlineData((int)OrderCategory.MultiComponents, false)]
    [InlineData((int)OrderCategory.MultiComponents, true)]
    [InlineData((int)OrderCategory.ItemStacks, false)]
    [InlineData((int)OrderCategory.ItemStacks, true)]
    [InlineData((int)OrderCategory.EquipmentLayers, false)]
    [InlineData((int)OrderCategory.EquipmentLayers, true)]
    public void SplitIsCaughtInEveryCategoryWithSwitchOffOrOn(int categoryValue, bool on)
    {
        var category = (OrderCategory)categoryValue;
        Assert.NotEqual(OrderCategory.MobileStrips, category);
        var scene = new OrderLogicalScene();
        scene.Add(new(1, 1), 1 << (int)category, default, Part(200));
        scene.Add(new(1, 1), 1 << (int)category, default, Part(202));
        scene.Add(new(2, 2), 0, default, Part(201));
        scene.Analyze(0, false, on ? OrderAllowance.MobileWall | OrderAllowance.MobileStrip : 0);
        Assert.Equal(1, scene.Counts[(int)category].Pairs);
        Assert.Equal(1, scene.Counts[(int)category].SplitCpu);
        Assert.Equal(1, scene.Counts[(int)category].SplitGpu);
        var result = OrderLogicalRules.Evaluate([Part(200), Part(202)], [Part(201)], 0, false,
            on ? OrderAllowance.MobileWall | OrderAllowance.MobileStrip : OrderAllowance.None);
        Assert.Equal(OrderVerdict.Split, result.Cpu);
        Assert.Equal(OrderVerdict.Split, result.Gpu);
        Assert.False(result.Allowed); // A switch alone is never evidence of an intended split.
        Assert.False(result.Parity);
    }

    [Theory]
    [InlineData((int)OrderAllowance.MobileWall, false)]
    [InlineData((int)OrderAllowance.MobileWall, true)]
    [InlineData((int)OrderAllowance.MobileStrip, false)]
    [InlineData((int)OrderAllowance.MobileStrip, true)]
    [InlineData((int)OrderAllowance.LandClip, false)]
    [InlineData((int)OrderAllowance.LandClip, true)]
    [InlineData((int)OrderAllowance.Effect, false)]
    [InlineData((int)OrderAllowance.Effect, true)]
    public void NamedRuleRequiresEvidenceAndEnabledState(int ruleValue, bool on)
    {
        var rule = (OrderAllowance)ruleValue;
        var target = Part(201) with { Mobile = true, Source = new(0, 0, 1, 0, 0) };
        var result = OrderLogicalRules.Evaluate([Part(200) with { Mobile = true }, Part(202, rule: rule) with { Mobile = true }], [target],
            0, false, on ? rule : OrderAllowance.None);
        Assert.Equal(OrderVerdict.Split, result.Cpu);
        Assert.Equal(on, result.Allowed);
        Assert.Equal(on ? rule : OrderAllowance.None, result.Rule);
    }

    [Fact]
    public void LogicalPairChecksOnlyOverlappingPartsAndTouchingEdgesDoNotOverlap()
    {
        var distant = Part(202) with { Bounds = new Rectangle(30, 0, 20, 20) };
        var result = OrderLogicalRules.Evaluate([Part(200), distant], [Part(201)], 0, false, 0);
        Assert.Equal(OrderVerdict.Uniform, result.Cpu);
        Assert.Equal(OrderVerdict.Uniform, result.Gpu);
        Assert.Equal(2, result.Comparisons);
        Assert.Equal(OrderVerdict.Disjoint, OrderLogicalRules.Evaluate([distant], [Part(201)], 0, false, 0).Cpu);
    }

    [Fact]
    public void PackedTieDisagreementIsReportedEvenForTwoUniformObjects()
    {
        var result = OrderLogicalRules.Evaluate([Part(201, 2, 1)], [Part(201, 1, 15)], 0, false, 0);
        Assert.Equal(OrderVerdict.Uniform, result.Cpu);
        Assert.Equal(OrderVerdict.Uniform, result.Gpu);
        Assert.True(result.Parity);
    }

    [Fact]
    public void ExplicitTieReadsActualSubmittedOrderAndRejectsUnavailableReference()
    {
        var a = Part(201, 2) with { GpuKey = TieDepth.Encode(20050, 0, 0, true), GpuOrder = 2 };
        var b = Part(201, 1) with { GpuKey = TieDepth.Encode(20050, 0, 0, true), GpuOrder = 1 };
        Assert.False(OrderLogicalRules.Evaluate([a], [b], 0x80000000, true, 0).Parity);
        Assert.True(OrderLogicalRules.Evaluate([a with { GpuOrder = 1 }], [b with { GpuOrder = 2 }], 0x80000000, true, 0).Parity);
        Assert.True(OrderLogicalRules.Evaluate([a with { GpuOrder = 0 }], [b], 0x80000000, true, 0).Incomplete);
        Assert.True(OrderLogicalRules.Evaluate([a with { Comparable = false }], [b], 0, true, 0).Incomplete);
    }

    [Fact]
    public void BudgetExhaustionCannotClaimACompleteCleanPair()
    {
        var result = OrderLogicalRules.Evaluate([Part(200), Part(202)], [Part(201)], 0, false, 0, 1);
        Assert.True(result.Incomplete);
        Assert.InRange(result.Comparisons, 0, 1);
    }

    [Theory]
    [InlineData((int)OrderCategory.MultiTileStatics, false)]
    [InlineData((int)OrderCategory.MultiTileStatics, true)]
    [InlineData((int)OrderCategory.MultiComponents, false)]
    [InlineData((int)OrderCategory.MultiComponents, true)]
    [InlineData((int)OrderCategory.ItemStacks, false)]
    [InlineData((int)OrderCategory.ItemStacks, true)]
    [InlineData((int)OrderCategory.EquipmentLayers, false)]
    [InlineData((int)OrderCategory.EquipmentLayers, true)]
    public void CapAllowanceIsCountedPerCategoryOnlyWhenEnabled(int category, bool enabled)
    {
        var scene = new OrderLogicalScene();
        scene.Add(new(1, 1), 1 << category, default, Part(200));
        scene.Add(new(1, 1), 1 << category, default, Part(202, rule: OrderAllowance.MobileWall));
        scene.Add(new(2, 2), 0, default, Part(201));
        scene.Analyze(0, false, enabled ? OrderAllowance.MobileWall : 0);
        Assert.Equal(1, scene.Counts[category].SplitCpu);
        Assert.Equal(1, scene.Counts[category].SplitGpu);
        Assert.Equal(enabled ? 1 : 0, scene.Counts[category].Allowed);
    }

    [Fact]
    public void ACapForAnotherScenerySourceCannotHideASplit()
    {
        var proof = Part(202, rule: OrderAllowance.MobileWall) with { RuleTarget = new(0, 100, 1, 1, 1) };
        Assert.False(OrderLogicalRules.Evaluate([Part(200), proof], [Part(201)], 0, false, OrderAllowance.MobileWall).Allowed);
    }

    [Fact]
    public void NamedRuleCannotHideASecondUnexplainedSplit()
    {
        var result = OrderLogicalRules.Evaluate([Part(200), Part(202), Part(203, rule: OrderAllowance.MobileWall)],
            [Part(201)], 0, false, OrderAllowance.MobileWall);
        Assert.Equal(OrderVerdict.Split, result.Cpu);
        Assert.False(result.Allowed);
    }

    [Fact]
    public void TruncatedLogicalObjectNeverBecomesAnAllowedCleanAnswer()
    {
        var scene = new OrderLogicalScene();
        scene.Add(new(2, 2), 0, default, Part(201));
        for (int i = 0; i < OrderLogicalScene.MaxParts; i++)
            scene.Add(new(1, 1), 1 << (int)OrderCategory.ItemStacks, default, Part(i % 2 == 0 ? 200 : 202));
        Assert.True(scene.DroppedParts > 0);
        scene.Analyze(0, false, OrderAllowance.MobileWall);
        Assert.Equal(1, scene.Counts[(int)OrderCategory.ItemStacks].Incomplete);
        Assert.Equal(0, scene.Counts[(int)OrderCategory.ItemStacks].Allowed);
        Assert.InRange(scene.PartVisits, 0, OrderLogicalScene.PartBudget);
    }

    [Fact]
    public void JoinRetainsBothEndsOfAStaticAndClearDropsPreviousMembers()
    {
        var scene = new OrderLogicalScene();
        var a = OrderLogicalObjects.StaticIdentity(100, 1, 1, 0);
        var b = OrderLogicalObjects.StaticIdentity(100, 2, 1, 0);
        scene.Add(a, 2, default, Part(200));
        scene.Add(b, 2, default, Part(202));
        scene.Join(a, b);
        scene.Add(new(3, 0), 0, default, Part(201));
        scene.Analyze(0, false, 0);
        Assert.Equal(1, scene.Counts[1].SplitCpu);
        scene.Clear();
        Assert.Equal(0, scene.UnitCount);
        Assert.Equal(0, scene.PartCount);
        scene.Add(a, 2, default, Part(200));
        scene.Add(new(3, 0), 0, default, Part(201));
        scene.Analyze(0, false, 0);
        Assert.Equal(1, scene.Counts[1].SplitCpu);
    }

    [Fact]
    public void WarmedAggregationAndPairEvaluationAllocateNothing()
    {
        var scene = new OrderLogicalScene();
        void Frame()
        {
            scene.Clear();
            scene.Add(new(1, 1), 4, default, Part(200));
            scene.Add(new(1, 1), 4, default, Part(202));
            scene.Add(new(2, 2), 0, default, Part(201));
            scene.Analyze(0, false, 0);
        }
        for (int i = 0; i < 10; i++) Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Frame();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(110, scene.Counts[2].SplitCpu);
    }
}
#endif
