using CommandLine;

namespace DotNetMigrator.CLI;

public sealed class Options
{
    [Option("path", HelpText = "Targets a single repository folder.")]
    public string? Path { get; set; }

    [Option("application-path", HelpText = "Alias of --path.")]
    public string? ApplicationPath { get; set; }

    [Option("bulk", HelpText = "Targets a directory containing multiple cloned repository folders.")]
    public string? Bulk { get; set; }

    [Option("project-name", HelpText = "Only migrate the .csproj whose name matches.")]
    public string? ProjectName { get; set; }

    [Option("recipe", HelpText = "Path to recipe JSON. CLI flags override recipe values.")]
    public string? Recipe { get; set; }

    [Option("contract", HelpText = "Print the Phase 0 product contract and exit.")]
    public bool Contract { get; set; }

    [Option("analyze", HelpText = "Phase 1 only (no file writes).")]
    public bool Analyze { get; set; }

    [Option("dry-run", HelpText = "Same steps as a full run, but do not write files.")]
    public bool DryRun { get; set; }

    [Option("target-framework", HelpText = "Destination TFM (default net10.0).")]
    public string? TargetFramework { get; set; }

    [Option("sdk-version", HelpText = "SDK version pin for YAML factory (default 10.0.x).")]
    public string? SdkVersion { get; set; }

    [Option("use-upgrade-assistant", HelpText = "Run upgrade-assistant on Framework / old csproj (must be installed).")]
    public bool UseUpgradeAssistant { get; set; }

    [Option("upgrade-packages", HelpText = "Apply the maintained package map (not latest-of-everything).")]
    public bool UpgradePackages { get; set; }

    [Option("no-upgrade-packages", HelpText = "Keep existing package versions after packages.config conversion.")]
    public bool NoUpgradePackages { get; set; }

    [Option("skip-package-audit", HelpText = "Pass NuGetAudit=false to restore. Does not run nuget locals --clear.")]
    public bool SkipPackageAudit { get; set; }

    [Option("run-tests", HelpText = "Run dotnet test when test projects exist (default on).")]
    public bool RunTests { get; set; }

    [Option("skip-tests", HelpText = "Do not run tests.")]
    public bool SkipTests { get; set; }

    [Option("skip-ai", HelpText = "Do not call OpenAI even if OPENAI_API_KEY is set.")]
    public bool SkipAi { get; set; }

    [Option("scaffold-web", HelpText = "Phase 4: write a Minimal host stub if analyze found MVC/Web API.")]
    public bool ScaffoldWeb { get; set; }

    [Option("modernize-veracode-pipelines", HelpText = "Pin SDK versions in pipeline YAML when present. Missing YAML does not fail the run.")]
    public bool ModernizeVeracodePipelines { get; set; }
}
