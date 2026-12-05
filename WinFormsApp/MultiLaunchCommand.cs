using DataAccessLibrary.Models;
using DataAccessLibrary.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Windows.Forms;

namespace WinFormsApp;

/// <summary>
/// Headless handler for the Talon Voice "multi launch" command (issue #102).
///
/// Talon starts the executable with arguments such as:
///     WinFormsApp.exe /MultiLaunch "/Morning Setup"
/// The first argument selects this command; the remaining arguments are joined into the
/// description of a row in the MultipleLauncher table. Every launcher linked to that row
/// (via LauncherMultipleLauncherBridge) is then started. No window is shown and the single-instance
/// guard is bypassed, so it works whether or not the tray application is already running.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class MultiLaunchCommand
{
    private static readonly string[] CommandNames =
    {
        "MultiLaunch", "MultipleLaunch", "MultiLauncher", "MultipleLauncher"
    };

    public static bool IsMultiLaunchRequest(string[] args) => TryGetDescription(args, out _);

    public static bool TryGetDescription(string[] args, out string description)
    {
        description = string.Empty;
        if (args == null || args.Length == 0)
        {
            return false;
        }

        var normalized = args
            .Select(a => (a ?? string.Empty).Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
            .Where(a => a.Length > 0)
            .ToArray();

        if (normalized.Length == 0 ||
            !CommandNames.Any(name => name.Equals(normalized[0], StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        description = string.Join(" ", normalized.Skip(1)).Trim();
        return true;
    }

    public static void Run(string[] args)
    {
        TryGetDescription(args, out var description);
        Log($"MultiLaunch requested: '{description}'");

        if (string.IsNullOrWhiteSpace(description))
        {
            const string message = "No Multiple Launcher name was supplied.";
            Log(message);
            MessageBox.Show(message, "Multi Launch");
            return;
        }

        try
        {
            // Program.Configuration is only built after this early exit, and ApplicationDbContext's constructor
            // requires an IConfiguration, so build one here (appsettings files are optional for this command).
            var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Development";
            IConfiguration configuration = new ConfigurationBuilder()
                .SetBasePath(AppDomain.CurrentDomain.BaseDirectory ?? Environment.CurrentDirectory)
                .AddJsonFile("appsettings.json", optional: true)
                .AddJsonFile($"appsettings.{environment}.json", optional: true)
                .AddEnvironmentVariables()
                .Build();

            var services = new ServiceCollection();
            services.AddSingleton(configuration);
            services.AddMemoryCache();
            var sqliteConnection = DataAccessLibrary.Configuration.DatabaseConfiguration.GetConnectionString();
            services.AddDbContextFactory<ApplicationDbContext>(options => options.UseSqlite(sqliteConnection));
            services.AddScoped<LauncherService>();

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var launcherService = scope.ServiceProvider.GetRequiredService<LauncherService>();

            var result = launcherService.LaunchMultipleByNameAsync(description).GetAwaiter().GetResult();
            Log(result.Summary);

            if (!result.Succeeded)
            {
                MessageBox.Show(result.Summary, "Multi Launch");
            }
        }
        catch (Exception ex)
        {
            Log($"MultiLaunch failed: {ex}");
            MessageBox.Show($"Multi launch failed: {ex.Message}", "Multi Launch");
        }
    }

    private static void Log(string text)
    {
        try
        {
            var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory ?? Environment.CurrentDirectory, "logs");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(Path.Combine(logDir, "multilaunch.log"), $"{DateTime.Now:O} {text}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never prevent launching.
        }
    }
}
