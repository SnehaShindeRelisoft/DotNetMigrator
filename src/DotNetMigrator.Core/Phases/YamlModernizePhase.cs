using System.Text.RegularExpressions;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 6: org CI factory (SDK pin + leave Veracode tasks in place). Not .NET completeness.
/// </summary>
public sealed class YamlModernizePhase
{
    private static readonly Regex SdkVersionLiteral = new(
        @"(?<=\b(?:version|dotnet-version)\s*:\s*)['""]?(\d+\.(?:\d+\.)?x)['""]?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public YamlModernizeResult Execute(string repositoryPath, MigrationSettings settings)
    {
        var result = new YamlModernizeResult();
        if (!settings.ModernizeVeracodePipelines)
        {
            result.Notes.Add("Pipeline YAML modernization is disabled by settings.");
            return result;
        }

        try
        {
            var files = EnumerateYaml(repositoryPath).ToArray();
            if (files.Length == 0)
            {
                result.Notes.Add("No .yml/.yaml pipeline files found. YAML step skipped; application migration continues.");
                return result;
            }

            string snapshotRoot = Path.Combine(repositoryPath, ".dotnetmigrator", "yaml-snapshots");
            var takeSnapshots = settings.EnableYamlSnapshots;
            if (takeSnapshots)
            {
                Directory.CreateDirectory(snapshotRoot);
                result.Notes.Add($"YAML snapshots enabled: {Path.GetRelativePath(repositoryPath, snapshotRoot)}");
            }

            foreach (var file in files)
            {
                var original = File.ReadAllText(file);
                if (!IsDotNetOrVeracodePipeline(original))
                {
                    continue;
                }

                var updated = SdkVersionLiteral.Replace(original, settings.SdkVersion);
                if (updated == original)
                {
                    result.Notes.Add($"YAML '{Path.GetRelativePath(repositoryPath, file)}' had no SDK version to pin.");
                    continue;
                }

                var relative = Path.GetRelativePath(repositoryPath, file);
                if (takeSnapshots)
                {
                    var origPath = Path.Combine(snapshotRoot, "original", relative);
                    var updatedPath = Path.Combine(snapshotRoot, "updated", relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(origPath)!);
                    Directory.CreateDirectory(Path.GetDirectoryName(updatedPath)!);
                    File.WriteAllText(origPath, original);
                    File.WriteAllText(updatedPath, updated);
                    result.Notes.Add($"Wrote YAML snapshot for '{relative}'.");
                }

                if (settings.DryRun)
                {
                    result.Notes.Add($"Would modernize YAML '{relative}' to SDK {settings.SdkVersion}.");
                    result.FilesTouched++;
                    continue;
                }

                File.WriteAllText(file, updated);
                result.FilesTouched++;
                result.Notes.Add($"Pinned SDK version in '{relative}' to {settings.SdkVersion}.");
            }

            if (result.FilesTouched == 0 && result.Notes.Count == 0)
            {
                result.Notes.Add("Pipeline YAML found but nothing to change. Application migration continues.");
            }
        }
        catch (Exception ex)
        {
            result.Notes.Add($"YAML modernization is non-blocking and was skipped: {ex.Message}");
        }

        return result;
    }

    private static bool IsDotNetOrVeracodePipeline(string text) =>
        text.Contains("UseDotNet", StringComparison.OrdinalIgnoreCase)
        || text.Contains("setup-dotnet", StringComparison.OrdinalIgnoreCase)
        || text.Contains("dotnet-version", StringComparison.OrdinalIgnoreCase)
        || text.Contains("dotnet", StringComparison.OrdinalIgnoreCase)
        || text.Contains("nuget", StringComparison.OrdinalIgnoreCase)
        || text.IndexOf("veracode", StringComparison.OrdinalIgnoreCase) >= 0
        || text.IndexOf("veracode-scan", StringComparison.OrdinalIgnoreCase) >= 0
        || text.IndexOf("veracodeUpload", StringComparison.OrdinalIgnoreCase) >= 0;

    private static IEnumerable<string> EnumerateYaml(string root)
    {
        return Directory.EnumerateFiles(root, "*.yml", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root, "*.yaml", SearchOption.AllDirectories))
            .Where(file => !ProjectFileDiscovery.IsIgnoredPath(root, file));
    }
}

public sealed class YamlModernizeResult
{
    public int FilesTouched { get; set; }

    public List<string> Notes { get; } = [];
}
