using System.Runtime.InteropServices;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;

namespace DotNetMigrator.Core.ProjectSystem;

internal static class UpgradeAssistant
{
    private static string? _resolvedExe;

    public static void TryUpgrade(string csprojPath, MigrationSettings settings, StructuringResult result)
    {
        if (!settings.UseUpgradeAssistant)
        {
            return;
        }

        var projectDir = Path.GetDirectoryName(csprojPath)!;

        if (settings.DryRun)
        {
            result.Notes.Add($"Would run upgrade-assistant on '{Path.GetFileName(csprojPath)}' (if installed), then convert.");
            return;
        }

        var exe = FindInstalled(result);
        if (string.IsNullOrWhiteSpace(exe))
        {
            result.Notes.Add(
                "upgrade-assistant is not installed and will not be installed automatically. " +
                "Install it with 'dotnet tool install -g upgrade-assistant' or omit --use-upgrade-assistant; using built-in SDK conversion.");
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

    private static string? FindInstalled(StructuringResult result)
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
        }

        return existing;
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
