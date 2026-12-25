using Xunit;

namespace ClassicUO.UnitTests
{
    /// <summary>
    /// For a class that sets a variable of this process. ReplayAdmission refuses to run while any CUO_, FNA3D_ or SDL_
    /// variable is set, and a child process inherits them, so a writer has no other class beside it. Readers need nothing.
    /// </summary>
    [CollectionDefinition(nameof(ProcessEnvironmentCollection), DisableParallelization = true)]
    public sealed class ProcessEnvironmentCollection { }
}
