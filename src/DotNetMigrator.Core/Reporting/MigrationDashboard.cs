namespace DotNetMigrator.Core.Reporting;

public static class MigrationDashboard
{
    public static void Write(MigrationRunReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var width = 72;
        try
        {
            if (Console.WindowWidth > 0)
            {
                width = Math.Min(78, Math.Max(60, Console.WindowWidth - 1));
            }
        }
        catch (IOException)
        {
            // redirected output has no window
        }

        var line = new string('═', width);

        Console.WriteLine();
        WriteColored(line, ConsoleColor.DarkCyan);
        WriteCentered("DotNetMigrator — Migration Dashboard", width, ConsoleColor.Cyan);
        WriteColored(line, ConsoleColor.DarkCyan);

        Console.WriteLine($"  Target framework : {report.TargetFramework}");
        Console.WriteLine($"  SDK version      : {report.SdkVersion}");
        Console.WriteLine($"  Dry-run          : {report.DryRun}");
        Console.WriteLine($"  Recipe extras    : {report.NamespaceMappings} namespace mapping(s)");
        Console.WriteLine($"  Repositories     : {report.Repositories.Count}");
        Console.WriteLine();

        foreach (var repo in report.Repositories)
        {
            var name = Path.GetFileName(repo.RepositoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            WriteColored($"  {name}", ConsoleColor.White);
            Console.WriteLine($"    Path              : {repo.RepositoryPath}");
            if (!string.IsNullOrWhiteSpace(repo.CloneUrl))
            {
                var branch = string.IsNullOrWhiteSpace(repo.CloneBranch) ? string.Empty : $" (branch {repo.CloneBranch})";
                Console.WriteLine($"    Source            : {repo.CloneUrl}{branch}");
            }

            Console.WriteLine($"    Analyze           : {repo.UpgradableProjects} upgradable / {repo.UnsupportedProjects} unsupported");
            Console.WriteLine($"    Safety            : {(repo.SafetyPassed ? "PASS" : "FAIL")}");
            Console.WriteLine($"    SDK conversions   : {repo.ProjectsConverted}");
            Console.WriteLine($"    TFM pins          : {repo.TfmsPinned}");
            Console.WriteLine($"    Packages          : {repo.PackagesMapped}");
            Console.WriteLine($"    Restore           : {(repo.RestoreSucceeded ? "PASS" : "FAIL")}");
            Console.WriteLine($"    Roslyn catalog    : {repo.FilesMutated} rule application(s)");
            Console.WriteLine($"    Web stub files    : {repo.WebFilesWritten}");
            Console.WriteLine($"    YAML files        : {repo.YamlFilesTouched}");
            Console.WriteLine($"    Baseline build    : {DescribeBaselineBuild(repo.Baseline)}");
            Console.WriteLine($"    Baseline tests    : {DescribeBaselineTests(repo.Baseline)}");
            Console.WriteLine($"    Baseline compare  : {DescribeBaselineComparison(repo.BaselineComparison)}");
            Console.WriteLine($"    Initial build     : {DescribeBuild(repo.Validation.InitialBuildSucceeded, repo.Validation.LastExitCode)}");
            Console.WriteLine($"    Tests             : {DescribeTests(repo.Validation)}");
            Console.WriteLine($"    AI fix attempts   : {repo.Validation.AiAttempts}");
            Console.WriteLine($"    AI fixes accepted : {repo.Validation.AiFixesAccepted}");
            Console.WriteLine($"    Git rollbacks     : {repo.Validation.Rollbacks}");
            Console.WriteLine($"    Final build       : {(repo.Validation.FinalBuildSucceeded ? "PASS" : "FAIL")}");
            WriteOutcome(repo.Outcome);

            foreach (var leftover in repo.Leftovers.Distinct().Take(8))
            {
                WriteColored($"      leftover: {leftover}", ConsoleColor.Yellow);
            }

            foreach (var file in repo.Validation.RolledBackFiles)
            {
                WriteColored($"      rollback: {file}", ConsoleColor.Yellow);
            }

            foreach (var note in repo.Validation.Notes.Take(4))
            {
                Console.WriteLine($"      note: {note}");
            }

            foreach (var detail in repo.BaselineComparison.Details.Take(4))
            {
                Console.WriteLine($"      comparison: {detail}");
            }

            if (!string.IsNullOrWhiteSpace(repo.Baseline.BuildReason)
                && repo.Baseline.BuildStatus is BaselineBuildStatus.Unavailable)
            {
                Console.WriteLine($"      baseline: {repo.Baseline.BuildReason}");
            }

            if (!string.IsNullOrWhiteSpace(repo.Baseline.TestReason)
                && repo.Baseline.TestStatus is BaselineTestStatus.Unavailable)
            {
                Console.WriteLine($"      baseline: {repo.Baseline.TestReason}");
            }

            foreach (var error in repo.Validation.RemainingErrors.Take(5))
            {
                WriteColored($"      error: {error}", ConsoleColor.Red);
            }

            Console.WriteLine();
        }

        var failed = report.Repositories.Count(item => item.Outcome == MigrationOutcome.Failed);
        var rollbacks = report.Repositories.Sum(item => item.Validation.Rollbacks);

        WriteColored(line, ConsoleColor.DarkCyan);
        Console.Write("  SUMMARY  ");
        WriteColored($"{report.Repositories.Count - failed} passed gates", ConsoleColor.Green);
        Console.Write("  |  ");
        WriteColored($"{failed} failed", failed == 0 ? ConsoleColor.Green : ConsoleColor.Red);
        Console.Write("  |  ");
        WriteColored($"{rollbacks} rollback(s)", rollbacks == 0 ? ConsoleColor.Green : ConsoleColor.Yellow);
        Console.WriteLine();
        WriteColored(line, ConsoleColor.DarkCyan);
        Console.Write("  GATES  ");
        if (report.DryRun && failed == 0 && report.Repositories.Count > 0)
        {
            WriteColored("DRY-RUN COMPLETE (exit 0) — no files written", ConsoleColor.Cyan);
        }
        else if (failed == 0 && report.Repositories.Count > 0)
        {
            WriteColored("PASSED (exit 0)", ConsoleColor.Green);
        }
        else
        {
            WriteColored("FAILED (exit 1) — not a successful migration run", ConsoleColor.Red);
        }

        Console.WriteLine();
        WriteColored(line, ConsoleColor.DarkCyan);
        Console.WriteLine();
    }

    private static string DescribeBuild(bool succeeded, int exitCode) =>
        succeeded ? "PASS" : $"FAIL (exit {exitCode})";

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

    private static string DescribeBaselineComparison(BaselineComparisonResult comparison)
    {
        if (!comparison.Performed)
        {
            return "not performed (no baseline captured or migration halted)";
        }

        if (comparison.RegressionDetected)
        {
            return "REGRESSION DETECTED";
        }

        return comparison.PreexistingFailures
            ? "no regression (pre-existing failures)"
            : "no regression";
    }

    private static string DescribeTests(RepositoryValidationResult validation)
    {
        if (!validation.TestsRan)
        {
            return "skipped";
        }

        return validation.TestsSucceeded ? "PASS" : "FAIL";
    }

    private static void WriteOutcome(MigrationOutcome outcome)
    {
        var (label, color) = outcome switch
        {
            MigrationOutcome.Succeeded => ("GATES PASSED", ConsoleColor.Green),
            MigrationOutcome.SucceededWithRollbacks => ("GATES PASSED (with rollbacks)", ConsoleColor.Yellow),
            MigrationOutcome.DryRun => ("DRY-RUN", ConsoleColor.Cyan),
            _ => ("FAILED", ConsoleColor.Red),
        };

        Console.Write("    Outcome           : ");
        WriteColored(label, color);
        Console.WriteLine();
    }

    private static void WriteCentered(string text, int width, ConsoleColor color)
    {
        var pad = Math.Max(0, (width - text.Length) / 2);
        WriteColored(new string(' ', pad) + text, color);
        Console.WriteLine();
    }

    private static void WriteColored(string text, ConsoleColor color)
    {
        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write(text);
        Console.ForegroundColor = previous;
    }
}
