#if CUO_DEVTOOLS
namespace Uo.Render;

public sealed unsafe partial class PageResidency
{
    readonly string _diagnosticSource;
    readonly int _diagnosticAnimFirst = int.MaxValue;

    internal string DiagnosticPageSource(int page) => page >= _diagnosticAnimFirst ? "anim" : _diagnosticSource;
}
#endif
