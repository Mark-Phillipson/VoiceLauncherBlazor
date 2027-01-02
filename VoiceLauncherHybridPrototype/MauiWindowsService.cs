using RazorClassLibrary.Services;
namespace VoiceLauncherHybridPrototype;

/// <summary>Cross-platform fallback for active-window detection. The prototype currently cannot inspect another process/window.</summary>
internal sealed class MauiWindowsService : IWindowsService
{
    public string GetActiveProcessName() => string.Empty;
    public string GetActiveWindowTitle() => Application.Current?.Windows.FirstOrDefault()?.Title ?? string.Empty;
}
