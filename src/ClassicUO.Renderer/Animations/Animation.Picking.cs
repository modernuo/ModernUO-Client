namespace ClassicUO.Renderer.Animations;

public sealed partial class Animations
{
    /// <summary>Tests the mask of already resolved draw art without following another Body.def alias on transparency.</summary>
    public bool PixelCheckResolved(ushort body, byte action, byte direction, int frame, int x, int y) =>
        _picker.Get(PickerKey(body, action, direction, frame), x, y);
}
