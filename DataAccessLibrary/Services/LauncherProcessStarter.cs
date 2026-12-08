using DataAccessLibrary.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace DataAccessLibrary.Services
{
    /// <summary>
    /// Outcome of launching every launcher linked to a Multiple Launcher (issue #102).
    /// </summary>
    public class MultipleLaunchResult
    {
        public string Query { get; set; } = string.Empty;
        public int? MultipleLauncherId { get; set; }
        public string? Description { get; set; }
        public bool Found { get; set; }
        public List<string> Started { get; } = new();
        public List<string> Failed { get; } = new();

        public bool Succeeded => Found && Started.Count > 0 && Failed.Count == 0;

        public string Summary
        {
            get
            {
                if (!Found)
                {
                    return $"No Multiple Launcher matching '{Query}' was found.";
                }
                if (Started.Count == 0 && Failed.Count == 0)
                {
                    return $"Multiple Launcher '{Description}' has no launchers linked to it.";
                }
                var message = $"'{Description}': started {Started.Count} launcher(s)";
                if (Failed.Count > 0)
                {
                    message += $", {Failed.Count} failed: {string.Join("; ", Failed)}";
                }
                return message + ".";
            }
        }
    }

    /// <summary>
    /// Starts a single <see cref="Launcher"/> without any UI dependency so it can be reused
    /// by the launcher table, the Multiple Launchers page and the headless Talon Voice command.
    /// </summary>
    public static class LauncherProcessStarter
    {
        public static string NormalizeCommandLine(string? rawCommandLine)
        {
            var cmd = (rawCommandLine ?? string.Empty).Trim();
            if (cmd.Length >= 2 &&
                ((cmd.StartsWith('"') && cmd.EndsWith('"')) || (cmd.StartsWith('\'') && cmd.EndsWith('\''))))
            {
                cmd = cmd.Substring(1, cmd.Length - 2).Trim();
            }
            if (cmd.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            {
                cmd = cmd.Substring(8);
            }
            else if (cmd.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                cmd = cmd.Substring(7);
            }
            return cmd;
        }

        public static bool TryStart(Launcher launcher, out string? error)
        {
            error = null;
            var cmd = NormalizeCommandLine(launcher.CommandLine);
            if (string.IsNullOrWhiteSpace(cmd))
            {
                error = "no command line";
                return false;
            }

            try
            {
                var psi = new ProcessStartInfo { FileName = cmd, UseShellExecute = true };
                var isWebLink = cmd.StartsWith("http", StringComparison.OrdinalIgnoreCase);
                if (!isWebLink)
                {
                    if (!string.IsNullOrWhiteSpace(launcher.WorkingDirectory))
                    {
                        psi.WorkingDirectory = NormalizeCommandLine(launcher.WorkingDirectory);
                    }
                    if (!string.IsNullOrWhiteSpace(launcher.Arguments))
                    {
                        psi.Arguments = launcher.Arguments;
                    }
                    psi.WindowStyle = ProcessWindowStyle.Maximized;
                    // Same behaviour as LauncherTable: executables start directly, everything else via the shell.
                    if (cmd.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        psi.UseShellExecute = false;
                    }
                }
                Process.Start(psi);
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }
    }
}
