using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;
using RazorClassLibrary.Services;
using System.Diagnostics;

namespace VoiceLauncherHybridPrototype.Services;

/// <summary>MAUI implementation of Folder Walker operating-system actions.</summary>
internal sealed class MauiFolderWalkerPlatformService : IFolderWalkerPlatformService
{
    public Task CopyTextAsync(string text) => Clipboard.Default.SetTextAsync(text);

    public Task OpenFolderAsync(string path, bool selectFolder = false)
    {
#if WINDOWS
        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
        start.ArgumentList.Add(selectFolder ? $"/select,{path}" : path);
        Process.Start(start);
        return Task.CompletedTask;
#else
        throw new PlatformNotSupportedException("Opening folders in the system file browser is not available on this platform.");
#endif
    }

    public Task OpenFileAsync(string path) =>
        Launcher.Default.OpenAsync(new OpenFileRequest
        {
            File = new ReadOnlyFile(path)
        });

    public Task OpenTerminalAsync(string path)
    {
#if WINDOWS
        var start = new ProcessStartInfo("wt.exe") { WorkingDirectory = path, UseShellExecute = false };
        start.ArgumentList.Add("-d");
        start.ArgumentList.Add(path);
        Process.Start(start);
        return Task.CompletedTask;
#else
        throw new PlatformNotSupportedException("Opening Windows Terminal is only available on Windows.");
#endif
    }

    public Task OpenCodeAsync(string path)
    {
#if WINDOWS
        var start = new ProcessStartInfo("code") { WorkingDirectory = path, UseShellExecute = false };
        start.ArgumentList.Add(path);
        Process.Start(start);
        return Task.CompletedTask;
#else
        throw new PlatformNotSupportedException("Launching the VS Code command-line tool is only available on Windows.");
#endif
    }
}
