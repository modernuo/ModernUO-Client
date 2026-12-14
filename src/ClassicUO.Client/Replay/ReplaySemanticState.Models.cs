// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Utility.Collections;
using Microsoft.Xna.Framework;

namespace ClassicUO.Replay;

internal sealed partial class ReplaySemanticState
{
    private void WriteExtendedModels()
    {
        ReplayAdmission.Require(World.CustomHouseManager == null, "UNSUPPORTED_INPUT: local house customization model");
        var held = Client.Game.UO.GameCursor.ItemHold;
        ReplayAdmission.Require(!held.Enabled && !held.Dropped, "UNSUPPORTED_INPUT: held-item local action history has no registered typed action");
        WriteHeldItem(held);
        var target = World.TargetManager;
        ReplayAdmission.Require(TargetCallback(target) == null, "UNSUPPORTED_INPUT: unregistered target delegate");
        _bytes.Bytes(TargetBuffer(target));
        var multi = target.MultiTargetInfo; _bytes.Value(multi != null);
        if (multi != null)
        {
            _bytes.Value(multi.Model); _bytes.Value(multi.XOff); _bytes.Value(multi.YOff); _bytes.Value(multi.ZOff); _bytes.Value(multi.Hue);
        }
        int n = 0;
        foreach (ushort icon in SpellIcons(World.ActiveSpellIcons)) { RequireKeySlot(n); _keys[n++] = icon; }
        _keys.AsSpan(0, n).Sort(); _bytes.Value(n);
        for (int i = 0; i < n; i++) _bytes.Value(_keys[i]);
        var boats = BoatOrder(World.BoatMovingManager.Steps); _bytes.Value(boats.Count);
        // Preserve the production dictionary's visiting order: a boat can move another boat as a passenger.
        foreach (var boat in boats) { _bytes.Value(boat.Key); ReplayComponentCodec.Write(_bytes, boat.Value); }
        WriteSerialList(BoatDue(World.BoatMovingManager.Steps)); WriteSerialList(BoatGone(World.BoatMovingManager.Steps));
        World.IdleCadence.WriteReplayState(_bytes);
        World.Reentry.WriteReplayState(_bytes);
        WriteWorldText(World.WorldTextManager);
    }

    private void WriteHeldItem(ItemHold held)
    {
        _bytes.Value(held.MouseOffset);
        _bytes.Value(held.IsFixedPosition);
        _bytes.Value(held.IgnoreFixedPosition);
        _bytes.Value(held.FixedX);
        _bytes.Value(held.FixedY);
        _bytes.Value(held.OnGround);
        _bytes.Value(held.X);
        _bytes.Value(held.Y);
        _bytes.Value(held.Z);
        _bytes.Value(held.Container);
        _bytes.Value(held.Serial);
        _bytes.Value(held.Graphic);
        _bytes.Value(held.DisplayedGraphic);
        _bytes.Value(held.IsGumpTexture);
        _bytes.Value(held.Hue);
        _bytes.Value(held.Amount);
        _bytes.Value(held.TotalAmount);
        _bytes.Value(held.IsStackable);
        _bytes.Value(held.IsPartialHue);
        _bytes.Value(held.IsWearable);
        _bytes.Value(held.HasAlpha);
        _bytes.Value((byte)held.Layer);
        _bytes.Value((byte)held.Flags);
        _bytes.Value(held.Dropped);
        _bytes.Value(held.UpdatedInWorld);
        _bytes.Value(held.Enabled);
    }

    private void WriteSerialList(List<uint> serials)
    {
        _bytes.Value(serials.Count); foreach (uint serial in serials) _bytes.Value(serial);
    }

    private void WriteWorldText(WorldTextManager manager)
    {
        _bytes.Value(TextPruneAt(manager));
        var first = TextFirst(manager);
        int count = 0, draw = -1, tail = -1;
        for (var node = first; node != null; node = node.DRight)
        {
            ReplayAdmission.Require(count <= Capacity, "world text cycle/overflow");
            if (node == TextDrawPointer(manager)) draw = count;
            if (node == TextTail(manager)) tail = count;
            if (node != first) WriteTextObject(node);
            count++;
        }
        _bytes.Value(count); _bytes.Value(draw); _bytes.Value(tail);
        _bytes.Value(TextTailValid(manager));
        // Tail validity is relative to the global link version; absolute pooled-object history is not an input.
        _bytes.Value(TextTailVersion(manager) == TextObject.LinkVersion);
        var bounds = TextBounds(manager); _bytes.Value(bounds.Count); foreach (var rectangle in bounds) _bytes.Value(rectangle);
        var damages = TextDamages(manager); _bytes.Value(damages.Count);
        foreach (var damage in damages)
        {
            _bytes.Value(damage.Key); _bytes.Value(damage.Value.IsDestroyed); _bytes.Value(damage.Value.ParentReused);
            WriteSelection(damage.Value.Parent); _bytes.Value(DamageRectangle(damage.Value));
            var messages = DamageMessages(damage.Value); _bytes.Value(messages.Count);
            for (int i = 0; i < messages.Count; i++) WriteTextObject(messages.GetAt(i));
        }
        var substitutions = TextSubstitutions(manager); _bytes.Value(substitutions.Count);
        foreach (var substitution in substitutions) { _bytes.Value(substitution.Item1); _bytes.Value(substitution.Item2); }
        WriteSerialList(TextRemovals(manager));
    }

    private void WriteTextObject(TextObject text)
    {
        _bytes.Value(text.Alpha); _bytes.Value(text.Hue); _bytes.Value(text.IsDestroyed); _bytes.Value(text.IsTransparent);
        _bytes.Value(text.Time); _bytes.Value(text.SecondTime); _bytes.Value((byte)text.Type); _bytes.Value(text.IsTextGump);
        _bytes.Value(text.X); _bytes.Value(text.Y); _bytes.Value(text.OffsetY);
        if (text.Owner is Entity owner)
        {
            _bytes.Value(true);
            var identity = Actions.IdentityOf(owner, text.OwnerIncarnation);
            _bytes.Value(identity.Serial); _bytes.Value(identity.Generation);
        }
        else { _bytes.Value(false); WriteSelection(text.Owner); }
        _bytes.Value(text.Owner == null || text.Owner.Incarnation == text.OwnerIncarnation);
        _bytes.Value(text.RenderedText != null);
        if (text.RenderedText is { } rendered)
        {
            _bytes.Value(rendered.Text); _bytes.Value(rendered.IsUnicode); _bytes.Value(rendered.Font); _bytes.Value(rendered.Hue);
            _bytes.Value((int)rendered.Align); _bytes.Value((ushort)rendered.FontStyle); _bytes.Value(rendered.MaxWidth); _bytes.Value(rendered.MaxHeight);
            _bytes.Value(rendered.IsHTML); _bytes.Value(rendered.HTMLColor); _bytes.Value(rendered.HasBackgroundColor);
        }
    }

    private static void ValidateModelCoverage()
    {
        ReplaySemanticCoverage.RequireFields(typeof(ItemHold), "<Amount>k__BackingField:System.UInt16|<Container>k__BackingField:System.UInt32|<DisplayedGraphic>k__BackingField:System.UInt16|<Dropped>k__BackingField:System.Boolean|<Flags>k__BackingField:ClassicUO.Game.Data.Flags|<Graphic>k__BackingField:System.UInt16|<HasAlpha>k__BackingField:System.Boolean|<Hue>k__BackingField:System.UInt16|<IsGumpTexture>k__BackingField:System.Boolean|<IsPartialHue>k__BackingField:System.Boolean|<IsStackable>k__BackingField:System.Boolean|<IsWearable>k__BackingField:System.Boolean|<Layer>k__BackingField:ClassicUO.Game.Data.Layer|<OnGround>k__BackingField:System.Boolean|<Serial>k__BackingField:System.UInt32|<TotalAmount>k__BackingField:System.UInt16|<UpdatedInWorld>k__BackingField:System.Boolean|<X>k__BackingField:System.UInt16|<Y>k__BackingField:System.UInt16|<Z>k__BackingField:System.SByte|FixedX:System.Int32|FixedY:System.Int32|IgnoreFixedPosition:System.Boolean|IsFixedPosition:System.Boolean|MouseOffset:Microsoft.Xna.Framework.Point|_enabled:System.Boolean");
        ReplaySemanticCoverage.RequireFields(typeof(ActiveSpellIconsManager), "_activeIcons:System.Collections.Generic.HashSet`1[[System.UInt16, System.Private.CoreLib, Version=11.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]");
        ReplaySemanticCoverage.RequireFields(typeof(MultiTargetInfo), "Hue:System.UInt16|Model:System.UInt16|XOff:System.UInt16|YOff:System.UInt16|ZOff:System.UInt16");
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lastDataBuffer")] private static extern ref byte[] TargetBuffer(TargetManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_targetCallback")] private static extern ref Action<GameObject> TargetCallback(TargetManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_activeIcons")] private static extern ref HashSet<ushort> SpellIcons(ActiveSpellIconsManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_order")] private static extern ref Dictionary<uint, BoatSteps> BoatOrder(BoatStepSystem owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_due")] private static extern ref List<uint> BoatDue(BoatStepSystem owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_gone")] private static extern ref List<uint> BoatGone(BoatStepSystem owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "FirstNode")] private static extern ref TextObject TextFirst(TextRenderer owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "DrawPointer")] private static extern ref TextObject TextDrawPointer(TextRenderer owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_tail")] private static extern ref TextObject TextTail(TextRenderer owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_tailValid")] private static extern ref bool TextTailValid(TextRenderer owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_tailVersion")] private static extern ref uint TextTailVersion(TextRenderer owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_pruneAt")] private static extern ref long TextPruneAt(TextRenderer owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_bounds")] private static extern ref List<Rectangle> TextBounds(TextRenderer owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_damages")] private static extern ref Dictionary<uint, OverheadDamage> TextDamages(WorldTextManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_subst")] private static extern ref List<Tuple<uint, uint>> TextSubstitutions(WorldTextManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_toRemoveDamages")] private static extern ref List<uint> TextRemovals(WorldTextManager owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_messages")] private static extern ref Deque<TextObject> DamageMessages(OverheadDamage owner);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_rectangle")] private static extern ref Rectangle DamageRectangle(OverheadDamage owner);
}
#endif
