using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderShadowFallbackAdmissionTests
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void GroundOnlyPreservesBaseSceneAdmission(bool enabled, bool parity)
    {
        using var seam = new GameSeam();
        var saved = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = enabled, GpuShadowSourceParity = parity };
            var bodies = new AnimBodyEntry[401];
            for (int i = 0; i < bodies.Length; i++)
            {
                bodies[i].AliasBody = AnimConst.NoBody;
                bodies[i].CorpseBody = AnimConst.NoBody;
            }
            bodies[400].Type = AnimType.Human;
            bodies[400].ActionCount = 1;
            var dirs = new AnimDirEntry[8];
            for (int i = 0; i < dirs.Length; i++) dirs[i].FrameCount = 1;
            var anims = seam.Game.UO.FileManager.Animations;
            anims.SetTablesForTests(bodies, dirs, [new AnimFrameEntry
            {
                CenterX = 4,
                Sprite = new SpriteEntry { Page = 0, W = 9, H = 11, OrigW = 9, OrigH = 11 }
            }]);
            var poses = new RenderPoses([new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
                new(PoseVisualFields.Ground, 0, Ground: new(4, 100)))], RenderProfiles.Empty);
            var pack = (PackAssets)RuntimeHelpers.GetUninitializedObject(typeof(PackAssets));
            typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", PrivateInstance)!
                .SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses));
            typeof(UOFileManager).GetField("<Pack>k__BackingField", PrivateInstance)!.SetValue(seam.Game.UO.FileManager, pack);
            var world = new World();
            var mobile = Mobile.Create(world, 0x100);
            var entity = world.Ecs.Mirror.UpsertMobile(0x100, 400, 0, 100, 100, 0, 2, 0, false);
            entity.AddComponent(new AnimationState
            {
                Body = 400, Dir = 2, Facing = 2,
                Flags = AnimStateFlags.Visible | AnimStateFlags.Shadow | AnimStateFlags.Human
            });
            entity.AddComponent(new EquipmentSlots());
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            foreach (var (name, value) in new (string, object)[]
            {
                ("_vmBody", true), ("_vmBodyBudget", 4),
                ("_viewMinPixel", Vector2.Zero), ("_viewMaxPixel", new Vector2(800, 600))
            })
                typeof(GameScene).GetField(name, PrivateInstance)!.SetValue(scene, value);
            BodyReach.ResetForTests();
            bool skips = (bool)typeof(GameScene).GetMethod("MarginBodySkips", PrivateInstance)!
                .Invoke(scene, [mobile, 100, 683, false]);
            Assert.True(skips, "Ground-only metadata must preserve base admission at (100,683).");
            Assert.Equal(enabled ? 81 : 0, BodyReach.Compute(anims, 400).Up);
        }
        finally
        {
            Settings.GlobalSettings = saved;
            BodyReach.ResetForTests();
        }
    }
}
