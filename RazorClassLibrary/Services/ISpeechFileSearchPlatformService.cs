namespace RazorClassLibrary.Services;

/// <summary>Platform-specific actions used by Speech File Search.</summary>
public interface ISpeechFileSearchPlatformService
{
    Task<string> SelectFileAsync(string filePath, bool openDirectly);
}
