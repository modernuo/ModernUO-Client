namespace Uo.Render;

/// <summary>Derived host inputs, keyed by original graphic. Never persisted in a pack.</summary>
public sealed class StaticBakeFacts
{
    public readonly bool[] StaticVisible = new bool[65536];
    public readonly bool[] LandVisible = new bool[16384];
    // 0: ordinary pack fallback; 1: exempt; 2: eligible. Geometry still decides whether CoT can apply.
    public readonly byte[] Cot = new byte[65536];
    // 0: canonical; 1: authored non-roof; 2: authored roof component.
    public readonly byte[] Roof = new byte[65536];
}
