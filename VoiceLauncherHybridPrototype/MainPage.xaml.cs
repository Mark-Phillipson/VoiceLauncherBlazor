using Microsoft.AspNetCore.Components.WebView.Maui;
namespace VoiceLauncherHybridPrototype;
public partial class MainPage : ContentPage
{
    public MainPage(string? initialRoute = null)
    {
        InitializeComponent();
        blazorWebView.StartPath = initialRoute ?? "/";
        blazorWebView.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Components.Routes) });
    }
}
