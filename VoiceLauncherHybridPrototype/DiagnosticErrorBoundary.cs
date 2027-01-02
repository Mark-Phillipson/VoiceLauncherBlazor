using Microsoft.AspNetCore.Components.Web;

namespace VoiceLauncherHybridPrototype;

public sealed class DiagnosticErrorBoundary : ErrorBoundary
{
    protected override Task OnErrorAsync(Exception exception)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceLauncherHybridPrototype");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "prototype-diagnostics.log"), $"{DateTimeOffset.Now:O} [BOUNDARY] {exception}{Environment.NewLine}");
        }
        catch { }
        return Task.CompletedTask;
    }
}
