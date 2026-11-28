namespace Uo.Pack;

/// <summary>Half-open visual region: 1/256-tile map X/Y and ordinary UO Z, relative to the group origin.</summary>
public readonly record struct RenderEnclosureRegion(int Left, int Top, int Right, int Bottom, int MinZ, int MaxZ)
{
    internal void Validate()
    {
        if (Left >= Right || Top >= Bottom || MinZ >= MaxZ ||
            !RenderProfile.Coordinate(Left) || !RenderProfile.Coordinate(Top) ||
            !RenderProfile.Coordinate(Right) || !RenderProfile.Coordinate(Bottom) ||
            MinZ < -1024 || MaxZ > 1024)
            throw new InvalidDataException("render enclosure: region bounds");
    }
}

public enum RenderEnclosureSocket : byte { Content = 1, Front = 2, Rear = 3 }

/// <summary>Independent authored geometry. Explicit template/socket bindings; T09 socket values remain opaque outside this profile.</summary>
public sealed class RenderEnclosureProfile
{
    public RenderEnclosureRegion Content { get; }
    public RenderEnclosureRegion Front { get; }
    public RenderEnclosureRegion Rear { get; }

    public uint Template { get; }
    public uint ContentSocket { get; }
    public uint FrontSocket { get; }
    public uint RearSocket { get; }

    public RenderEnclosureProfile(uint template, uint contentSocket, uint frontSocket, uint rearSocket,
        RenderEnclosureRegion content, RenderEnclosureRegion front, RenderEnclosureRegion rear)
    {
        if (template == 0 || contentSocket == frontSocket || contentSocket == rearSocket || frontSocket == rearSocket)
            throw new InvalidDataException("render enclosure: ambiguous template/socket binding");
        content.Validate(); front.Validate(); rear.Validate();
        Template = template; ContentSocket = contentSocket; FrontSocket = frontSocket; RearSocket = rearSocket;
        Content = content; Front = front; Rear = rear;
    }

    public RenderEnclosureSocket? Role(uint socket) => socket == ContentSocket ? RenderEnclosureSocket.Content :
        socket == FrontSocket ? RenderEnclosureSocket.Front : socket == RearSocket ? RenderEnclosureSocket.Rear : null;
}
