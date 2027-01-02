namespace RazorClassLibrary.Services;

/// <summary>
/// Provides operating-system integration used by the Folder Walker UI.
/// Filesystem browsing and file-management logic remain in the shared component.
/// </summary>
public interface IFolderWalkerPlatformService
{
    Task CopyTextAsync(string text);
    Task OpenFolderAsync(string path, bool selectFolder = false);
    Task OpenFileAsync(string path);
    Task OpenTerminalAsync(string path);
    Task OpenCodeAsync(string path);
}
