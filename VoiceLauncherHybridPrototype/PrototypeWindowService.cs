using Microsoft.Maui.ApplicationModel;
namespace VoiceLauncherHybridPrototype;
public sealed class PrototypeWindowService
{
    public void Open(string route, string title) => MainThread.BeginInvokeOnMainThread(() =>
    {
        var window = new Window(new MainPage(route)) { Title = title };
        if (string.Equals(route, "/speech-file-search", StringComparison.OrdinalIgnoreCase))
        {
            window.Width = 1600;
            window.Height = 900;
        }

        Application.Current?.OpenWindow(window);
    });
}
