using DotNetMigrator.AI;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Reporting;
using DotNetMigrator.Core.Validation;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// One invocation: analyze → git → UA/SDK/TFM/packages/restore → catalog → web stub → build/tests/AI → YAML → dashboard.
/// </summary>
public sealed class MigrationPipeline
{
    public async Task<MigrationRunReport> ExecuteAsync(
        IReadOnlyList<string> targets,
        MigrationSettings settings,
        CancellationToken cancellationToken = default)
    {
        var analysisPhase = new AnalysisPhase();
        var safetyCheck = new SafetyCheckPhase();
        var baselinePhase = new BaselinePhase();
        var structuring = new StructuringPhase();
        var catalog = new SemanticCatalogPhase();
        var web = new WebScaffoldPhase();
        var validation = new ValidationPhase(SyntaxFixClientFactory.Create());
        var yaml = new YamlModernizePhase();

        var report = new MigrationRunReport
        {
            TargetFramework = settings.TargetFramework,
            SdkVersion = settings.SdkVersion,
            DryRun = settings.DryRun,
            NamespaceMappings = settings.Recipe.NamespaceMappings.Count,
        };

        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var repoResult = new RepositoryMigrationResult { RepositoryPath = target };
            Console.WriteLine();
            Console.WriteLine($"Repository: {target}");

            Console.WriteLine("  [analyze] Phase 1");
            var analysis = analysisPhase.Execute(target);
            AnalysisPhase.RenderReport(analysis);
            repoResult.UpgradableProjects = analysis.UpgradableCount;
            repoResult.UnsupportedProjects = analysis.UnsupportedCount;
            if (analysis.Projects.Count == 0 || analysis.UnsupportedCount > 0)
            {
                Console.Error.WriteLine("        Halted: unsupported or no projects. No files were changed.");
                repoResult.SafetyPassed = false;
                repoResult.Validation = new RepositoryValidationResult
                {
                    RepositoryPath = target,
                    Outcome = MigrationOutcome.Failed,
                    Notes = { "Halted after Phase 1 analysis (unsupported or empty)." },
                };
                report.Repositories.Add(repoResult);
                continue;
            }

            if (!settings.DryRun)
            {
                Console.WriteLine("  [git] Safety check");
                safetyCheck.Execute(target);
                repoResult.SafetyPassed = true;
                Console.WriteLine("        Workspace is clean.");
            }
            else
            {
                repoResult.SafetyPassed = true;
                Console.WriteLine("  [git] Dry-run: safety check skipped.");
            }

            Console.WriteLine("  [baseline] Phase 1.5 pre-migration build / tests");
            var baseline = baselinePhase.Execute(target, analysis, settings, cancellationToken);
            repoResult.Baseline = baseline;
            Console.WriteLine($"        Baseline build: {DescribeBaselineBuild(baseline)}");
            if (!string.IsNullOrWhiteSpace(baseline.BuildReason))
            {
                Console.WriteLine("        " + baseline.BuildReason);
            }

            Console.WriteLine($"        Baseline tests: {DescribeBaselineTests(baseline)}");
            if (!string.IsNullOrWhiteSpace(baseline.TestReason))
            {
                Console.WriteLine("        " + baseline.TestReason);
            }

            Console.WriteLine("  [project] Phase 2 SDK / TFM / packages / restore");
            var structured = structuring.Execute(target, settings);
            repoResult.ProjectsConverted = structured.ProjectsConverted;
            repoResult.TfmsPinned = structured.TfmsPinned;
            repoResult.PackagesMapped = structured.PackagesMapped + structured.PackagesConfigConverted;
            repoResult.RestoreSucceeded = settings.DryRun || structured.RestoreSucceeded;
            foreach (var note in structured.Notes)
            {
                Console.WriteLine("        " + note);
            }

            if (!settings.DryRun && !structured.RestoreSucceeded)
            {
                Console.Error.WriteLine("        Restore failed. Stopping before Roslyn/AI.");
                if (!string.IsNullOrWhiteSpace(structured.RestoreOutput))
                {
                    Console.Error.WriteLine(structured.RestoreOutput);
                }

                repoResult.Validation = new RepositoryValidationResult
                {
                    RepositoryPath = target,
                    Outcome = MigrationOutcome.Failed,
                    Notes = { "Restore gate failed." },
                    RemainingErrors = structured.RestoreOutput
                        .Replace("\r\n", "\n")
                        .Split('\n')
                        .Select(static line => line.Trim())
                        .Where(static line => line.Contains(" error ", StringComparison.OrdinalIgnoreCase))
                        .Distinct()
                        .Take(12)
                        .ToList(),
                };
                repoResult.BaselineComparison.Details.Add(
                    "Migration stopped at restore; migrated build/test comparison was not performed.");
                report.Repositories.Add(repoResult);
                continue;
            }

            Console.WriteLine("  [roslyn] Phase 3 catalog");
            var semantic = catalog.Execute(target, settings);
            repoResult.FilesMutated = semantic.RulesApplied;
            repoResult.Leftovers.AddRange(semantic.Leftovers);
            Console.WriteLine($"        Catalog rules applied: {semantic.RulesApplied}");

            Console.WriteLine("  [web] Phase 4 optional stub");
            var scaffold = web.Execute(target, analysis, settings);
            repoResult.WebFilesWritten = scaffold.FilesWritten;
            repoResult.Leftovers.AddRange(scaffold.Leftovers);
            foreach (var note in scaffold.Notes)
            {
                Console.WriteLine("        " + note);
            }

            Console.WriteLine("  [gates] Phase 5 build / tests / AI mop");
            repoResult.Validation = await validation.ExecuteAsync(target, settings, cancellationToken);
            repoResult.BaselineComparison = BaselineComparer.Compare(repoResult.Baseline, repoResult.Validation);
            foreach (var detail in repoResult.BaselineComparison.Details)
            {
                Console.WriteLine("        " + detail);
            }

            if (!repoResult.Validation.FinalBuildSucceeded && !settings.DryRun)
            {
                Console.WriteLine("        Build/test gate failed.");
            }
            else if (!settings.DryRun)
            {
                Console.WriteLine("        Build gate passed.");
            }

            Console.WriteLine("  [yaml] Phase 6");
            var yamlResult = yaml.Execute(target, settings);
            repoResult.YamlFilesTouched = yamlResult.FilesTouched;
            foreach (var note in yamlResult.Notes)
            {
                Console.WriteLine("        " + note);
            }

            if (!repoResult.Validation.FinalBuildSucceeded)
            {
                repoResult.Leftovers.AddRange(
                    semantic.RemainingErrors
                        .Concat(repoResult.Validation.RemainingErrors)
                        .Where(static line => !line.Contains("CS2012", StringComparison.OrdinalIgnoreCase))
                        .Take(8));
            }

            report.Repositories.Add(repoResult);
        }

        return report;
    }

    private static string DescribeBaselineBuild(BaselineResult baseline) => baseline.BuildStatus switch
    {
        BaselineBuildStatus.Succeeded => "PASS",
        BaselineBuildStatus.Failed => $"FAIL (exit {baseline.BuildExitCode})",
        BaselineBuildStatus.Unavailable => "UNAVAILABLE",
        _ => "SKIPPED",
    };

    private static string DescribeBaselineTests(BaselineResult baseline) => baseline.TestStatus switch
    {
        BaselineTestStatus.Passed => "PASS",
        BaselineTestStatus.Failed => $"FAIL (exit {baseline.TestExitCode})",
        BaselineTestStatus.NotApplicable => "N/A (no test projects)",
        BaselineTestStatus.Unavailable => "UNAVAILABLE",
        _ => "SKIPPED",
    };
}
