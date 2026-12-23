using CommandLine;
using CommandLine.Text;
using DotNetMigrator.CLI;
using DotNetMigrator.Core.Contract;
using DotNetMigrator.Core.Infrastructure;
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
        var recipe = MigrationRecipe.LoadOrDefault(options.Recipe);
        var clone = CloneAdoRepositoryIfRequested(options);
        var targets = clone is null ? ResolveTargets(options) : new[] { clone.ClonePath };
        var settings = MergeSettings(options, recipe);

        if (options.Analyze)
        {
            return RunAnalysis(targets);
        }

        var report = await new MigrationPipeline().ExecuteAsync(targets, settings);
        if (clone is not null)
        {
            AnnotateCloneResult(report, clone);
        }

        if (!string.IsNullOrWhiteSpace(options.Report))
        {
            var reportPath = Path.GetFullPath(options.Report);
            MigrationReportJson.WriteFile(report, reportPath);
            Console.WriteLine($"Report written to: {reportPath}");
        }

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
        or IOException
        or UnauthorizedAccessException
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
        CaptureBaseline = !options.SkipBaseline && recipe.CaptureBaseline,
        SkipAi = options.SkipAi,
        ScaffoldWeb = options.ScaffoldWeb || recipe.ScaffoldWeb,
        ModernizeVeracodePipelines = options.ModernizeVeracodePipelines || recipe.ModernizeVeracodePipelines,
        EnableYamlSnapshots = options.YamlSnapshots || recipe.EnableYamlSnapshots,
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
    var hasAdo = !string.IsNullOrWhiteSpace(options.AdoUrl);

    if (hasAdo)
    {
        if (hasBulk)
        {
            throw new ArgumentException("--ado-url cannot be combined with --bulk.");
        }

        return;
    }

    if (hasPath == hasBulk)
    {
        throw new ArgumentException("Specify exactly one of --path / --application-path or --bulk (or pass --contract).");
    }

    if (!string.IsNullOrWhiteSpace(options.Recipe) && !File.Exists(options.Recipe))
    {
        throw new FileNotFoundException($"Recipe file was not found: {options.Recipe}", options.Recipe);
    }
}

static CloneResult? CloneAdoRepositoryIfRequested(Options options)
{
    if (string.IsNullOrWhiteSpace(options.AdoUrl))
    {
        return null;
    }

    var destination = !string.IsNullOrWhiteSpace(options.Path)
        ? Path.GetFullPath(options.Path)
        : Path.Combine(Path.GetTempPath(), "dotnetmigrator-ado", DeriveRepositoryName(options.AdoUrl));

    var clone = AdoRepositoryCloner.Clone(options.AdoUrl, destination, options.AdoBranch);
    if (!clone.Succeeded)
    {
        var detail = string.IsNullOrWhiteSpace(clone.Output) ? clone.Error : $"{clone.Error} {clone.Output.Trim()}";
        throw new InvalidOperationException($"ADO clone failed: {detail}");
    }

    var branch = string.IsNullOrWhiteSpace(clone.Branch) ? string.Empty : $" (branch {clone.Branch})";
    Console.WriteLine($"Cloned '{clone.SourceUrl}'{branch} -> {clone.ClonePath}");
    return clone;
}

static void AnnotateCloneResult(MigrationRunReport report, CloneResult clone)
{
    foreach (var repository in report.Repositories)
    {
        repository.CloneUrl = clone.SourceUrl;
        repository.CloneBranch = clone.Branch;
        repository.CloneSucceeded = clone.Succeeded;
        repository.CloneNotes.Add($"Cloned to {clone.ClonePath}.");
    }
}

static string DeriveRepositoryName(string url)
{
    var trimmed = url.Trim().TrimEnd('/', '\\');
    var last = trimmed.Split('/', '\\', ':').LastOrDefault(segment => !string.IsNullOrWhiteSpace(segment)) ?? "repo";
    if (last.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
    {
        last = last[..^4];
    }

    var invalid = Path.GetInvalidFileNameChars();
    var sanitized = new string(last.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
    return string.IsNullOrWhiteSpace(sanitized) ? "repo" : sanitized;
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
