namespace DotNetMigrator.Core.Reporting;

public enum MigrationOutcome
{
    Succeeded,
    SucceededWithRollbacks,
    DryRun,
    Failed,
}

public sealed class RepositoryMigrationResult
{
    public required string RepositoryPath { get; init; }

    public bool SafetyPassed { get; set; }

    public int UpgradableProjects { get; set; }

    public int UnsupportedProjects { get; set; }

    public int ProjectsConverted { get; set; }

    public int TfmsPinned { get; set; }

    public int PackagesMapped { get; set; }

    public bool RestoreSucceeded { get; set; }

    public int FilesMutated { get; set; }

    public int WebFilesWritten { get; set; }

    public int YamlFilesTouched { get; set; }

    public List<string> Leftovers { get; } = [];

    public RepositoryValidationResult Validation { get; set; } = new();

    public MigrationOutcome Outcome => Validation.Outcome;
}

public sealed class RepositoryValidationResult
{
    public string RepositoryPath { get; set; } = string.Empty;

    public bool InitialBuildSucceeded { get; set; }

    public bool FinalBuildSucceeded { get; set; }

    public int LastExitCode { get; set; }

    public int AiAttempts { get; set; }

    public int AiFixesAccepted { get; set; }

    public int Rollbacks { get; set; }

    public List<string> RolledBackFiles { get; } = [];

    public List<string> RemainingErrors { get; set; } = [];

    public List<string> Notes { get; } = [];

    public bool TestsRan { get; set; }

    public bool TestsSucceeded { get; set; } = true;

    public MigrationOutcome Outcome { get; set; } = MigrationOutcome.Failed;
}

public sealed class MigrationRunReport
{
    public List<RepositoryMigrationResult> Repositories { get; } = [];

    public string TargetFramework { get; init; } = "net10.0";

    public int NamespaceMappings { get; init; }

    // Fields referenced by MigrationPipeline
    public string SdkVersion { get; init; } = string.Empty;

    public bool DryRun { get; init; }

    public bool HasFailures => Repositories.Any(item => item.Outcome == MigrationOutcome.Failed);
}
