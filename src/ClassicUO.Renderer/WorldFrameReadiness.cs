namespace ClassicUO.Renderer;

/// <summary>Main-thread required lookups during a candidate world/light draw, excluding speculative decode requests.</summary>
public static class WorldFrameReadiness
{
    public static bool Active { get; private set; }
    public static bool Incomplete { get; private set; }
    public static void Begin() { Active = true; Incomplete = false; }
    public static void Miss() { if (Active) Incomplete = true; }
    public static bool End() { Active = false; return !Incomplete; }
    public static bool CompleteCurrentFrame(bool requiredReady, int mapPending, int held, int partial, int firstSightWait, int firstSight, int dropped)
        => requiredReady && mapPending == 0 && held == 0 && partial == 0 && firstSightWait == 0 && firstSight == 0 && dropped == 0;
}
