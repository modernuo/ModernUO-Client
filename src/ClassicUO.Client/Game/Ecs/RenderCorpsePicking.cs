using System;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game;

internal static class RenderCorpsePicking
{
    private static AnimationsLoader _owner;
    private static ItemSpriteExtract _extract;

    private static ItemSpriteExtract Extract()
    {
        var anims = Client.Game.UO.FileManager.Animations;
        if (!ReferenceEquals(_owner, anims))
        {
            _owner = anims;
            _extract = new ItemSpriteExtract(null, anims);
        }
        return _extract;
    }

    internal static bool TryVisibleInY(Item item, float minimum, float maximum, out bool visible)
    {
        visible = false;
        var resolver = RenderFactResolver.Current;
        if (!resolver.Enabled || resolver.Metadata.Poses.Records.IsEmpty) return false;
        var extract = Extract();
        ItemSpriteInput.Gather(item, out var input);
        extract.Select(in input, true, item.RealScreenPosition.X, item.RealScreenPosition.Y, 0);
        if (!extract.HasPoseGeometry) return false;
        foreach (ref readonly var sprite in extract.Selected)
        {
            ref readonly var frame = ref _owner.PackFrames[sprite.Id];
            var bounds = RenderProfileGeometry.VisibleBounds(in frame.Sprite, sprite.X, sprite.Y - sprite.SrcY, sprite.Flipped,
                sprite.SrcX, sprite.SrcY, sprite.SrcW == 0 ? frame.Sprite.OrigW : sprite.SrcW, sprite.SrcH);
            if (!bounds.IsEmpty && bounds.Top <= maximum && bounds.Bottom > minimum) visible = true;
        }
        return true;
    }

    internal static bool TryPick(Item item, Point mouse, out bool picked)
    {
        picked = false;
        var resolver = RenderFactResolver.Current;
        if (!resolver.Enabled || resolver.Metadata.Poses.Records.IsEmpty) return false;
        ItemSpriteInput.Gather(item, out var input);
        return TryPick(in input, item.RealScreenPosition, mouse, Extract(), out picked);
    }

    internal static bool TryPick(in ItemSpriteInput input, Point position, Point mouse, ItemSpriteExtract extract, out bool picked) =>
        TryPick(in input, position, mouse, extract, ClientLegacySpriteSource.Instance, out picked);

    internal static bool TryPick(in ItemSpriteInput input, Point position, Point mouse, ItemSpriteExtract extract,
        ILegacySpriteSource source, out bool picked)
    {
        picked = false;
        extract.Select(in input, true, position.X, position.Y, 0);
        if (!extract.HasPoseGeometry) return false;
        var anims = Client.Game.UO.FileManager.Animations;
        foreach (ref readonly var sprite in extract.Selected)
        {
            bool corpse = (sprite.Flags & DynamicSpriteFlags.Corpse) != 0;
            var frames = source.Frames(sprite.Body, sprite.Group, sprite.Dir, (sprite.Flags & DynamicSpriteFlags.Equip) != 0, corpse);
            if (sprite.Frame >= frames.Length || frames[sprite.Frame].Texture == null) continue;
            ref readonly var frame = ref anims.PackFrames[sprite.Id];
            var pixel = RenderPosePicking.SourcePoint(sprite, frame.Sprite.OrigW, mouse.X, mouse.Y);
            int width = sprite.SrcW == 0 ? frame.Sprite.OrigW : sprite.SrcW;
            if (pixel.X < sprite.SrcX || pixel.X >= sprite.SrcX + width ||
                pixel.Y < sprite.SrcY || pixel.Y >= sprite.SrcY + sprite.SrcH) continue;
            // PixelCheck's fallback is Body.def; name the already selected Corpse.def art explicitly instead.
            ushort body = anims.ResolveBody(sprite.Body, corpse, out _);
            if (Client.Game.UO.Animations.PixelCheckResolved(body, sprite.Group, sprite.Dir, sprite.Frame, pixel.X, pixel.Y))
            {
                picked = true;
                break;
            }
        }
        return true;
    }
}
