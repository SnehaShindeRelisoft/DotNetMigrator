using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Packages;

namespace DotNetMigrator.Core.ProjectSystem;

public sealed class StructuringResult
{
    public int ProjectsConverted { get; set; }

    public int TfmsPinned { get; set; }

    public int PackagesConfigConverted { get; set; }

    public int PackagesMapped { get; set; }

    public bool RestoreAttempted { get; set; }

    public bool RestoreSucceeded { get; set; }

    public string RestoreOutput { get; set; } = string.Empty;

    public List<string> Notes { get; } = [];
}

/// <summary>
/// Phase 2: project system + net10 gate. No Roslyn, no AI.
/// </summary>
public sealed class ProjectSystemMigrator
{
    private readonly PackageMap _packageMap;

    public ProjectSystemMigrator(PackageMap? packageMap = null)
    {
        _packageMap = packageMap ?? PackageMap.LoadDefault();
    }

    public StructuringResult Execute(string repositoryPath, MigrationSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ArgumentNullException.ThrowIfNull(settings);

        var root = Path.GetFullPath(repositoryPath);
        var result = new StructuringResult();
        var projects = ProjectFileDiscovery.EnumerateProjectFiles(root)
            .Where(path => MatchesProjectFilter(path, settings.ProjectName))
            .ToArray();

        if (projects.Length == 0)
        {
            result.Notes.Add("No project files discovered.");
            return result;
        }

        foreach (var csproj in projects)
        {
            if (settings.UseUpgradeAssistant && IsLegacy(csproj))
            {
                UpgradeAssistant.TryUpgrade(csproj, settings, result);
            }

            if (IsLegacy(csproj))
            {
                if (settings.DryRun)
                {
                    result.Notes.Add($"Would convert legacy project '{Path.GetFileName(csproj)}' to SDK-style.");
                    result.ProjectsConverted++;
                    continue;
                }

                if (LegacySdkConverter.TryConvert(csproj, settings.TargetFramework, result.Notes))
                {
                    result.ProjectsConverted++;
                }
                else if (SdkStyleFallbackConverter.TryConvert(csproj, settings.TargetFramework, result.Notes))
                {
                    result.ProjectsConverted++;
                }
                else
                {
                    result.Notes.Add($"Left '{Path.GetFileName(csproj)}' as legacy (no safe SDK conversion).");
                }
            }
        }

        if (settings.DryRun)
        {
            result.Notes.Add("Dry-run: skipped TFM pin, package map writes, and restore.");
            return result;
        }

        projects = ProjectFileDiscovery.EnumerateProjectFiles(root)
            .Where(path => MatchesProjectFilter(path, settings.ProjectName))
            .ToArray();

        var cpm = CentralPackageManagement.IsEnabled(root);
        result.TfmsPinned += DirectoryBuildPropsPinning.PinAll(root, settings.TargetFramework);
        if (cpm)
        {
            result.Notes.Add("Central Package Management detected: versions stay in Directory.Packages.props.");
            result.PackagesMapped += CentralPackageManagement.ApplyMapToDirectoryPackages(
                root,
                _packageMap,
                settings.UpgradePackages,
                settings.Recipe.PackageOverrides);
            CentralPackageManagement.StripVersionsFromAllProjects(root);
        }

        foreach (var csproj in projects)
        {
            if (TfmPinning.Pin(csproj, settings.TargetFramework))
            {
                result.TfmsPinned++;
            }

            if (PackagesConfigConverter.Convert(csproj, _packageMap, settings.UpgradePackages, settings.Recipe.PackageOverrides))
            {
                result.PackagesConfigConverted++;
            }

            result.PackagesMapped += PackageReferenceMapper.Apply(
                csproj,
                _packageMap,
                settings.UpgradePackages,
                settings.Recipe.PackageOverrides,
                CentralPackageManagement.IsEnabled(Path.GetDirectoryName(csproj)!));
        }

        foreach (var csproj in projects)
        {
            if (TfmPinning.Pin(csproj, settings.TargetFramework))
            {
                result.TfmsPinned++;
            }
        }

        result.TfmsPinned += EmptyTfmGuards.ApplyAll(root, settings.TargetFramework);

        IntermediateOutputCleaner.Clean(root);
        var restore = RestoreGate.Run(root, settings.SkipPackageAudit);
        if (!restore.Succeeded && restore.Output.Contains("NU1008", StringComparison.OrdinalIgnoreCase))
        {
            var stripped = CentralPackageManagement.StripVersionsFromAllProjects(root);
            result.Notes.Add(
                $"NU1008 (Central Package Management): removed Version from PackageReference in {stripped} project(s) and retrying restore.");
            restore = RestoreGate.Run(root, settings.SkipPackageAudit);
        }
        result.RestoreAttempted = true;
        result.RestoreSucceeded = restore.Succeeded;
        result.RestoreOutput = restore.Output;
        if (!restore.Succeeded)
        {
            result.Notes.Add("dotnet restore failed. Stopping before Roslyn/AI.");
        }

        return result;
    }

    private static bool MatchesProjectFilter(string csprojPath, string? projectName)
    {
        if (string.IsNullOrWhiteSpace(projectName))
        {
            return true;
        }

        return Path.GetFileNameWithoutExtension(csprojPath)
            .Equals(projectName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLegacy(string csprojPath)
    {
        try
        {
            var doc = CsprojXml.Load(csprojPath);
            return !CsprojXml.IsSdkStyle(doc);
        }
        catch
        {
            return false;
        }
    }
}
