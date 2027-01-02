using RazorClassLibrary.Services;
namespace VoiceLauncherHybridPrototype;
internal sealed class MauiExternalUriLauncher : IExternalUriLauncher
{
    public Task OpenAsync(Uri uri) => Launcher.Default.OpenAsync(uri);
}
