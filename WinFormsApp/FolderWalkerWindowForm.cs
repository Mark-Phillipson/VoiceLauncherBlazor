using AutoMapper;
using DataAccessLibrary.Models;
using DataAccessLibrary.Repositories;
using DataAccessLibrary.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Drawing;
using System.Runtime.Versioning;
using System.Windows.Forms;
using VoiceLauncher.Repositories;
using VoiceLauncher.Services;
using RazorClassLibrary.Components;
using RazorClassLibrary.Services;

namespace WinFormsApp;

/// <summary>
/// Hosts the reusable voice-first folder navigation view in its own Windows Forms window.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class FolderWalkerWindowForm : Form
{
    private readonly ServiceProvider _serviceProvider;
    private readonly BlazorWebView _blazorWebView;

    public FolderWalkerWindowForm()
    {
        Text = "Folder Walker";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1100, 760);
        MinimumSize = new Size(760, 540);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = true;
        ShowInTaskbar = true;
        ShowIcon = true;

        try { Icon = WindowIconFactory.CreateFolderWalker(); }
        catch { }

        var configuration = Program.Configuration ?? new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMemoryCache();
        services.AddDbContextFactory<ApplicationDbContext>(options =>
            options.UseSqlite(DataAccessLibrary.Configuration.DatabaseConfiguration.GetConnectionString()));
        services.AddAutoMapper(cfg => { }, AppDomain.CurrentDomain.GetAssemblies());
        services.AddScoped<ICustomIntelliSenseRepository, CustomIntelliSenseRepository>();
        services.AddScoped<ICustomIntelliSenseDataService, CustomIntelliSenseDataService>();
        services.AddSingleton(FolderWalkerService.Shared);
        services.AddSingleton<IFolderWalkerPlatformService, WindowsFolderWalkerPlatformService>();
        services.AddWindowsFormsBlazorWebView();
#if DEBUG
        services.AddBlazorWebViewDeveloperTools();
#endif

        _serviceProvider = services.BuildServiceProvider();
        _blazorWebView = new BlazorWebView
        {
            Dock = DockStyle.Fill,
            HostPage = Path.Combine("wwwroot", "index.html")
        };
        _blazorWebView.Services = _serviceProvider;
        _blazorWebView.RootComponents.Add<RazorClassLibrary.Components.FolderWalkerErrorBoundary>(
            "#app",
            new Dictionary<string, object?>
            {
                ["SearchFilesRequested"] = EventCallback.Factory.Create<string>(this, RaiseSearchFilesRequested),
                ["StartingLocationsRequested"] = EventCallback.Factory.Create(this, RaiseStartingLocationsRequested),
                ["CurrentLocationChanged"] = EventCallback.Factory.Create<string>(this, UpdateCurrentLocation)
            });

        var webViewHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(3)
        };
        webViewHost.Controls.Add(_blazorWebView);
        Controls.Add(webViewHost);
    }

    public event EventHandler<FolderSelectionEventArgs>? SearchFilesRequested;
    public event EventHandler? StartingLocationsRequested;

    private void RaiseSearchFilesRequested(string folderPath) =>
        SearchFilesRequested?.Invoke(this, new FolderSelectionEventArgs(folderPath));

    private void RaiseStartingLocationsRequested() =>
        StartingLocationsRequested?.Invoke(this, EventArgs.Empty);

    private void UpdateCurrentLocation(string path) => Text = string.IsNullOrWhiteSpace(path) ? "Folder Walker" : $"Folder Walker — {path}";

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
            _serviceProvider.Dispose();
    }
}

internal sealed class FolderSelectionEventArgs(string folderPath) : EventArgs
{
    public string FolderPath { get; } = folderPath;
}
