namespace RazorClassLibrary.Services;

/// <summary>Opens external web addresses using the host operating system's default browser.</summary>
public interface IExternalUriLauncher
{
    Task OpenAsync(Uri uri);
}
