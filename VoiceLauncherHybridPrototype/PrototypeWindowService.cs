using Microsoft.Maui.ApplicationModel;
namespace VoiceLauncherHybridPrototype;
public sealed class PrototypeWindowService
{
    public void Open(string route, string title) => MainThread.BeginInvokeOnMainThread(() => Application.Current?.OpenWindow(new Window(new MainPage(route)) { Title = title }));
}
