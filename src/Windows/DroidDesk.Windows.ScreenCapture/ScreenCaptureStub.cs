using DroidDesk.Windows.Contracts;

namespace DroidDesk.Windows.ScreenCapture;

/// <summary>
/// Phase 0 stub for desktop screen capture. Actual capture is deferred to a later phase.
/// </summary>
public sealed class ScreenCaptureStub : IScreenCaptureProvider
{
    public bool IsSupported => false;
}
