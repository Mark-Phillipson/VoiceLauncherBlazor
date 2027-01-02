using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;
using RazorClassLibrary.Services;
using System.Diagnostics;

namespace VoiceLauncherHybridPrototype.Services;

/// <summary>MAUI implementation of Speech File Search file actions.</summary>
internal sealed class MauiSpeechFileSearchPlatformService : ISpeechFileSearchPlatformService
{
    public async Task<string> SelectFileAsync(string filePath, bool openDirectly)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("The selected file no longer exists.", filePath);

        string? clipboardError = null;
        var copied = false;
        try
        {
            await Clipboard.Default.SetTextAsync(filePath);
            copied = true;
        }
        catch (Exception exception)
        {
            clipboardError = exception.Message;
        }

        string? openError = null;
        var opened = false;
        try
        {
            if (openDirectly)
            {
                await Launcher.Default.OpenAsync(new OpenFileRequest
                {
                    File = new ReadOnlyFile(filePath)
                });
            }
            else
            {
#if WINDOWS
                var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                start.ArgumentList.Add("/select,");
                start.ArgumentList.Add(filePath);
                Process.Start(start);
#else
                await Launcher.Default.OpenAsync(new OpenFileRequest
                {
                    File = new ReadOnlyFile(Path.GetDirectoryName(filePath)!)
                });
#endif
            }
            opened = true;
        }
        catch (Exception exception)
        {
            openError = exception.Message;
        }

        if (!copied && !opened)
            throw new InvalidOperationException($"Clipboard: {clipboardError ?? "unavailable"}. File launch: {openError ?? "unavailable"}.");

        if (copied && opened)
            return openDirectly
                ? "File path copied to the clipboard and the file was opened."
                : "File path copied to the clipboard and its location was opened.";

        if (copied)
            return $"File path copied to the clipboard. The file could not be opened: {openError}";

        return $"The file was opened, but its path could not be copied to the clipboard: {clipboardError}";
    }
}
