using System.Runtime.InteropServices;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;

namespace DotNetMigrator.Core.ProjectSystem;

internal static class UpgradeAssistant
{
    private static readonly object InstallLock = new();
    private static string? _resolvedExe;

    public static void TryUpgrade(string csprojPath, MigrationSettings settings, StructuringResult result)
    {
        var projectDir = Path.GetDirectoryName(csprojPath)!;

        if (settings.DryRun)
        {
            result.Notes.Add($"Would ensure upgrade-assistant is installed, then upgrade '{Path.GetFileName(csprojPath)}'.");
            return;
        }

        var exe = EnsureInstalled(result);
        if (string.IsNullOrWhiteSpace(exe))
        {
            result.Notes.Add("upgrade-assistant could not be installed; using built-in SDK conversion.");
            return;
        }

        var upgrade = ExternalProcess.Run(
            exe,
            [
                "upgrade",
                csprojPath,
                "--non-interactive",
                "--operation",
                "Inplace",
                "--target-tfm",
                settings.TargetFramework,
            ],
            projectDir,
            TimeSpan.FromMinutes(15));

        if (upgrade.ExitCode == 0)
        {
            result.Notes.Add($"upgrade-assistant updated '{Path.GetFileName(csprojPath)}'.");
            result.ProjectsConverted++;
            return;
        }

        result.Notes.Add(
            $"upgrade-assistant failed for '{Path.GetFileName(csprojPath)}' (exit {upgrade.ExitCode}); using built-in SDK conversion.");
    }

    private static string? EnsureInstalled(StructuringResult result)
    {
        lock (InstallLock)
        {
            if (!string.IsNullOrWhiteSpace(_resolvedExe) && File.Exists(_resolvedExe))
            {
                return _resolvedExe;
            }

            var existing = FindExecutable();
            if (existing is not null)
            {
                _resolvedExe = existing;
                result.Notes.Add($"Using upgrade-assistant at '{existing}'.");
                return existing;
            }

            result.Notes.Add("upgrade-assistant not found. Installing with: dotnet tool install -g upgrade-assistant");
            var install = ExternalProcess.Run(
                "dotnet",
                ["tool", "install", "-g", "upgrade-assistant"],
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                TimeSpan.FromMinutes(3));

            if (install.ExitCode != 0)
            {
                var output = install.CombinedOutput;
                if (output.Contains("already installed", StringComparison.OrdinalIgnoreCase))
                {
                    result.Notes.Add("upgrade-assistant is already installed as a global tool.");
                }
                else
                {
                    result.Notes.Add("dotnet tool install failed; trying update...");
                    ExternalProcess.Run(
                        "dotnet",
                        ["tool", "update", "-g", "upgrade-assistant"],
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        TimeSpan.FromMinutes(3));
                }
            }
            else
            {
                result.Notes.Add("Installed upgrade-assistant as a global dotnet tool.");
            }

            _resolvedExe = FindExecutable();
            return _resolvedExe;
        }
    }

    private static string? FindExecutable()
    {
        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "upgrade-assistant.exe"
            : "upgrade-assistant";

        var tools = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".dotnet",
            "tools",
            exeName);

        if (File.Exists(tools))
        {
            return tools;
        }

        try
        {
            var probe = ExternalProcess.Run(
                RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "where" : "which",
                [RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "upgrade-assistant" : "upgrade-assistant"],
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                TimeSpan.FromSeconds(10));
            var line = probe.StandardOutput
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(line) && File.Exists(line.Trim()))
            {
                return line.Trim();
            }
        }
        catch (InvalidOperationException)
        {
            // where/which not available
        }

        return null;
    }
}
