using RazorClassLibrary.Services;
using System.Diagnostics;

namespace WinFormsApp;

/// <summary>
/// Opens external URIs in the user's default Windows application or browser.
/// </summary>
internal sealed class WinFormsExternalUriLauncher : IExternalUriLauncher
{
    public Task OpenAsync(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        if (!uri.IsAbsoluteUri)
            throw new ArgumentException("The URI must be absolute.", nameof(uri));

        Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
        {
            UseShellExecute = true
        });

        return Task.CompletedTask;
    }
}
