using DroidDesk.Windows.Contracts;

namespace DroidDesk.Windows.Input;

/// <summary>
/// Phase 0 stub for mouse/keyboard input injection. Actual input injection is deferred to a later phase.
/// </summary>
public sealed class InputInjectorStub : IInputInjector
{
    public bool IsSupported => false;
}
