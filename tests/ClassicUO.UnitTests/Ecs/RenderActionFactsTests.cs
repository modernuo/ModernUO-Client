using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Ecs;

[Collection("AnimationRolls")]
public class RenderActionFactsTests
{
    private readonly struct HumanSource : IAnimationSource
    {
        private readonly bool _uop;
        public HumanSource(bool uop) => _uop = uop;
        public int MaxAnimationCount => 65535;
        public AnimationGroupsType GetAnimType(ushort g) => AnimationGroupsType.Human;
        public AnimationFlags GetAnimFlags(ushort g) => _uop ? AnimationFlags.UseUopAnimation : 0;
        public void ConvertBodyIfNeeded(ref ushort g, bool parent) { }
        public bool AnimationExists(ushort g, byte group) => true;
        public bool IsReplacedObjectAnimation(byte family, ushort group) => false;
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void CustomWeaponChangesOnlyImplicitActionSelection(bool enabled)
    {
        var r = RenderCapabilityTests.Resolver(enabled);
        var input = new AnimGroupInput { ServerGroup = 255, WarMode = true, Hand2 = new HandItem { Present = true, AnimId = 1234 } };
        Assert.Equal(enabled ? 8 : 7, AnimationGroupRules.Select(input, 400, true, new HumanSource(), r));
        input.FromServer = true; input.ServerGroup = 9;
        Assert.Equal(9, AnimationGroupRules.Select(input, 400, true, new HumanSource(), r));
        input.FromServer = false; input.Walking = true; input.WarMode = false;
        Assert.Equal(1, AnimationGroupRules.Select(input, 400, true, new HumanSource(), r));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void EveryStockWeaponClassMatchesIndependentFiniteLists(bool enabled)
    {
        ushort[] idle = { 0x263,0x264,0x265,0x266,0x267,0x268,0x269,0x26d,0x270,0x272,0x274,0x27a,0x27c,0x27f,0x281,0x286,0x288,0x289,0x28b };
        ushort[] walk = { 0x240,0x241,0x242,0x243,0x244,0x245,0x246,0x3e0,0x3e1 };
        var r = new ClassicUO.Game.Data.RenderFactResolver(RenderMetadata.Empty, enabled);
        for (int i = 0; i <= ushort.MaxValue; i++)
        {
            ushort id = (ushort)i;
            var expected = (System.Array.IndexOf(idle, id) >= 0 ? WeaponActionClass.IdleTwoHanded : 0) |
                (id < 0x240 || id > 0x3e1 || System.Array.IndexOf(walk, id) >= 0 ? WeaponActionClass.WalkTwoHanded : 0);
            Assert.Equal(expected, r.WeaponClass(id));
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ExplicitNoneWeaponClassPreservesUopFallbackAndOneHandPrecedence(bool enabled)
    {
        var r = RenderCapabilityTests.Resolver(enabled, WeaponActionClass.None);
        var input = new AnimGroupInput { ServerGroup = 255, Walking = true, Hand2 = new HandItem { Present = true, AnimId = 1234 } };
        Assert.Equal(enabled ? 0 : 1, AnimationGroupRules.Select(input, 400, true, new HumanSource(true), r));
        input.Running = true;
        Assert.Equal(enabled ? 24 : 3, AnimationGroupRules.Select(input, 400, true, new HumanSource(true), r));
        input.Walking = false; input.Running = false; input.WarMode = true;
        input.Hand1 = new HandItem { Present = true, AnimId = 1234 };
        Assert.Equal(7, AnimationGroupRules.Select(input, 400, true, new HumanSource(true), RenderCapabilityTests.Resolver(enabled)));
    }

    private readonly struct RollingSource : IAnimationSource
    {
        public int MaxAnimationCount => 1000;
        public AnimationGroupsType GetAnimType(ushort g) => g == 100 ? AnimationGroupsType.Animal : AnimationGroupsType.Human;
        public AnimationFlags GetAnimFlags(ushort g) => g == 100 ? AnimationFlags.CalculateOffsetLowGroupExtended : 0;
        public void ConvertBodyIfNeeded(ref ushort g, bool parent) { }
        public bool AnimationExists(ushort g, byte group) => true;
        public bool IsReplacedObjectAnimation(byte family, ushort group) => false;
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void WarmVisualRandomRelayDoesNotAllocateOrPerturbCanonicalState(bool enabled)
    {
        var facts = RenderCapabilityTests.Resolver(enabled);
        var input = new AnimGroupInput { ServerGroup = 6, FromServer = true };
        ushort drawn = enabled ? (ushort)100 : (ushort)400;
        var random = ClassicUO.Utility.RandomHelper.Save();
        try
        {
            uint rolls = AnimationGroupRules.RandomRolls;
            byte group = AnimationGroupRules.SelectVisual(input, drawn, true, new RollingSource(), facts, 400);
            Assert.InRange(group, (byte)5, (byte)6);
            Assert.Equal(random, ClassicUO.Utility.RandomHelper.Save());
            Assert.Equal(enabled, rolls != AnimationGroupRules.RandomRolls);
            ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < 1000; i++) AnimationGroupRules.SelectVisual(input, drawn, true, new RollingSource(), facts, 400);
            }, operationsPerBatch: 1000);
        }
        finally { ClassicUO.Utility.RandomHelper.Restore(random); }
    }

}
