using DotNetMigrator.Core.Reporting;
using DotNetMigrator.Core.Validation;

namespace DotNetMigrator.Core.Contract;

public static class ProcessExitCodes
{
    public const int GatesPassed = 0;

    public const int GatesFailed = 1;

    public static int FromReport(MigrationRunReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (report.Repositories.Count == 0)
        {
            return GatesFailed;
        }

        var allGatesPassed = report.Repositories.All(static repo =>
            repo.SafetyPassed
            && repo.Outcome != MigrationOutcome.Failed
            && (repo.Outcome == MigrationOutcome.DryRun || repo.RestoreSucceeded)
            && repo.Validation.FinalBuildSucceeded
            && repo.Validation.TestsSucceeded);

        return allGatesPassed ? GatesPassed : GatesFailed;
    }

    public static int FromAnalysis(IReadOnlyList<AnalysisReport> reports)
    {
        if (reports.Count == 0 || reports.Any(report => report.Projects.Count == 0))
        {
            return GatesFailed;
        }

        return reports.Any(report => report.UnsupportedCount > 0)
            ? GatesFailed
            : GatesPassed;
    }
}
