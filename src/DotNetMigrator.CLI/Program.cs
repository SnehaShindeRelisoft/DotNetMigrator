using CommandLine;
using CommandLine.Text;
using DotNetMigrator.CLI;
using DotNetMigrator.Core.Contract;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Phases;
using DotNetMigrator.Core.Reporting;

var parser = new Parser(settings =>
{
    settings.HelpWriter = Console.Error;
    settings.CaseInsensitiveEnumValues = true;
});

var parsed = parser.ParseArguments<Options>(args);
return parsed.MapResult(
    options => RunAsync(options).GetAwaiter().GetResult(),
    errors =>
    {
        if (errors.Any(e => e is HelpRequestedError or VersionRequestedError))
        {
            return ProcessExitCodes.GatesPassed;
        }

        Console.Error.WriteLine(HelpText.AutoBuild(parsed, h => h, e => e));
        return ProcessExitCodes.GatesFailed;
    });

static async Task<int> RunAsync(Options options)
{
    try
    {
        if (options.Contract)
        {
            Console.WriteLine(MigrationContract.Render());
            return ProcessExitCodes.GatesPassed;
        }

        NormalizePathAlias(options);
        ValidateOptions(options);
        var targets = ResolveTargets(options);
        var recipe = MigrationRecipe.LoadOrDefault(options.Recipe);
        var settings = MergeSettings(options, recipe);

        if (options.Analyze)
        {
            return RunAnalysis(targets);
        }

        var report = await new MigrationPipeline().ExecuteAsync(targets, settings);
        MigrationDashboard.Write(report);
        var exit = ProcessExitCodes.FromReport(report);
        if (exit != ProcessExitCodes.GatesPassed)
        {
            Console.Error.WriteLine("GATES FAILED (exit 1) — not a successful migration run.");
        }

        return exit;
    }
    catch (Exception ex) when (ex is UncleanGitWorkspaceException
        or DirectoryNotFoundException
        or FileNotFoundException
        or InvalidOperationException
        or ArgumentException
        or System.Text.Json.JsonException)
    {
        Console.Error.WriteLine(ex.Message);
        Console.Error.WriteLine("GATES FAILED (exit 1) — not a successful migration run.");
        return ProcessExitCodes.GatesFailed;
    }
}

static int RunAnalysis(IReadOnlyList<string> targets)
{
    var analysis = new AnalysisPhase();
    var reports = new List<DotNetMigrator.Core.Validation.AnalysisReport>();

    Console.WriteLine("Phase 1 analyze-only: no files will be modified.");

    foreach (var target in targets)
    {
        var report = analysis.Execute(target);
        reports.Add(report);
        AnalysisPhase.RenderReport(report);
    }

    var exit = ProcessExitCodes.FromAnalysis(reports);
    if (exit == ProcessExitCodes.GatesPassed)
    {
        Console.WriteLine("GATES PASSED (exit 0) — all analyzed projects are upgradable.");
    }
    else
    {
        Console.WriteLine("GATES FAILED (exit 1) — unsupported projects or none discovered. Do not convert.");
    }

    return exit;
}

static MigrationSettings MergeSettings(Options options, MigrationRecipe recipe)
{
    var upgradePackages = recipe.UpgradePackages;
    if (options.UpgradePackages)
    {
        upgradePackages = true;
    }

    if (options.NoUpgradePackages)
    {
        upgradePackages = false;
    }

    var runTests = recipe.RunTests;
    if (options.RunTests)
    {
        runTests = true;
    }

    if (options.SkipTests)
    {
        runTests = false;
    }

    return new MigrationSettings
    {
        TargetFramework = string.IsNullOrWhiteSpace(options.TargetFramework)
            ? recipe.TargetFramework
            : options.TargetFramework.Trim(),
        SdkVersion = string.IsNullOrWhiteSpace(options.SdkVersion) ? recipe.SdkVersion : options.SdkVersion.Trim(),
        DryRun = options.DryRun,
        UseUpgradeAssistant = options.UseUpgradeAssistant || recipe.UseUpgradeAssistant,
        UpgradePackages = upgradePackages,
        SkipPackageAudit = options.SkipPackageAudit || recipe.SkipPackageAudit,
        RunTests = runTests,
        SkipAi = options.SkipAi,
        ScaffoldWeb = options.ScaffoldWeb || recipe.ScaffoldWeb,
        ModernizeVeracodePipelines = options.ModernizeVeracodePipelines || recipe.ModernizeVeracodePipelines,
        ProjectName = options.ProjectName,
        Recipe = recipe,
    };
}

static void NormalizePathAlias(Options options)
{
    if (string.IsNullOrWhiteSpace(options.Path) && !string.IsNullOrWhiteSpace(options.ApplicationPath))
    {
        options.Path = options.ApplicationPath;
    }
}

static void ValidateOptions(Options options)
{
    var hasPath = !string.IsNullOrWhiteSpace(options.Path);
    var hasBulk = !string.IsNullOrWhiteSpace(options.Bulk);

    if (hasPath == hasBulk)
    {
        throw new ArgumentException("Specify exactly one of --path / --application-path or --bulk (or pass --contract).");
    }

    if (!string.IsNullOrWhiteSpace(options.Recipe) && !File.Exists(options.Recipe))
    {
        throw new FileNotFoundException($"Recipe file was not found: {options.Recipe}", options.Recipe);
    }
}

static IReadOnlyList<string> ResolveTargets(Options options)
{
    if (!string.IsNullOrWhiteSpace(options.Path))
    {
        return [Path.GetFullPath(options.Path)];
    }

    var bulkRoot = Path.GetFullPath(options.Bulk!);
    if (!Directory.Exists(bulkRoot))
    {
        throw new DirectoryNotFoundException($"Bulk directory does not exist: {bulkRoot}");
    }

    var repositories = Directory.GetDirectories(bulkRoot)
        .Where(dir => !Path.GetFileName(dir).StartsWith('.'))
        .OrderBy(dir => dir, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    if (repositories.Length == 0)
    {
        throw new InvalidOperationException($"No repository folders were found under '{bulkRoot}'.");
    }

    return repositories;
}
