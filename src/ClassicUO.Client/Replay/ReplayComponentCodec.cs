// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using ClassicUO.Ecs;
namespace ClassicUO.Replay;

// Explicit field writes: no native layout, struct padding, process handles or boxed components.
internal static class ReplayComponentCodec
{
    internal const ushort Schema = 1;
    internal static void Write(ReplayCanonicalBuffer b, Record entity)
    {
        int components = 0, tags = 0;
        if (Records.TryGet<ClassicUO.Ecs.ActiveItemEntry>(entity, out var value1)) { b.Value((ushort)1); Write(b, value1); components++; }
        if (Records.TryGet<ClassicUO.Ecs.AnimationState>(entity, out var value2)) { b.Value((ushort)2); Write(b, value2); components++; }
        if (Records.TryGet<ClassicUO.Ecs.AnimationTimer>(entity, out var value3)) { b.Value((ushort)3); Write(b, value3); components++; }
        if (Records.TryGet<ClassicUO.Ecs.BoatSteps>(entity, out var value4)) { b.Value((ushort)4); Write(b, value4); components++; }
        if (Records.TryGet<ClassicUO.Ecs.ContainedIn>(entity, out var value5)) { b.Value((ushort)5); Write(b, value5); components++; }
        if (Records.TryGet<ClassicUO.Ecs.EffectState>(entity, out var value6)) { b.Value((ushort)6); Write(b, value6); components++; }
        if (Records.TryGet<ClassicUO.Ecs.EntityName>(entity, out var value7)) { b.Value((ushort)7); Write(b, value7); components++; }
        if (Records.TryGet<ClassicUO.Ecs.EquipmentSlots>(entity, out var value8)) { b.Value((ushort)8); Write(b, value8); components++; }
        if (Records.TryGet<ClassicUO.Ecs.EquippedOn>(entity, out var value9)) { b.Value((ushort)9); Write(b, value9); components++; }
        if (Records.TryGet<ClassicUO.Ecs.Facing>(entity, out var value10)) { b.Value((ushort)10); Write(b, value10); components++; }
        if (Records.TryGet<ClassicUO.Ecs.Flags>(entity, out var value11)) { b.Value((ushort)11); Write(b, value11); components++; }
        if (Records.TryGet<ClassicUO.Ecs.Graphic>(entity, out var value12)) { b.Value((ushort)12); Write(b, value12); components++; }
        if (Records.TryGet<ClassicUO.Ecs.Hue>(entity, out var value13)) { b.Value((ushort)13); Write(b, value13); components++; }
        if (Records.TryGet<ClassicUO.Ecs.ItemData>(entity, out var value14)) { b.Value((ushort)14); Write(b, value14); components++; }
        if (Records.TryGet<ClassicUO.Ecs.ItemDrawRow>(entity, out var value15)) { b.Value((ushort)15); Write(b, value15); components++; }
        if (Records.TryGet<ClassicUO.Ecs.ItemOffset>(entity, out var value16)) { b.Value((ushort)16); Write(b, value16); components++; }
        if (Records.TryGet<ClassicUO.Ecs.ItemPrice>(entity, out var value17)) { b.Value((ushort)17); Write(b, value17); components++; }
        if (Records.TryGet<ClassicUO.Ecs.ItemTraits>(entity, out var value18)) { b.Value((ushort)18); Write(b, value18); components++; }
        if (Records.TryGet<ClassicUO.Ecs.MobileClock>(entity, out var value19)) { b.Value((ushort)19); Write(b, value19); components++; }
        if (Records.TryGet<ClassicUO.Ecs.MobileInputs>(entity, out var value20)) { b.Value((ushort)20); Write(b, value20); components++; }
        if (Records.TryGet<ClassicUO.Ecs.MobileNotoriety>(entity, out var value21)) { b.Value((ushort)21); Write(b, value21); components++; }
        if (Records.TryGet<ClassicUO.Ecs.MobileRenderState>(entity, out var value22)) { b.Value((ushort)22); Write(b, value22); components++; }
        if (Records.TryGet<ClassicUO.Ecs.MobileTraits>(entity, out var value23)) { b.Value((ushort)23); Write(b, value23); components++; }
        if (Records.TryGet<ClassicUO.Ecs.Position>(entity, out var value24)) { b.Value((ushort)24); Write(b, value24); components++; }
        if (Records.TryGet<ClassicUO.Ecs.Serial>(entity, out var value25)) { b.Value((ushort)25); Write(b, value25); components++; }
        if (Records.TryGet<ClassicUO.Ecs.SpellbookContent>(entity, out var value26)) { b.Value((ushort)26); Write(b, value26); components++; }
        if (Records.TryGet<ClassicUO.Ecs.Steps>(entity, out var value27)) { b.Value((ushort)27); Write(b, value27); components++; }
        if (Records.TryGet<ClassicUO.Ecs.Vitals>(entity, out var value28)) { b.Value((ushort)28); Write(b, value28); components++; }
        ReplayAdmission.Require(components == Records.ComponentCount(entity), "unregistered required semantic component");
        b.Value((ushort)0);
        if (Records.HasTag<EquipmentDirty>(entity)) { b.Value((byte)1); tags++; }
        if (Records.HasTag<ItemActive>(entity)) { b.Value((byte)2); tags++; }
        if (Records.HasTag<ItemTag>(entity)) { b.Value((byte)3); tags++; }
        if (Records.HasTag<MobileTag>(entity)) { b.Value((byte)4); tags++; }
        if (Records.HasTag<MultiTag>(entity)) { b.Value((byte)5); tags++; }
        if (Records.HasTag<OnGround>(entity)) { b.Value((byte)6); tags++; }
        if (Records.HasTag<PlayerTag>(entity)) { b.Value((byte)7); tags++; }
        ReplayAdmission.Require(tags == Records.TagCount(entity), "unregistered required semantic tag");
        b.Value((byte)0);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.ActiveItemEntry v)
    {
        b.Value(v.Serial);
        b.Value(v.Slot);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.AnimationState v)
    {
        b.Value(unchecked((System.UInt32)v.Flags));
        b.Value(v.Body);
        b.Value(v.ServerGroup);
        b.Value(v.Facing);
        b.Value(v.Frame);
        b.Value(v.Group);
        b.Value(v.Dir);
        b.Value(v.MountGroup);
        b.Value(v.MountBody);
        b.Value(v.MountOffsetY);
        b.Value(v.SitX);
        b.Value(v.SitY);
        b.Value(v.NextFrameTime);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.AnimationTimer v)
    {
        b.Value(v.Frame);
        b.Value(v.FrameCount);
        b.Value(v.Interval);
        b.Value(v.RepeatMode);
        b.Value(v.RepeatModeCount);
        b.Value(v.Repeat);
        b.Value(v.Forward);
        b.Value(v.FromServer);
        b.Value(v.Group);
        b.Value(v.ExecuteAnimation);
        b.Value(v.AnimDue);
        b.Value(v.IdleDue);
        b.Value(v.ActionFrames);
        b.Value(v.UsedLayer);
    }
    internal static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.BoatSteps v)
    {
        Write(b, v.Ring);
        b.Value(v.Head);
        b.Value(v.Count);
        b.Value(v.LastStepTime);
        ReplayAdmission.Require(v.PassengerCount >= 0 && v.PassengerCount <= (v.Passengers?.Length ?? 0), "boat passenger count");
        b.Value(v.PassengerCount);
        for (int i = 0; i < v.PassengerCount; i++) Write(b, v.Passengers[i]);
        b.Value(v.PassengerCount);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.BoatPassenger v)
    {
        b.Value(v.Serial);
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.Z);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.BoatStepRing v)
    {
        for (int i = 0; i < 6; i++) Write(b, v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.BoatStepEntry v)
    {
        b.Value(v.TimeDiff);
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.Z);
        b.Value(v.Speed);
        b.Value(v.Direction);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.ContainedIn v)
    {
        b.Value(v.Parent);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.EffectState v)
    {
        b.Value(v.Ends);
        b.Value(v.SourceX);
        b.Value(v.SourceY);
        b.Value(v.SourceZ);
        b.RecordReference(v.SourceEntity);
        b.RecordReference(v.TargetEntity);
        b.Value(v.Kind);
        b.Value(v.Blend);
        b.Value(v.AnimIndex);
        b.Value(v.Flags);
        b.Value(v.Graphic);
        b.Value(v.AnimGraphic);
        b.Value(v.Hue);
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.TargetX);
        b.Value(v.TargetY);
        b.Value(v.Z);
        b.Value(v.TargetZ);
        b.Value(v.Interval);
        b.Value(v.Duration);
        b.Value(v.NextChange);
        b.Value(v.OffsetX);
        b.Value(v.OffsetY);
        b.Value(v.OffsetZ);
        b.Value(v.Angle);
        b.Value(v.SourceSerial);
        b.Value(v.TargetSerial);
        b.Value(v.MoveTime);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.EntityName v)
    {
        b.Value(v.Value);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.EquipmentSlots v)
    {
        Write(b, v.Worn);
        Write(b, v.Slots);
        b.Value(v.Count);
        b.Value(v.CloakAnchor);
        b.Value(v.DirOrder);
        Write(b, v.DirectionLayers);
        Write(b, v.DirectionKey);
        b.Value(v.DirectionCount);
        b.Value(v.DirectionGroup);
        b.Value(v.DirectionFlags);
        b.Value(v.DirectionBody);
        Write(b, v.CanonicalBodies);
        b.Value(v.CanonicalCount);
        b.Value(v.MountItem);
        b.Value(v.MountGraphic);
        b.Value(v.MountAnimId);
        b.Value(v.MountHue);
        b.Value(v.Mounted);
        Write(b, v.Hand1);
        Write(b, v.Hand2);
        Write(b, v.LightItems);
        Write(b, v.LightBefore);
        b.Value(v.LightCount);
        b.Value(v.Version);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.EquipSlotArray v)
    {
        for (int i = 0; i < 25; i++) Write(b, v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.EquipSlot v)
    {
        b.Value(v.Item);
        b.Value(v.Graphic);
        b.Value(v.AnimId);
        b.Value(v.DrawBody);
        b.Value(v.Hue);
        b.Value(v.ConvColor);
        b.Value(v.Layer);
        b.Value(unchecked((System.Byte)v.Bits));
        b.Value(v.Group);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.EquipmentOrderKey v)
    {
        for (int i = 0; i < 25; i++) b.Value(v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.EquipmentOrderLayers v)
    {
        for (int i = 0; i < 25; i++) b.Value(v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.EquippedOn v)
    {
        b.Value(v.Parent);
        b.Value(v.Layer);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.Facing v)
    {
        b.Value(v.Value);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.Flags v)
    {
        b.Value(v.Value);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.Graphic v)
    {
        b.Value(v.Value);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.HandItem v)
    {
        b.Value(v.Present);
        b.Value(v.IsLight);
        b.Value(v.AnimId);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.Hue v)
    {
        b.Value(v.Value);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.ItemData v)
    {
        b.Value(v.Stamp);
        b.Value(v.Amount);
        b.Value(v.Layer);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.ItemDrawRow v)
    {
        b.Value(v.Graphic);
        b.Value(v.Hue);
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.Amount);
        b.Value(v.Z);
        b.Value(v.Flags);
        b.Value(v.Layer);
        b.Value(v.Bits);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.ItemOffset v)
    {
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.Z);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.ItemPrice v)
    {
        b.Value(v.Value);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.ItemTraits v)
    {
        b.Value(v.LightId);
        b.Value(unchecked((System.Byte)v.Bits));
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.LightBeforeArray v)
    {
        for (int i = 0; i < 25; i++) b.Value(v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.LightItemArray v)
    {
        for (int i = 0; i < 25; i++) b.Value(v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.MobileClock v)
    {
        b.Value(v.AnimDue);
        b.Value(v.IdleDue);
        b.Value(unchecked((System.Byte)v.Flags));
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.MobileInputs v)
    {
        b.Value(unchecked((System.UInt32)v.Flags));
        b.Value(v.Body);
        b.Value(v.Facing);
        b.Value(v.Notoriety);
        b.Value(unchecked((System.Byte)v.HueBits));
        b.Value(v.LastStepTime);
        b.Value(v.WalkingDelay);
        b.Value(v.SpeedMode);
        b.Value(v.Pushes);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.MobileNotoriety v)
    {
        b.Value(v.Value);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.MobileRenderState v)
    {
        b.Value(v.OverrideHue);
        b.Value(v.Alpha);
        b.Value(v.OffsetX);
        b.Value(v.OffsetY);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.MobileTraits v)
    {
        b.Value(v.Race);
        b.Value(v.SpeedMode);
        b.Value(unchecked((System.Byte)v.Bits));
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.Position v)
    {
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.Z);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.Serial v)
    {
        b.Value(v.Value);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.SpellbookContent v)
    {
        b.Value(v.Spells);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.Steps v)
    {
        Write(b, v.Ring);
        b.Value(v.Head);
        b.Value(v.Count);
        b.Value(v.LastStepTime);
        b.Value(v.OffsetX);
        b.Value(v.OffsetY);
        b.Value(v.OffsetZ);
        b.Value(v.FrontDuration);

        // step_pace_slow: written only when set (never with the switch off), so recordings made without it keep their bytes.
        // This encoding is write-only and only feeds the digest, so it needs no presence marker (nothing reads it back).
        if (v.FrontStretched)
        {
            b.Value(v.FrontStretched);
        }

        Write(b, v.Cadence);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.StepCadence v)
    {
        Write(b, v.Samples);
        b.Value(v.Count);
        b.Value(v.Next);
        b.Value(v.Mode);
        b.Value(v.TurnSinceMove);
        b.Value(v.Anchor);
        b.Value(v.LastMove);

        if (v.Held != 0)
        {
            b.Value(v.Held);
            b.Value(v.HeldUntil);
        }
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.StepIntervals v)
    {
        for (int i = 0; i < 8; i++) b.Value(v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.StepRing v)
    {
        for (int i = 0; i < 7; i++) Write(b, v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.StepEntry v)
    {
        b.Value(v.X);
        b.Value(v.Y);
        b.Value(v.Z);
        b.Value(v.Direction);
        b.Value(v.Run);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.Vitals v)
    {
        b.Value(v.Hits);
        b.Value(v.HitsMax);
        b.Value(v.Stamina);
        b.Value(v.StaminaMax);
        b.Value(v.Mana);
        b.Value(v.ManaMax);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.WornLayers v)
    {
        Write(b, v.Serials);
        Write(b, v.Counts);
        b.Value(v.Look);
        b.Value(v.Version);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.WornCountArray v)
    {
        for (int i = 0; i < 29; i++) b.Value(v[i]);
    }
    private static void Write(ReplayCanonicalBuffer b, in ClassicUO.Ecs.WornLayerArray v)
    {
        for (int i = 0; i < 29; i++) b.Value(v[i]);
    }
    internal static void ValidateCoverage()
    {
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.ActiveItemEntry), "Handle:System.Int32|Serial:System.UInt32|Slot:System.Int32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.AnimationState), "Body:System.UInt16|Dir:System.Byte|Facing:System.Byte|Flags:ClassicUO.Ecs.AnimStateFlags|Frame:System.Byte|Group:System.Byte|MountBody:System.UInt16|MountGroup:System.Byte|MountOffsetY:System.Int16|NextFrameTime:System.UInt32|ServerGroup:System.Byte|SitX:System.Int16|SitY:System.Int16");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.AnimationTimer), "ActionFrames:System.Byte|AnimDue:System.Int64|ExecuteAnimation:System.Boolean|Forward:System.Boolean|Frame:System.Byte|FrameCount:System.Byte|FromServer:System.Boolean|Group:System.Byte|IdleDue:System.Int64|Interval:System.Byte|Repeat:System.Boolean|RepeatMode:System.UInt16|RepeatModeCount:System.UInt16|UsedLayer:System.Boolean");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.BoatPassenger), "Serial:System.UInt32|X:System.Int32|Y:System.Int32|Z:System.Int32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.BoatStepEntry), "Direction:System.Byte|Speed:System.Byte|TimeDiff:System.Int32|X:System.UInt16|Y:System.UInt16|Z:System.SByte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.BoatStepRing), "_e:ClassicUO.Ecs.BoatStepEntry");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.BoatSteps), "Count:System.Byte|Head:System.Byte|LastStepTime:System.UInt32|PassengerCount:System.Int32|Passengers:ClassicUO.Ecs.BoatPassenger[]|Ring:ClassicUO.Ecs.BoatStepRing");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.ContainedIn), "Parent:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.EffectState), "Angle:System.Single|AnimGraphic:System.UInt16|AnimIndex:System.Byte|Blend:System.Byte|Duration:System.Int64|Ends:System.Byte|Flags:System.Byte|Graphic:System.UInt16|Hue:System.UInt16|Interval:System.UInt32|Kind:System.Byte|MoveTime:System.UInt32|NextChange:System.Int64|OffsetX:System.Single|OffsetY:System.Single|OffsetZ:System.Single|SourceEntity:" + Records.HandleTypeName + "|SourceSerial:System.UInt32|SourceX:System.UInt16|SourceY:System.UInt16|SourceZ:System.SByte|TargetEntity:" + Records.HandleTypeName + "|TargetSerial:System.UInt32|TargetX:System.UInt16|TargetY:System.UInt16|TargetZ:System.SByte|X:System.UInt16|Y:System.UInt16|Z:System.SByte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.EntityName), "Value:System.String");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.EquipSlot), "AnimId:System.UInt16|Bits:ClassicUO.Ecs.EquipSlotBits|ConvColor:System.UInt16|DrawBody:System.UInt16|Graphic:System.UInt16|Group:System.Byte|Hue:System.UInt16|Item:System.UInt32|Layer:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.EquipSlotArray), "_e:ClassicUO.Ecs.EquipSlot");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.EquipmentOrderKey), "_element:System.UInt16");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.EquipmentOrderLayers), "_element:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.EquipmentSlots), "CanonicalBodies:ClassicUO.Ecs.EquipmentOrderKey|CanonicalCount:System.Byte|CloakAnchor:System.Byte|Count:System.Byte|DirOrder:System.UInt16|DirectionBody:System.UInt16|DirectionCount:System.Byte|DirectionFlags:System.Byte|DirectionGroup:System.Byte|DirectionKey:ClassicUO.Ecs.EquipmentOrderKey|DirectionLayers:ClassicUO.Ecs.EquipmentOrderLayers|Hand1:ClassicUO.Ecs.HandItem|Hand2:ClassicUO.Ecs.HandItem|LightBefore:ClassicUO.Ecs.LightBeforeArray|LightCount:System.Byte|LightItems:ClassicUO.Ecs.LightItemArray|MountAnimId:System.UInt16|MountGraphic:System.UInt16|MountHue:System.UInt16|MountItem:System.UInt32|Mounted:System.Boolean|Slots:ClassicUO.Ecs.EquipSlotArray|Version:System.UInt32|Worn:ClassicUO.Ecs.WornLayers");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.EquippedOn), "Layer:System.Byte|Parent:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.Facing), "Value:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.Flags), "Value:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.Graphic), "Value:System.UInt16");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.HandItem), "AnimId:System.UInt16|IsLight:System.Boolean|Present:System.Boolean");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.Hue), "Value:System.UInt16");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.ItemData), "Amount:System.UInt16|Layer:System.Byte|Stamp:System.UInt64");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.ItemDrawRow), "Amount:System.UInt16|Bits:System.Byte|Flags:System.Byte|Graphic:System.UInt16|Hue:System.UInt16|Layer:System.Byte|X:System.UInt16|Y:System.UInt16|Z:System.SByte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.ItemOffset), "X:System.Single|Y:System.Single|Z:System.Single");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.ItemPrice), "Value:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.ItemTraits), "Bits:ClassicUO.Ecs.ItemTraitBits|LightId:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.LightBeforeArray), "_e:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.LightItemArray), "_e:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.MobileClock), "AnimDue:System.Int64|Flags:ClassicUO.Ecs.MobileClockFlags|IdleDue:System.Int64");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.MobileInputs), "Body:System.UInt16|Facing:System.Byte|Flags:ClassicUO.Ecs.AnimStateFlags|HueBits:ClassicUO.Ecs.MobileHueBits|LastStepTime:System.UInt32|Notoriety:System.Byte|Pushes:System.UInt32|SpeedMode:System.Byte|WalkingDelay:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.MobileNotoriety), "Value:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.MobileRenderState), "Alpha:System.Byte|OffsetX:System.Int16|OffsetY:System.Int16|OverrideHue:System.UInt16");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.MobileTraits), "Bits:ClassicUO.Ecs.MobileTraitBits|Race:System.Byte|SpeedMode:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.Position), "X:System.UInt16|Y:System.UInt16|Z:System.SByte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.Serial), "Value:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.SpellbookContent), "Spells:System.UInt64");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.StepCadence), "Anchor:System.UInt32|Count:System.Byte|Held:System.Byte|HeldUntil:System.UInt32|LastMove:System.UInt32|Mode:System.Byte|Next:System.Byte|Samples:ClassicUO.Ecs.StepIntervals|TurnSinceMove:System.Boolean");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.StepEntry), "Direction:System.Byte|Run:System.Boolean|X:System.Int32|Y:System.Int32|Z:System.SByte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.StepIntervals), "_e:System.UInt16");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.StepRing), "_e:ClassicUO.Ecs.StepEntry");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.Steps), "Cadence:ClassicUO.Ecs.StepCadence|Count:System.Byte|FrontDuration:System.UInt16|FrontStretched:System.Boolean|Head:System.Byte|LastStepTime:System.UInt32|OffsetX:System.Single|OffsetY:System.Single|OffsetZ:System.Single|Ring:ClassicUO.Ecs.StepRing");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.Vitals), "Hits:System.UInt16|HitsMax:System.UInt16|Mana:System.UInt16|ManaMax:System.UInt16|Stamina:System.UInt16|StaminaMax:System.UInt16");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.WornCountArray), "_e:System.Byte");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.WornLayerArray), "_e:System.UInt32");
        ReplaySemanticCoverage.RequireFields(typeof(ClassicUO.Ecs.WornLayers), "Counts:ClassicUO.Ecs.WornCountArray|Look:System.UInt32|Serials:ClassicUO.Ecs.WornLayerArray|Version:System.UInt64");
    }
}
#endif
