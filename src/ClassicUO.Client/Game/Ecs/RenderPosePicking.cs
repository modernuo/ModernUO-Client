using ClassicUO.Ecs;
using System;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack;

namespace ClassicUO.Game;

internal static class RenderPosePicking
{
    private static AnimationsLoader _owner;
    private static MobileSpriteExtract _extract;

    internal static RenderPoint SourcePoint(DynamicSprite sprite, int width, int mouseX, int mouseY) =>
        RenderProfileGeometry.Pixel(width, sprite.Flipped, sprite.X, sprite.Y - sprite.SrcY, new RenderPoint(mouseX, mouseY));

    internal static bool UseRecordedLook(MobileFrameCache cache, in RenderFactResolver resolver, bool currentAuthored) =>
        cache != null && cache.PosePickValid && ReferenceEquals(cache.PosePickOwner, resolver.Identity) &&
        (cache.PosePickAuthored || currentAuthored);

    internal static bool TryPick(Mobile mobile, Point mouse, out bool picked)
    {
        picked = false;
        var resolver = RenderFactResolver.Current;
        if (!resolver.Enabled || !MobileEntityLookup.TryGet(mobile, out var entity)) return false;
        var row = EcsRead.Row(entity);
        if (!row.Has<ClassicUO.Ecs.AnimationState>() || !row.Has<ClassicUO.Ecs.EquipmentSlots>()) return false;
        var anims = Client.Game.UO.FileManager.Animations;
        ReadOnlySpan<DynamicSprite> records;
        int dx = 0, dy = 0;
        var cache = mobile.FrameCache;
        bool currentAuthored = MobilePose.HasGeometry(anims, in resolver, in row.Get<AnimationState>(), in row.Get<EquipmentSlots>()) ||
            MobilePose.HasChairGeometry(in resolver, in row.Get<AnimationState>(), cache?.ChairGraphic ?? -1);
        if (UseRecordedLook(cache, in resolver, currentAuthored))
        {
            records = cache.PosePickRecords.AsSpan(0, cache.PosePickCount);
            dx = mobile.RealScreenPosition.X + row.Get<MobileRenderState>().OffsetX;
            dy = mobile.RealScreenPosition.Y + row.Get<MobileRenderState>().OffsetY;
        }
        else
        {
            if (!currentAuthored) return false;
            if (!ReferenceEquals(_owner, anims)) { _owner = anims; _extract = new MobileSpriteExtract(anims); }
            _extract.BeginSelect(ClientLegacySpriteSource.Instance);
            _extract.ChairGraphicForSelection = cache?.ChairGraphic ?? -1;
            _extract.Select(entity, in row, mobile.RealScreenPosition.X, mobile.RealScreenPosition.Y, 0);
            records = _extract.Selected;
        }
        foreach (ref readonly var recorded in records)
        {
            var sprite = recorded;
            sprite.X += dx; sprite.Y += dy;
            if ((int)sprite.Hue.Y == ShaderHueTranslator.SHADER_SHADOW) continue;
            ref readonly var frame = ref anims.PackFrames[sprite.Id];
            if ((sprite.Flags & DynamicSpriteFlags.Sitted) != 0)
            {
                for (int section = 0; section < 3; section++)
                {
                    if (RenderProfileGeometry.TrySeatedPixel(frame.Sprite.OrigW, frame.Sprite.OrigH, sprite.X, sprite.Y,
                        sprite.Flipped, sprite.SitMod, section, new RenderPoint(mouse.X, mouse.Y), out var pixel) &&
                        Client.Game.UO.Animations.PixelCheck(sprite.Body, sprite.Group, sprite.Dir, false, sprite.Frame, pixel.X, pixel.Y))
                    { picked = true; return true; }
                }
                continue;
            }
            var p = SourcePoint(sprite, frame.Sprite.OrigW, mouse.X, mouse.Y);
            int width = sprite.SrcW == 0 ? frame.Sprite.OrigW : sprite.SrcW;
            if (p.X < sprite.SrcX || p.X >= sprite.SrcX + width || p.Y < sprite.SrcY || p.Y >= sprite.SrcY + sprite.SrcH) continue;
            if (Client.Game.UO.Animations.PixelCheck(sprite.Body, sprite.Group, sprite.Dir, false, sprite.Frame, p.X, p.Y))
            { picked = true; break; }
        }
        return true;
    }
}
