using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;
using System.Drawing;
using System.Runtime.Versioning;
using System.Windows.Forms;

namespace WinFormsApp;

/// <summary>
/// Hosts the migrated speech file search in an independent hybrid window.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class SpeechFileSearchWindowForm : Form
{
    private readonly ServiceProvider _serviceProvider;
    private readonly BlazorWebView _blazorWebView;
    private FolderWalkerWindowForm? _folderWalkerWindow;
    private TaskCompletionSource<string?>? _folderSelection;

    public SpeechFileSearchWindowForm(string? initialSearchRoot = null)
    {
        Text = "Speech File Search";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1200, 820);
        MinimumSize = new Size(800, 600);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = true;
        ShowInTaskbar = true;
        ShowIcon = true;

        try { Icon = WindowIconFactory.CreateSpeechFileSearch(); }
        catch { }

        var services = new ServiceCollection();
        services.AddSingleton<SpeechFileSearchService>();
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
        _blazorWebView.RootComponents.Add<SpeechFileSearchWindowRoot>(
            "#app",
            new Dictionary<string, object?>
            {
                ["RequestFolderAsync"] = (Func<Task<string?>>)RequestFolderAsync,
                ["SelectFileAsync"] = (Func<string, bool, Task<string>>)SelectFileAsync,
                ["InitialSearchRoot"] = initialSearchRoot
            });

        var webViewHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(3)
        };
        webViewHost.Controls.Add(_blazorWebView);
        Controls.Add(webViewHost);
    }

    private Task<string> SelectFileAsync(string filePath, bool openDirectly)
    {
        if (InvokeRequired)
        {
            var completion = new TaskCompletionSource<string>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            BeginInvoke(new Action(() =>
            {
                try
                {
                    completion.TrySetResult(SelectFileCore(filePath, openDirectly));
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            }));

            return completion.Task;
        }

        try
        {
            return Task.FromResult(SelectFileCore(filePath, openDirectly));
        }
        catch (Exception exception)
        {
            return Task.FromException<string>(exception);
        }
    }

    private static string SelectFileCore(string filePath, bool openDirectly)
    {
        var copiedToClipboard = false;
        var opened = false;
        string? clipboardError = null;
        string? openError = null;

        try
        {
            Clipboard.SetText(filePath);
            copiedToClipboard = true;
        }
        catch (Exception exception)
        {
            clipboardError = exception.Message;
        }

        try
        {
            var startInfo = openDirectly
                ? new System.Diagnostics.ProcessStartInfo(filePath) { UseShellExecute = true }
                : new System.Diagnostics.ProcessStartInfo(
                    "explorer.exe",
                    $"/select,\"{filePath}\"")
                {
                    UseShellExecute = true
                };

            System.Diagnostics.Process.Start(startInfo);
            opened = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            openError = exception.Message;
        }

        if (!copiedToClipboard && !opened)
            throw new InvalidOperationException($"Clipboard: {clipboardError ?? "unavailable"}. File launch: {openError ?? "unavailable"}.");

        if (copiedToClipboard && opened)
            return openDirectly
                ? "File path copied to the clipboard and the file was opened."
                : "File path copied to the clipboard and its location was opened in File Explorer.";

        if (copiedToClipboard)
            return $"File path copied to the clipboard. The file could not be opened: {openError}";

        return $"The file was opened, but its path could not be copied to the clipboard: {clipboardError}";
    }

    private async Task<string?> RequestFolderAsync()
    {
        if (_folderSelection is not null)
            return await _folderSelection.Task;

        var selection = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _folderSelection = selection;

        var window = new FolderWalkerWindowForm();
        _folderWalkerWindow = window;
        window.FolderSelected += (_, args) =>
        {
            selection.TrySetResult(args.FolderPath);
            window.Close();
        };
        window.SearchFilesRequested += (_, args) =>
        {
            selection.TrySetResult(args.FolderPath);
            window.Close();
        };
        window.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_folderWalkerWindow, window))
                _folderWalkerWindow = null;
            selection.TrySetResult(null);
            if (ReferenceEquals(_folderSelection, selection))
                _folderSelection = null;
        };

        window.Show(this);
        return await selection.Task;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _folderSelection?.TrySetResult(null);
        _folderWalkerWindow?.Close();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
            _serviceProvider.Dispose();
    }
}
