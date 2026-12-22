namespace DotNetMigrator.Core.Validation;

/// <summary>
/// Structural classification of a .NET project.
/// </summary>
public enum ProjectStructure
{
    /// <summary>Modern SDK-style project (uses Sdk attribute).</summary>
    ModernSdk,

    /// <summary>Legacy MSBuild 2003 format with ToolsVersion attribute.</summary>
    LegacyMsbuild,

    /// <summary>Unable to determine project structure.</summary>
    Unknown,
}

/// <summary>
/// Project type/archetype classification.
/// </summary>
public enum ProjectType
{
    /// <summary>ASP.NET MVC, Web API, or other web project.</summary>
    Web,

    /// <summary>WPF, WinForms, or other desktop application.</summary>
    Windows,

    /// <summary>Class library or reusable component.</summary>
    ClassLibrary,

    /// <summary>Console application or executable.</summary>
    Console,

    /// <summary>Test project (xUnit, MSTest, NUnit).</summary>
    Test,

    /// <summary>Unable to determine project type.</summary>
    Unknown,
}

/// <summary>
/// Represents a discovered blocker that prevents migration.
/// </summary>
public sealed class MigrationBlocker
{
    /// <summary>
    /// Name of the blocker (e.g., "System.Web.UI", "WebForms", "WCF").
    /// </summary>
    public required string BlockerName { get; init; }

    /// <summary>
    /// Evidence: assembly name, file path, or config value that triggered this blocker.
    /// </summary>
    public required string Evidence { get; init; }

    /// <summary>
    /// Why this is blocking: brief explanation for the user.
    /// </summary>
    public required string Reason { get; init; }
}

/// <summary>
/// Complete classification data for a single project file.
/// </summary>
public sealed class ProjectClassification
{
    /// <summary>
    /// Absolute path to the .csproj or .vbproj file.
    /// </summary>
    public required string ProjectPath { get; init; }

    /// <summary>
    /// Project name (e.g., "MyLibrary" from MyLibrary.csproj).
    /// </summary>
    public required string ProjectName { get; init; }

    /// <summary>
    /// Modern SDK-style or Legacy MSBuild format.
    /// </summary>
    public required ProjectStructure Structure { get; init; }

    /// <summary>
    /// Classified type (Web, Windows, ClassLibrary, Console, Test, Unknown).
    /// </summary>
    public required ProjectType Type { get; init; }

    /// <summary>
    /// Current target framework moniker(s), e.g., ["v4.7.2", "net6.0"].
    /// </summary>
    public required IReadOnlyList<string> CurrentTfms { get; init; } = [];

    /// <summary>
    /// All NuGet packages referenced (from PackageReference or packages.config).
    /// </summary>
    public required IReadOnlyList<string> Dependencies { get; init; } = [];

    /// <summary>
    /// Blockers preventing migration. If non-empty, project is UNSUPPORTED.
    /// </summary>
    public required IReadOnlyList<MigrationBlocker> Blockers { get; init; } = [];

    /// <summary>
    /// Framework-only assembly references (System.Web, EF6, WCF, …).
    /// </summary>
    public IReadOnlyList<string> FrameworkOnlyReferences { get; init; } = [];

    /// <summary>
    /// True when a sibling packages.config exists.
    /// </summary>
    public bool HasPackagesConfig { get; init; }

    /// <summary>
    /// Non-blocking observations (for example MVC 5 best-effort).
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// Returns true if this project can be upgraded.
    /// </summary>
    public bool IsUpgradable => Blockers.Count == 0;

    /// <summary>
    /// Human-readable status: "UPGRADABLE" or "UNSUPPORTED + [blocker names]".
    /// </summary>
    public string Status =>
        IsUpgradable
            ? "UPGRADABLE"
            : $"UNSUPPORTED ({string.Join(", ", Blockers.Select(b => b.BlockerName))})";
}

/// <summary>
/// Summary report for an entire directory analysis.
/// </summary>
public sealed class AnalysisReport
{
    /// <summary>
    /// Absolute path to the analyzed repository.
    /// </summary>
    public required string RepositoryPath { get; init; }

    /// <summary>
    /// All discovered projects.
    /// </summary>
    public required IReadOnlyList<ProjectClassification> Projects { get; init; } = [];

    /// <summary>
    /// Count of upgradable projects.
    /// </summary>
    public int UpgradableCount => Projects.Count(p => p.IsUpgradable);

    /// <summary>
    /// Count of unsupported projects.
    /// </summary>
    public int UnsupportedCount => Projects.Count(p => !p.IsUpgradable);

    /// <summary>
    /// Overall assessment: "UPGRADABLE" only if all projects are upgradable.
    /// </summary>
    public string Assessment => UnsupportedCount == 0 ? "UPGRADABLE" : "UNSUPPORTED";
}
