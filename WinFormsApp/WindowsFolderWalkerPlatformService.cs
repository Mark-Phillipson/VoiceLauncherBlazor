using RazorClassLibrary.Services;
using System.Diagnostics;
using System.Windows.Forms;

namespace WinFormsApp;

/// <summary>Windows-specific shell operations for the shared Folder Walker component.</summary>
internal sealed class WindowsFolderWalkerPlatformService : IFolderWalkerPlatformService
{
    public Task CopyTextAsync(string text)
    {
        Clipboard.SetText(text);
        return Task.CompletedTask;
    }

    public Task OpenFolderAsync(string path, bool selectFolder = false)
    {
        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
        if (selectFolder)
            start.ArgumentList.Add($"/select,{path}");
        else
            start.ArgumentList.Add(path);
        Process.Start(start);
        return Task.CompletedTask;
    }

    public Task OpenFileAsync(string path)
    {
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    public Task OpenTerminalAsync(string path)
    {
        var start = new ProcessStartInfo("wt.exe") { WorkingDirectory = path, UseShellExecute = false };
        start.ArgumentList.Add("-d");
        start.ArgumentList.Add(path);
        Process.Start(start);
        return Task.CompletedTask;
    }

    public Task OpenCodeAsync(string path)
    {
        var start = new ProcessStartInfo("code") { WorkingDirectory = path, UseShellExecute = false };
        start.ArgumentList.Add(path);
        Process.Start(start);
        return Task.CompletedTask;
    }
}
