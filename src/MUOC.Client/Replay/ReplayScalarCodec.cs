#if MUOC_DEVTOOLS
using System.Runtime.CompilerServices;
namespace MUOC.Replay;

// Schema 1 projections. Resources, ownership links and derived caches are handled separately from semantic scalars.
internal static class ReplayScalarCodec
{
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.GameObject v)
    {
        b.Value(F0_0(v));
        b.Value(F0_1(v));
        b.Value(v.FoliageIndex);
        b.Value(v.PriorityZ);
        b.Value(v.TileCell);
        b.Value(v.TileSeq);
        b.Value(F0_11(v));
        b.Value(F0_12(v));
        b.Value(F0_13(v));
        b.Value(v.PendingBlock);
        b.Value(v.AlphaHue);
        b.Value(v.AlphaSnap);
        b.Value(v.AllowedToDraw);
        b.Value(unchecked((System.Int32)v.ObjectHandlesStatus));
        b.Value(v.FrameInfo);
        b.Value(F0_29(v));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.Entity v)
    {
        b.Value(v.HitsPercentage);
        b.Value(v.IsClicked);
        b.Value(unchecked((System.Int32)v.HitsRequest));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.Item v)
    {
        b.Value(F2_0(v));
        b.Value(F2_1(v));
        b.Value(F2_2(v));
        b.Value(F2_3(v));
        b.Value(F2_4(v));
        b.Value(F2_9(v));
        b.Value(F2_10(v));
        b.Value(F2_11(v));
        b.Value(v.MultiInfo);
        b.Value(v.Opened);
        b.Value(v.WantUpdateMulti);
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.Mobile v)
    {
        b.Value(F3_3(v));
        b.Value(F3_4(v));
        b.Value(F3_9(v));
        b.Value(F3_12(v));
        b.Value(F3_13(v));
        b.Value(unchecked((System.Byte)F3_14(v)));
        b.Value(F3_15(v));
        b.Value(v.Title);
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.PlayerMobile v)
    {
        b.Value(unchecked((System.Byte)F4_2(v)));
        b.Value(F4_3(v));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.Managers.WalkerManager v)
    {
        b.Value(v.CurrentPlayerZ);
        b.Value(v.CurrentWalkSequence);
        b.Value(v.LastStepRequestTime);
        b.Value(v.NewPlayerZ);
        b.Value(v.ResendPacketResync);
        b.Value(v.StepsCount);
        b.Value(v.UnacceptedPacketsCount);
        b.Value(v.WalkingFailed);
        b.Value(v.WalkSequence);
        b.Value(v.WantChangeCoordinates);
        b.Value(v.ServerDenies);
    }
    internal static void Write(ReplayCanonicalBuffer b, in MUOC.Game.Managers.StepInfo v)
    {
        b.Value(v.Direction);
        b.Value(v.OldDirection);
        b.Value(v.Sequence);
        b.Value(v.Accepted);
        b.Value(v.Running);
        b.Value(v.NoRotation);
        b.Value(v.Timer);
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.Z);
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.PlayerState v)
    {
        b.Value(v.ColdResistance);
        b.Value(v.DamageIncrease);
        b.Value(v.DamageMax);
        b.Value(v.DamageMin);
        b.Value(v.DeathScreenTimer);
        b.Value(v.DefenseChanceIncrease);
        b.Value(unchecked((System.Byte)v.DexLock));
        b.Value(v.Dexterity);
        b.Value(v.DexterityIncrease);
        b.Value(v.EnergyResistance);
        b.Value(v.EnhancePotions);
        b.Value(v.FasterCasting);
        b.Value(v.FasterCastRecovery);
        b.Value(v.FireResistance);
        b.Value(v.Followers);
        b.Value(v.FollowersMax);
        b.Value(v.Gold);
        b.Value(v.HitChanceIncrease);
        b.Value(v.HitPointsIncrease);
        b.Value(v.HitPointsRegeneration);
        b.Value(v.Intelligence);
        b.Value(v.IntelligenceIncrease);
        b.Value(unchecked((System.Byte)v.IntLock));
        b.Value(v.LowerManaCost);
        b.Value(v.LowerReagentCost);
        b.Value(v.Luck);
        b.Value(v.ManaIncrease);
        b.Value(v.ManaRegeneration);
        b.Value(v.MaxColdResistence);
        b.Value(v.MaxDefenseChanceIncrease);
        b.Value(v.MaxEnergyResistence);
        b.Value(v.MaxFireResistence);
        b.Value(v.MaxHitPointsIncrease);
        b.Value(v.MaxManaIncrease);
        b.Value(v.MaxPhysicResistence);
        b.Value(v.MaxPoisonResistence);
        b.Value(v.MaxStaminaIncrease);
        b.Value(v.PhysicalResistance);
        b.Value(v.PoisonResistance);
        b.Value(v.ReflectPhysicalDamage);
        b.Value(v.SpellDamageIncrease);
        b.Value(v.StaminaIncrease);
        b.Value(v.StaminaRegeneration);
        b.Value(v.StatsCap);
        b.Value(v.Strength);
        b.Value(v.StrengthIncrease);
        b.Value(unchecked((System.Byte)v.StrLock));
        b.Value(v.SwingSpeedIncrease);
        b.Value(v.TithingPoints);
        b.Value(v.Weight);
        b.Value(v.WeightMax);
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.World v)
    {
        b.Value(F8_2(v));
        b.Value(v.RangeSize);
        b.Value(v.LastObject);
        b.Value(v.ObjectToRemove);
        b.Value(F8_44(v));
        b.Value(F8_45(v));
        b.Value(unchecked((System.Int32)F8_46(v)));
        b.Value(unchecked((System.Int32)F8_47(v)));
        b.Value(F8_48(v));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.Managers.TargetManager v)
    {
        b.Value(F9_0(v));
        b.Value(v.LastAttack);
        b.Value(v.SelectedTarget);
        b.Value(v.NewTargetSystemSerial);
        b.Value(unchecked((System.Int32)F9_9(v)));
        b.Value(F9_10(v));
        b.Value(unchecked((System.Int32)F9_11(v)));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.Managers.LastTargetInfo v)
    {
        b.Value(v.Graphic);
        b.Value(v.Serial);
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.Z);
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.IsometricLight v)
    {
        b.Value(F11_0(v));
        b.Value(F11_1(v));
        b.Value(F11_2(v));
        b.Value(F11_3(v));
        b.Value(F11_4(v));
        b.Value(F11_5(v));
        b.Value(F11_6(v));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.Scenes.WorldSettleGate v)
    {
        b.Value(v.JumpPixels);
        b.Value(v.TimeoutMs);
        b.Value(v.FadeMs);
        b.Value(v.HoldEnabled);
        b.Value(F12_4(v));
        b.Value(F12_6(v));
        b.Value(F12_7(v));
        b.Value(F12_8(v));
        b.Value(F12_9(v));
        b.Value(F12_10(v));
        b.Value(unchecked((System.Int32)F12_11(v)));
        b.Value(F12_12(v));
        b.Value(F12_13(v));
        b.Value(F12_14(v));
        b.Value(F12_15(v));
        b.Value(F12_16(v));
        b.Value(F12_17(v));
        b.Value(F12_18(v));
        b.Value(F12_19(v));
        b.Value(F12_20(v));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.GameEffect v)
    {
        b.Value(F13_6(v));
        b.Value(F13_7(v));
        b.Value(v.CanCreateExplosionEffect);
        b.Value(unchecked((System.Int32)v.Blend));
        b.Value(v.Duration);
        b.Value(v.IntervalInMs);
        b.Value(v.IsEnabled);
        b.Value(F13_17(v));
        b.Value(F13_18(v));
        b.Value(F13_19(v));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.Land v)
    {
        b.Value(v.AverageZ);
        b.Value(v.IsStretched);
        b.Value(v.MinZ);
        b.Value(v.NormalTop);
        b.Value(v.NormalRight);
        b.Value(v.NormalLeft);
        b.Value(v.NormalBottom);
        b.Value(v.OriginalGraphic);
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.Static v)
    {
        b.Value(F15_0(v));
        b.Value(v.IsVegetation);
        b.Value(v.Index);
        b.Value(F15_3(v));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.Multi v)
    {
        b.Value(F16_0(v));
        b.Value(F16_1(v));
        b.Value(v.IsCustom);
        b.Value(v.IsVegetation);
        b.Value(v.MultiOffsetX);
        b.Value(v.MultiOffsetY);
        b.Value(v.MultiOffsetZ);
        b.Value(v.IsMovable);
        b.Value(v.Offset);
        b.Value(unchecked((System.Int32)v.State));
        b.Value(F16_10(v));
        b.Value(v.IsHousePreview);
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.Managers.BoatMovingManager v)
    {
        b.Value(F17_0(v));
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.FixedEffect v)
    {
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.MovingEffect v)
    {
        b.Value(v.FixedDir);
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.DragEffect v)
    {
    }
    internal static void Write(ReplayCanonicalBuffer b, MUOC.Game.GameObjects.LightningEffect v)
    {
    }
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<IsDestroyed>k__BackingField")]
    private static extern ref System.Boolean F0_0(MUOC.Game.GameObjects.GameObject owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<IsPositionChanged>k__BackingField")]
    private static extern ref System.Boolean F0_1(MUOC.Game.GameObjects.GameObject owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_x")]
    private static extern ref System.UInt16 F0_11(MUOC.Game.GameObjects.GameObject owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_y")]
    private static extern ref System.UInt16 F0_12(MUOC.Game.GameObjects.GameObject owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_z")]
    private static extern ref System.SByte F0_13(MUOC.Game.GameObjects.GameObject owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "IsFlipped")]
    private static extern ref System.Boolean F0_29(MUOC.Game.GameObjects.GameObject owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_isMulti")]
    private static extern ref System.Boolean F2_0(MUOC.Game.GameObjects.Item owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_animIndex")]
    private static extern ref System.Byte F2_1(MUOC.Game.GameObjects.Item owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_executeAnimation")]
    private static extern ref System.Boolean F2_2(MUOC.Game.GameObjects.Item owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lastAnimationChangeTime")]
    private static extern ref System.Int64 F2_3(MUOC.Game.GameObjects.Item owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lastStepTime")]
    private static extern ref System.UInt32 F2_4(MUOC.Game.GameObjects.Item owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "Ordinal")]
    private static extern ref System.Int32 F2_9(MUOC.Game.GameObjects.Item owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<MultiGraphic>k__BackingField")]
    private static extern ref System.UInt16 F2_10(MUOC.Game.GameObjects.Item owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<MultiDistanceBonus>k__BackingField")]
    private static extern ref System.Int32 F2_11(MUOC.Game.GameObjects.Item owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_isDead")]
    private static extern ref System.Boolean F3_3(MUOC.Game.GameObjects.Mobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_isSA_Poisoned")]
    private static extern ref System.Boolean F3_4(MUOC.Game.GameObjects.Mobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "Ordinal")]
    private static extern ref System.Int32 F3_9(MUOC.Game.GameObjects.Mobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lastStepSoundTime")]
    private static extern ref System.Int64 F3_12(MUOC.Game.GameObjects.Mobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_isRunning")]
    private static extern ref System.Boolean F3_13(MUOC.Game.GameObjects.Mobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_notorietyFlag")]
    private static extern ref MUOC.Game.Data.NotorietyFlag F3_14(MUOC.Game.GameObjects.Mobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_stepSoundOffset")]
    private static extern ref System.Int32 F3_15(MUOC.Game.GameObjects.Mobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_serverDirection")]
    private static extern ref MUOC.Game.Data.Direction F4_2(MUOC.Game.GameObjects.PlayerMobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_serverDirectionInitialized")]
    private static extern ref System.Boolean F4_3(MUOC.Game.GameObjects.PlayerMobile owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_timeToDelete")]
    private static extern ref System.UInt32 F8_2(MUOC.Game.World owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<ClientViewRange>k__BackingField")]
    private static extern ref System.Byte F8_44(MUOC.Game.World owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<SkillsRequested>k__BackingField")]
    private static extern ref System.Boolean F8_45(MUOC.Game.World owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Season>k__BackingField")]
    private static extern ref MUOC.Game.Managers.Season F8_46(MUOC.Game.World owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<OldSeason>k__BackingField")]
    private static extern ref MUOC.Game.Managers.Season F8_47(MUOC.Game.World owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<OldMusicIndex>k__BackingField")]
    private static extern ref System.Int32 F8_48(MUOC.Game.World owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_targetCursorId")]
    private static extern ref System.UInt32 F9_0(MUOC.Game.Managers.TargetManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<TargetingState>k__BackingField")]
    private static extern ref MUOC.Game.Managers.CursorTarget F9_9(MUOC.Game.Managers.TargetManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<IsTargeting>k__BackingField")]
    private static extern ref System.Boolean F9_10(MUOC.Game.Managers.TargetManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<TargetingType>k__BackingField")]
    private static extern ref MUOC.Game.Managers.TargetType F9_11(MUOC.Game.Managers.TargetManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_height")]
    private static extern ref System.Single F11_0(MUOC.Game.GameObjects.IsometricLight owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_overall")]
    private static extern ref System.Int32 F11_1(MUOC.Game.GameObjects.IsometricLight owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_realOveall")]
    private static extern ref System.Int32 F11_2(MUOC.Game.GameObjects.IsometricLight owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_personal")]
    private static extern ref System.Int32 F11_3(MUOC.Game.GameObjects.IsometricLight owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_realPersonal")]
    private static extern ref System.Int32 F11_4(MUOC.Game.GameObjects.IsometricLight owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<IsometricLevel>k__BackingField")]
    private static extern ref System.Single F11_5(MUOC.Game.GameObjects.IsometricLight owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<IsometricDirection>k__BackingField")]
    private static extern ref Microsoft.Xna.Framework.Vector3 F11_6(MUOC.Game.GameObjects.IsometricLight owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_started")]
    private static extern ref System.Boolean F12_4(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_facet")]
    private static extern ref System.Int32 F12_6(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_camX")]
    private static extern ref System.Double F12_7(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_camY")]
    private static extern ref System.Double F12_8(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_rebakes")]
    private static extern ref System.Int64 F12_9(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_resume")]
    private static extern ref System.Boolean F12_10(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_episode")]
    private static extern ref MUOC.Game.Scenes.WorldDiscontinuity F12_11(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_episodeStart")]
    private static extern ref System.Double F12_12(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_episodeHeld")]
    private static extern ref System.Int32 F12_13(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_episodePresentedUnsettled")]
    private static extern ref System.Int32 F12_14(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_holding")]
    private static extern ref System.Boolean F12_15(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_haveFrame")]
    private static extern ref System.Boolean F12_16(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_readySeen")]
    private static extern ref System.Boolean F12_17(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_timedOut")]
    private static extern ref System.Boolean F12_18(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_fadeStart")]
    private static extern ref System.Double F12_19(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_fade")]
    private static extern ref System.Single F12_20(MUOC.Game.Scenes.WorldSettleGate owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "CreatedGraphic")]
    private static extern ref System.UInt16 F13_6(MUOC.Game.GameObjects.GameEffect owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "CreatedHue")]
    private static extern ref System.UInt16 F13_7(MUOC.Game.GameObjects.GameEffect owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "TargetX")]
    private static extern ref System.UInt16 F13_17(MUOC.Game.GameObjects.GameEffect owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "TargetY")]
    private static extern ref System.UInt16 F13_18(MUOC.Game.GameObjects.GameEffect owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "TargetZ")]
    private static extern ref System.SByte F13_19(MUOC.Game.GameObjects.GameEffect owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<OriginalGraphic>k__BackingField")]
    private static extern ref System.UInt16 F15_0(MUOC.Game.GameObjects.Static owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "MapStaticOrdinal")]
    private static extern ref System.Int32 F15_3(MUOC.Game.GameObjects.Static owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_originalGraphic")]
    private static extern ref System.UInt16 F16_0(MUOC.Game.GameObjects.Multi owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "CotCreationCapabilityForCheck")]
    private static extern ref System.Boolean F16_1(MUOC.Game.GameObjects.Multi owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_canBeTransparent")]
    private static extern ref System.Int32 F16_10(MUOC.Game.GameObjects.Multi owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_timePacket")]
    private static extern ref System.UInt32 F17_0(MUOC.Game.Managers.BoatMovingManager owner);
    internal static void ValidateCoverage()
    {
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.GameObject), "<IsDestroyed>k__BackingField:System.Boolean|<IsPositionChanged>k__BackingField:System.Boolean|<TextContainer>k__BackingField:MUOC.Game.GameObjects.TextContainer|AllowedToDraw:System.Boolean|AlphaHue:System.Byte|AlphaSnap:System.Boolean|DrawnFrame:System.UInt32|FoliageIndex:System.SByte|FrameInfo:Microsoft.Xna.Framework.Rectangle|InChunkMesh:System.Boolean|InRecycler:System.Boolean|InTextOwners:System.Boolean|Incarnation:System.UInt32|IsFlipped:System.Boolean|MeshSpriteIndex:System.Int32|ObjectHandlesStatus:MUOC.Game.GameObjects.ObjectHandlesStatus|PendingBlock:System.Int32|PickSlot:System.Int32|PickStamp:System.UInt32|PriorityZ:System.Int16|ScreenPositionGen:System.Int32|TileCell:System.Byte|TileChunk:MUOC.Game.Map.Chunk|TileSeq:System.UInt64|_averageOverTime:MUOC.Utility.AverageOverTime|_textExpiredContainer:MUOC.Game.GameObjects.TextContainer|_textExpiredVersion:System.UInt32|_x:System.UInt16|_y:System.UInt16|_z:System.SByte");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.Entity), "EcsEntity:Friflo.Engine.ECS.Entity|EcsEntityEpoch:System.UInt32|EcsEntityHeld:System.Boolean|EcsEntitySerial:System.UInt32|HitsPercentage:System.Byte|HitsRequest:MUOC.Game.GameObjects.HitsRequestStatus|IsClicked:System.Boolean|_serial:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.Item), "<MultiDistanceBonus>k__BackingField:System.Int32|<MultiGraphic>k__BackingField:System.UInt16|ActiveEntryId:System.Int32|HeldBy:MUOC.Game.GameObjects.ItemTable|HeldKey:System.UInt32|HeldShared:System.Boolean|InItemPool:System.Boolean|ItemOffsetHeld:System.Boolean|MultiInfo:System.Nullable`1[[Microsoft.Xna.Framework.Rectangle, FNA, Version=26.10.0.0, Culture=neutral, PublicKeyToken=null]]|Opened:System.Boolean|Ordinal:System.Int32|WantUpdateMulti:System.Boolean|_animIndex:System.Byte|_executeAnimation:System.Boolean|_isMulti:System.Boolean|_lastAnimationChangeTime:System.Int64|_lastStepTime:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.Mobile), "EffectOrderStamp:System.Int32|EquipCache:MUOC.Game.WornCache|FrameCache:MUOC.Game.MobileFrameCache|Ordinal:System.Int32|OwnerTable:MUOC.Game.GameObjects.MobileTable|Preview:MUOC.Game.GameObjects.PreviewEquipment|TableKey:System.UInt32|Title:System.String|_isDead:System.Boolean|_isRunning:System.Boolean|_isSA_Poisoned:System.Boolean|_lastStepSoundTime:System.Int64|_notorietyFlag:MUOC.Game.Data.NotorietyFlag|_stepSoundOffset:System.Int32|_surfaceOverheadCache:System.Boolean|_surfaceOverheadCacheMaxZ:System.Int32|_surfaceOverheadCacheX:System.UInt16|_surfaceOverheadCacheY:System.UInt16");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.PlayerMobile), "<Pathfinder>k__BackingField:MUOC.Game.Pathfinder|<Walker>k__BackingField:MUOC.Game.Managers.WalkerManager|CorpseOpenSink:System.Collections.Generic.List`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|_serverDirection:MUOC.Game.Data.Direction|_serverDirectionInitialized:System.Boolean");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.Managers.WalkerManager), "<FastWalkStack>k__BackingField:MUOC.Game.Managers.FastWalkStack|CurrentPlayerZ:System.UInt16|CurrentWalkSequence:System.Byte|LastStepRequestTime:System.Int64|NewPlayerZ:System.UInt16|ResendPacketResync:System.Boolean|ServerDenies:System.Int32|StepInfos:MUOC.Game.Managers.StepInfo[]|StepsCount:System.Int32|UnacceptedPacketsCount:System.Int32|WalkSequence:System.Byte|WalkingFailed:System.Boolean|WantChangeCoordinates:System.Boolean|_player:MUOC.Game.GameObjects.PlayerMobile");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.Managers.StepInfo), "Accepted:System.Boolean|Direction:System.Byte|NoRotation:System.Boolean|OldDirection:System.Byte|Running:System.Boolean|Sequence:System.Byte|Timer:System.Int64|X:System.UInt16|Y:System.UInt16|Z:System.SByte");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.PlayerState), "<Skills>k__BackingField:MUOC.Game.Data.Skill[]|Abilities:MUOC.Game.Data.Ability[]|AutoOpenedCorpses:System.Collections.Generic.HashSet`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|ColdResistance:System.Int16|DamageIncrease:System.Int16|DamageMax:System.Int16|DamageMin:System.Int16|DeathScreenTimer:System.Int64|DefenseChanceIncrease:System.Int16|DexLock:MUOC.Game.Data.Lock|Dexterity:System.UInt16|DexterityIncrease:System.Int16|EnergyResistance:System.Int16|EnhancePotions:System.Int16|FasterCastRecovery:System.Int16|FasterCasting:System.Int16|FireResistance:System.Int16|Followers:System.Byte|FollowersMax:System.Byte|Gold:System.UInt32|HitChanceIncrease:System.Int16|HitPointsIncrease:System.Int16|HitPointsRegeneration:System.Int16|IntLock:MUOC.Game.Data.Lock|Intelligence:System.UInt16|IntelligenceIncrease:System.Int16|LowerManaCost:System.Int16|LowerReagentCost:System.Int16|Luck:System.UInt16|ManaIncrease:System.Int16|ManaRegeneration:System.Int16|ManualOpenedCorpses:System.Collections.Generic.HashSet`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|MaxColdResistence:System.Int16|MaxDefenseChanceIncrease:System.Int16|MaxEnergyResistence:System.Int16|MaxFireResistence:System.Int16|MaxHitPointsIncrease:System.Int16|MaxManaIncrease:System.Int16|MaxPhysicResistence:System.Int16|MaxPoisonResistence:System.Int16|MaxStaminaIncrease:System.Int16|PhysicalResistance:System.Int16|PoisonResistance:System.Int16|ReflectPhysicalDamage:System.Int16|SpellDamageIncrease:System.Int16|StaminaIncrease:System.Int16|StaminaRegeneration:System.Int16|StatsCap:System.Int16|StrLock:MUOC.Game.Data.Lock|Strength:System.UInt16|StrengthIncrease:System.Int16|SwingSpeedIncrease:System.Int16|TithingPoints:System.UInt32|Weight:System.UInt16|WeightMax:System.UInt16|_buffIcons:System.Collections.Generic.Dictionary`2[[MUOC.Game.Data.BuffIconType, muoc, Culture=neutral, PublicKeyToken=null],[MUOC.Game.Data.BuffIcon, muoc, Culture=neutral, PublicKeyToken=null]]");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.World), "<AsyncTurn>k__BackingField:MUOC.Game.AnimAsyncTurn|<AuraManager>k__BackingField:MUOC.Game.Managers.AuraManager|<BoatMovingManager>k__BackingField:MUOC.Game.Managers.BoatMovingManager|<ChatManager>k__BackingField:MUOC.Game.Managers.ChatManager|<ChunkPool>k__BackingField:MUOC.Game.Map.ChunkPool|<ClientFeatures>k__BackingField:MUOC.Game.Data.ClientFeatures|<ClientLockedFeatures>k__BackingField:MUOC.Game.Data.LockedFeatures|<ClientViewRange>k__BackingField:System.Byte|<CommandManager>k__BackingField:MUOC.Game.Managers.CommandManager|<ContainerManager>k__BackingField:MUOC.Game.Managers.ContainerManager|<CorpseManager>k__BackingField:MUOC.Game.Managers.CorpseManager|<DelayedObjectClickManager>k__BackingField:MUOC.Game.Managers.DelayedObjectClickManager|<Ecs>k__BackingField:MUOC.Game.WorldEcs|<HouseManager>k__BackingField:MUOC.Game.Managers.HouseManager|<IdleCadence>k__BackingField:MUOC.Game.IdleCadenceCache|<IgnoreManager>k__BackingField:MUOC.Game.Managers.IgnoreManager|<InfoBars>k__BackingField:MUOC.Game.Managers.InfoBarManager|<Items>k__BackingField:MUOC.Game.GameObjects.ItemTable|<Journal>k__BackingField:MUOC.Game.Managers.JournalManager|<Light>k__BackingField:MUOC.Game.GameObjects.IsometricLight|<Macros>k__BackingField:MUOC.Game.Managers.MacroManager|<Map>k__BackingField:MUOC.Game.Map.Map|<MapRecycler>k__BackingField:MUOC.Game.Map.MapObjectRecycler|<MeshPool>k__BackingField:MUOC.Renderer.MeshLayerPool|<MessageManager>k__BackingField:MUOC.Game.Managers.MessageManager|<Mobiles>k__BackingField:MUOC.Game.GameObjects.MobileTable|<NameOverHeadManager>k__BackingField:MUOC.Game.Managers.NameOverHeadManager|<OPL>k__BackingField:MUOC.Game.Managers.ObjectPropertiesListManager|<OldMusicIndex>k__BackingField:System.Int32|<OldSeason>k__BackingField:MUOC.Game.Managers.Season|<Party>k__BackingField:MUOC.Game.Managers.PartyManager|<Player>k__BackingField:MUOC.Game.GameObjects.PlayerMobile|<PlayerState>k__BackingField:MUOC.Game.PlayerState|<Reentry>k__BackingField:MUOC.Game.ReentryCache|<Season>k__BackingField:MUOC.Game.Managers.Season|<ServerName>k__BackingField:System.String|<SkillsGroupManager>k__BackingField:MUOC.Game.Managers.SkillsGroupManager|<SkillsRequested>k__BackingField:System.Boolean|<State>k__BackingField:MUOC.Game.WorldState|<TargetManager>k__BackingField:MUOC.Game.Managers.TargetManager|<UoAssist>k__BackingField:MUOC.Utility.Platforms.UoAssist|<WMapManager>k__BackingField:MUOC.Game.Managers.WorldMapEntityManager|<Weather>k__BackingField:MUOC.Game.Weather|<WorldTextManager>k__BackingField:MUOC.Game.Managers.WorldTextManager|<Writer>k__BackingField:MUOC.Game.WorldWriter|ActiveItemsCheckOverride:System.Nullable`1[[System.Boolean, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|ActiveItemsChecks:System.Int64|ActiveItemsMismatches:System.Int64|ActiveItemsObserver:System.Action`1[[System.String, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|ActiveSpellIcons:MUOC.Game.Managers.ActiveSpellIconsManager|ActiveVisitObserver:System.Action`1[[MUOC.Game.GameObjects.Item, muoc, Culture=neutral, PublicKeyToken=null]]|CustomHouseManager:MUOC.Game.Managers.HouseCustomizationManager|EffectsCheckOverride:System.Nullable`1[[System.Boolean, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|LastObject:System.UInt32|MapCallObserver:System.Action`1[[System.String, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|MissedActiveItems:System.Int32|ObjectToRemove:System.UInt32|RangeSize:Microsoft.Xna.Framework.Point|RemovalObserver:System.Action`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|StageObserver:System.Action`1[[MUOC.Game.WorldStage, muoc, Culture=neutral, PublicKeyToken=null]]|StepSystem:MUOC.Game.StepSystem|TextOwners:System.Collections.Generic.List`1[[MUOC.Game.GameObjects.Entity, muoc, Culture=neutral, PublicKeyToken=null]]|WarmupDone:System.Boolean|_activeCheckNextLog:System.UInt32|_activeItemsValid:System.Boolean|_activeSeen:System.Collections.Generic.HashSet`1[[MUOC.Game.GameObjects.Item, muoc, Culture=neutral, PublicKeyToken=null]]|_activeStore:MUOC.Game.ActiveItemStore|_activeTagQuery:Friflo.Engine.ECS.ArchetypeQuery|_allies:System.Collections.Generic.List`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|_allySet:System.Collections.Generic.HashSet`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|_animAdvance:MUOC.Game.MobileAnimationAdvanceSystem|_checkCorpses:System.Int64|_checkDestroyedLeft:System.Int64|_checkFrames:System.Int64|_checkHandles:System.Int64|_checkHits:System.Int64|_checkHitsWrong:System.Int64|_checkItems:System.Int64|_checkNextLog:System.UInt32|_checkTextMoved:System.Int64|_checkTextSkips:System.Int64|_checkUnlisted:System.Int64|_destroyedItems:System.Collections.Generic.List`1[[MUOC.Game.GameObjects.Item, muoc, Culture=neutral, PublicKeyToken=null]]|_destroyedMobiles:System.Collections.Generic.List`1[[MUOC.Game.GameObjects.Mobile, muoc, Culture=neutral, PublicKeyToken=null]]|_destroyedSeen:System.Int32|_dueMobiles:System.Collections.Generic.List`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|_dueObjects:System.Collections.Generic.List`1[[MUOC.Game.GameObjects.Mobile, muoc, Culture=neutral, PublicKeyToken=null]]|_effectManager:MUOC.Game.Managers.EffectManager|_itemAnimAdvance:MUOC.Game.ItemAnimationAdvanceSystem|_itemPool:MUOC.Game.ItemPool|_mobileClockStarted:System.Boolean|_picks:System.Collections.Generic.List`1[[MUOC.Game.World+WMapPick, muoc, Culture=neutral, PublicKeyToken=null]]|_scanItems:System.Collections.Generic.List`1[[MUOC.Game.GameObjects.Item, muoc, Culture=neutral, PublicKeyToken=null]]|_scanMobiles:System.Collections.Generic.List`1[[MUOC.Game.GameObjects.Mobile, muoc, Culture=neutral, PublicKeyToken=null]]|_spareSlots:MUOC.Game.Map.Chunk[]|_sweepBeyond:System.Collections.Generic.List`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|_sweepItemSet:System.Collections.Generic.HashSet`1[[MUOC.Game.GameObjects.Item, muoc, Culture=neutral, PublicKeyToken=null]]|_sweepMobiles:System.Collections.Generic.List`1[[MUOC.Game.GameObjects.Mobile, muoc, Culture=neutral, PublicKeyToken=null]]|_sweepStepping:System.Collections.Generic.List`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|_timeToDelete:System.UInt32|_toRemove:System.Collections.Generic.List`1[[System.UInt32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.Managers.TargetManager), "<IsTargeting>k__BackingField:System.Boolean|<MultiTargetInfo>k__BackingField:MUOC.Game.Managers.MultiTargetInfo|<TargetingState>k__BackingField:MUOC.Game.Managers.CursorTarget|<TargetingType>k__BackingField:MUOC.Game.Managers.TargetType|LastAttack:System.UInt32|LastTargetInfo:MUOC.Game.Managers.LastTargetInfo|NewTargetSystemSerial:System.UInt32|SelectedTarget:System.UInt32|_lastDataBuffer:System.Byte[]|_targetCallback:System.Action`1[[MUOC.Game.GameObjects.GameObject, muoc, Culture=neutral, PublicKeyToken=null]]|_targetCursorId:System.UInt32|_world:MUOC.Game.World");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.Managers.LastTargetInfo), "Graphic:System.UInt16|Serial:System.UInt32|X:System.UInt16|Y:System.UInt16|Z:System.SByte");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.IsometricLight), "<IsometricDirection>k__BackingField:Microsoft.Xna.Framework.Vector3|<IsometricLevel>k__BackingField:System.Single|_height:System.Single|_overall:System.Int32|_personal:System.Int32|_realOveall:System.Int32|_realPersonal:System.Int32");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.Scenes.WorldSettleGate), "EpisodeEnded:System.Action`5[[MUOC.Game.Scenes.WorldDiscontinuity, muoc, Culture=neutral, PublicKeyToken=null],[System.Double, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e],[System.Int32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e],[System.Int32, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e],[System.Boolean, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]|FadeMs:System.Double|HoldEnabled:System.Boolean|JumpPixels:System.Double|Stats:MUOC.Game.Scenes.WorldSettleGate+SettleStats|TimeoutMs:System.Double|_camX:System.Double|_camY:System.Double|_episode:MUOC.Game.Scenes.WorldDiscontinuity|_episodeHeld:System.Int32|_episodePresentedUnsettled:System.Int32|_episodeStart:System.Double|_facet:System.Int32|_fade:System.Single|_fadeStart:System.Double|_haveFrame:System.Boolean|_holding:System.Boolean|_pass:System.Object|_readySeen:System.Boolean|_rebakes:System.Int64|_resume:System.Boolean|_started:System.Boolean|_timedOut:System.Boolean");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.GameEffect), "AnchorAnimationsForTests:MUOC.Assets.AnimationsLoader|AnchorMotion:MUOC.Game.EffectAnchorMotion|AnchorResolverForTests:System.Nullable`1[[MUOC.Game.Data.RenderFactResolver, muoc, Culture=neutral, PublicKeyToken=null]]|AnimDataFrame:MUOC.Assets.AnimDataFrame|Blend:MUOC.Game.Data.GraphicEffectBlendMode|CanCreateExplosionEffect:System.Boolean|CreatedGraphic:System.UInt16|CreatedHue:System.UInt16|Duration:System.Int64|EcsEntity:Friflo.Engine.ECS.Entity|InEffectPool:System.Boolean|IntervalInMs:System.UInt32|IsEnabled:System.Boolean|Next:MUOC.Game.GameObjects.GameEffect|Previous:MUOC.Game.GameObjects.GameEffect|Source:MUOC.Game.GameObjects.GameObject|Target:MUOC.Game.GameObjects.GameObject|TargetX:System.UInt16|TargetY:System.UInt16|TargetZ:System.SByte|_manager:MUOC.Game.Managers.EffectManager");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.Land), "AverageZ:System.SByte|IsStretched:System.Boolean|MinZ:System.SByte|NormalBottom:Microsoft.Xna.Framework.Vector3|NormalLeft:Microsoft.Xna.Framework.Vector3|NormalRight:Microsoft.Xna.Framework.Vector3|NormalTop:Microsoft.Xna.Framework.Vector3|OriginalGraphic:System.UInt16|YOffsets:MUOC.Renderer.UltimaBatcher2D+YOffsets");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.Static), "<OriginalGraphic>k__BackingField:System.UInt16|CotCreationCapabilityForCheck:System.Boolean|Index:System.Int32|IsVegetation:System.Boolean|MapStaticOrdinal:System.Int32|_canBeTransparent:System.Int32");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.Multi), "CotCreationCapabilityForCheck:System.Boolean|IsCustom:System.Boolean|IsHousePreview:System.Boolean|IsMovable:System.Boolean|IsVegetation:System.Boolean|MultiOffsetX:System.Int32|MultiOffsetY:System.Int32|MultiOffsetZ:System.Int32|Offset:Microsoft.Xna.Framework.Vector3|State:MUOC.Game.Managers.CUSTOM_HOUSE_MULTI_OBJECT_FLAGS|_canBeTransparent:System.Int32|_originalGraphic:System.UInt16");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.Managers.BoatMovingManager), "_system:MUOC.Game.BoatStepSystem|_timePacket:System.UInt32|_world:MUOC.Game.World");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.FixedEffect), "");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.MovingEffect), "FixedDir:System.Boolean");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.DragEffect), "");
        ReplaySemanticCoverage.RequireFields(typeof(MUOC.Game.GameObjects.LightningEffect), "");
    }
}
#endif
