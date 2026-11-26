using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Utility;
using Friflo.Engine.ECS;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileAnimationPreparationTests
{
    private readonly struct RandomAnimalSource : IAnimationSource
    {
        public int MaxAnimationCount => 1000;
        public AnimationGroupsType GetAnimType(ushort graphic) => AnimationGroupsType.Animal;
        public AnimationFlags GetAnimFlags(ushort graphic) => AnimationFlags.CalculateOffsetLowGroupExtended;
        public void ConvertBodyIfNeeded(ref ushort graphic, bool isParent) { }
        public bool AnimationExists(ushort graphic, byte group) => true;
        public bool IsReplacedObjectAnimation(byte family, ushort group) => false;
    }

    // Install the completed preparation's identity without loading art/native graphics. Draw uses
    // the actual production animation-read helper and the selected ECS row, including uncached rolls.
    private static void Prepared(EffectMobileFrame frame, Mobile mobile)
    {
        typeof(EffectMobileFrame).GetField("_mobiles", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(frame, new[] { mobile });
        typeof(EffectMobileFrame).GetField("_mobileCount", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(frame, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawingPreparedRandomSelectionDoesNotResampleOrConsumeDirtyTag(bool gpu)
    {
        var previous = EffectMobileFrame.Current;
        var rng = RandomHelper.Save();
        try
        {
            var frame = new EffectMobileFrame();
            frame.Begin(gpu, 0);
            var mobile = (Mobile)RuntimeHelpers.GetUninitializedObject(typeof(Mobile));
            uint before = AnimationGroupRules.RandomRolls;
            var input = new AnimGroupInput { FromServer = true, ServerGroup = 5 };
            byte group = AnimationGroupRules.Select(in input, 303, true, new RandomAnimalSource());
            var store = new EntityStore();
            var entity = store.CreateEntity(new AnimationState { Group = group, ServerGroup = 5, Frame = 3 },
                new MobileRenderState { OffsetX = 17 });
            Prepared(frame, mobile);
            entity.AddTag<EquipmentDirty>();

            var firstDraw = EffectMobileFrame.ReadAnimation(mobile, entity);
            var secondDraw = EffectMobileFrame.ReadAnimation(mobile, entity);

            Assert.Equal(before + 1, AnimationGroupRules.RandomRolls);
            Assert.Equal(group, firstDraw.Get<AnimationState>().Group);
            Assert.Equal(group, secondDraw.Get<AnimationState>().Group);
            Assert.Equal(3, secondDraw.Get<AnimationState>().Frame);
            Assert.Equal(17, secondDraw.Get<MobileRenderState>().OffsetX);
            Assert.True(entity.Tags.Has<EquipmentDirty>());
        }
        finally
        {
            EffectMobileFrame.Current = previous;
            RandomHelper.Restore(in rng);
        }
    }

    [Fact]
    public void PreparedIdentityIsExactAndExpiresAtNextFrameOrInactiveFrame()
    {
        var previous = EffectMobileFrame.Current;
        try
        {
            var frame = new EffectMobileFrame();
            frame.Begin(false, 0);
            var mobile = (Mobile)RuntimeHelpers.GetUninitializedObject(typeof(Mobile));
            var other = (Mobile)RuntimeHelpers.GetUninitializedObject(typeof(Mobile));
            Prepared(frame, mobile);
            Assert.True(frame.IsPrepared(mobile));
            Assert.False(frame.IsPrepared(other));
            EffectMobileFrame.End();
            Assert.False(frame.IsPrepared(mobile));
            Assert.Empty(frame.Mobiles.ToArray());
            frame.Begin(false, 0);
            Assert.False(frame.IsPrepared(mobile));
        }
        finally { EffectMobileFrame.Current = previous; }
    }
}
