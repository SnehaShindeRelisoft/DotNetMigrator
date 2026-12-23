using System.Text.RegularExpressions;

namespace DotNetMigrator.Core.Reporting;

/// <summary>
/// Compares the pre-migration baseline with the migrated build/test result.
/// Comparison is only performed when the baseline was actually captured.
/// </summary>
public static class BaselineComparer
{
    private static readonly Regex ErrorCode = new(
        @"error\s+(?<code>[A-Z]+\d+)\s*:\s*(?<message>.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TrailingProject = new(
        @"\s*\[[^\]]*\]\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static BaselineComparisonResult Compare(
        BaselineResult baseline,
        RepositoryValidationResult validation)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(validation);

        var comparison = new BaselineComparisonResult();
        if (!baseline.BuildCaptured && !baseline.TestsCaptured)
        {
            comparison.Details.Add("Baseline was not captured; baseline/migrated comparison was skipped.");
            return comparison;
        }

        comparison.Performed = true;

        if (baseline.BuildCaptured)
        {
            comparison.BuildCompared = true;
            CompareBuild(baseline, validation, comparison);
        }

        if (baseline.TestsCaptured)
        {
            if (validation.TestsRan)
            {
                comparison.TestsCompared = true;
                CompareTests(baseline, validation, comparison);
            }
            else
            {
                comparison.Details.Add(
                    $"Tests: baseline was {baseline.TestStatus}, but migrated tests were not run.");
            }
        }

        return comparison;
    }

    private static void CompareBuild(
        BaselineResult baseline,
        RepositoryValidationResult validation,
        BaselineComparisonResult comparison)
    {
        var baselinePassed = baseline.BuildStatus == BaselineBuildStatus.Succeeded;
        var migratedPassed = validation.BuildSucceeded;

        if (baselinePassed && migratedPassed)
        {
            comparison.Details.Add("Build: baseline PASS, migrated PASS.");
            return;
        }

        if (!baselinePassed && migratedPassed)
        {
            comparison.Details.Add("Build: baseline FAIL, migrated PASS (improved over baseline).");
            return;
        }

        if (baselinePassed && !migratedPassed)
        {
            comparison.BuildRegression = true;
            comparison.RegressionDetected = true;
            comparison.Details.Add("Build: baseline PASS, migrated FAIL (regression).");
            return;
        }

        var baselineErrors = Fingerprints(baseline.BuildErrors);
        var migratedErrors = Fingerprints(validation.RemainingErrors);
        var newErrors = migratedErrors.Except(baselineErrors, StringComparer.OrdinalIgnoreCase).ToArray();
        if (newErrors.Length > 0)
        {
            comparison.BuildRegression = true;
            comparison.RegressionDetected = true;
            comparison.Details.Add(
                $"Build: still failing with {newErrors.Length} new error(s) not present in baseline: " +
                string.Join("; ", newErrors.Take(3)));
        }
        else if (baselineErrors.Count > 0 || migratedErrors.Count > 0)
        {
            comparison.PreexistingFailures = true;
            comparison.Details.Add("Build: failure is pre-existing; no new compiler errors were detected.");
        }
        else
        {
            comparison.PreexistingFailures = true;
            comparison.Details.Add(
                "Build: failed before and after migration; no compiler diagnostics were available to attribute a regression.");
        }
    }

    private static void CompareTests(
        BaselineResult baseline,
        RepositoryValidationResult validation,
        BaselineComparisonResult comparison)
    {
        var baselinePassed = baseline.TestStatus == BaselineTestStatus.Passed;
        var migratedPassed = validation.TestsSucceeded;

        if (baselinePassed && migratedPassed)
        {
            comparison.Details.Add("Tests: baseline PASS, migrated PASS.");
            return;
        }

        if (!baselinePassed && migratedPassed)
        {
            comparison.Details.Add("Tests: baseline FAIL, migrated PASS (improved over baseline).");
            return;
        }

        if (baselinePassed && !migratedPassed)
        {
            comparison.TestsRegression = true;
            comparison.RegressionDetected = true;
            comparison.Details.Add("Tests: baseline PASS, migrated FAIL (regression).");
            return;
        }

        var baselineFailures = new HashSet<string>(baseline.FailedTests, StringComparer.OrdinalIgnoreCase);
        var migratedFailures = new HashSet<string>(validation.FailedTests, StringComparer.OrdinalIgnoreCase);
        var newFailures = migratedFailures.Except(baselineFailures, StringComparer.OrdinalIgnoreCase).ToArray();
        if (baselineFailures.Count > 0 && migratedFailures.Count > 0 && newFailures.Length > 0)
        {
            comparison.TestsRegression = true;
            comparison.RegressionDetected = true;
            comparison.Details.Add(
                $"Tests: {newFailures.Length} new failing test(s) not present in baseline: " +
                string.Join("; ", newFailures.Take(3)));
            return;
        }

        comparison.PreexistingFailures = true;
        comparison.Details.Add(
            "Tests: failures are pre-existing; baseline and migrated failed-test names were not distinguishable.");
    }

    private static HashSet<string> Fingerprints(IEnumerable<string> errors)
    {
        var fingerprints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var error in errors)
        {
            var match = ErrorCode.Match(error);
            if (!match.Success)
            {
                continue;
            }

            var message = TrailingProject.Replace(match.Groups["message"].Value, string.Empty).Trim();
            fingerprints.Add($"{match.Groups["code"].Value}|{message}");
        }

        return fingerprints;
    }
}
