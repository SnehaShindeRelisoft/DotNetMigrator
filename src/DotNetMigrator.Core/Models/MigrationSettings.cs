namespace DotNetMigrator.Core.Models;

/// <summary>
/// Effective run settings after recipe load and CLI overrides.
/// </summary>
public sealed class MigrationSettings
{
    public string TargetFramework { get; init; } = "net10.0";

    public string SdkVersion { get; init; } = "10.0.x";

    public bool DryRun { get; init; }

    public bool UseUpgradeAssistant { get; init; }

    public bool UpgradePackages { get; init; } = true;

    public bool SkipPackageAudit { get; init; }

    public bool RunTests { get; init; } = true;

    public bool CaptureBaseline { get; init; } = true;

    public bool SkipAi { get; init; }

    public bool ScaffoldWeb { get; init; }

    public bool ModernizeVeracodePipelines { get; init; } = true;

    // When true, write YAML snapshot pairs (original/updated) under .dotnetmigrator/yaml-snapshots
    public bool EnableYamlSnapshots { get; init; }

    public string? ProjectName { get; init; }

    public required MigrationRecipe Recipe { get; init; }
}
