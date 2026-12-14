using Uo.Pack;

namespace ClassicUO.Game;

internal struct PoseAnchorPoints
{
    internal PoseVisualFields Fields;
    internal RenderPoint LaunchMain, LaunchOff, Contact;

    internal readonly bool TryGet(PoseVisualFields field, out RenderPoint point)
    {
        point = field switch { PoseVisualFields.LaunchMain => LaunchMain, PoseVisualFields.LaunchOff => LaunchOff,
            PoseVisualFields.Contact => Contact, _ => default };
        return (Fields & field) != 0;
    }

    internal void Offset(int x, int y)
    {
        LaunchMain = new(LaunchMain.X + x, LaunchMain.Y + y);
        LaunchOff = new(LaunchOff.X + x, LaunchOff.Y + y);
        Contact = new(Contact.X + x, Contact.Y + y);
    }
}
